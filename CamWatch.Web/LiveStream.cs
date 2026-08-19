using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using CamWatch.Probe;

namespace CamWatch.Web;

/// <summary>
/// Real live video for the cameras whose substream a browser can actually decode.
///
/// The wall is stills everywhere else, and that is still the right default (see
/// <see cref="SnapshotProxy"/>): ten of the fourteen cameras here are HEVC on every profile, and
/// browser H.265 playback rides on hardware decode this fleet's viewers may not have. But the
/// four Reolinks are H.264 on both profiles, and for them stills are strictly the worse deal:
///
/// <list type="bullet">
/// <item>Their 640x360 substream is <b>64-160 kbps</b>. Polling their snapshots at the rate the
///       wall currently allows costs <i>more</i> bandwidth than the video does, and asks the
///       camera for a JPEG encode per frame on top of the H.264 it is already producing.</item>
/// <item>Nothing here transcodes or decodes. The camera encodes and the browser decodes, exactly
///       as the recording path already works - this is <see cref="RtspClient"/>, the existing
///       depacketiser and <see cref="Fmp4Writer"/>, pointed at a socket instead of a file.</item>
/// <item>It needs no new dependency, no relay process and no new protocol. MSE eats the same
///       fragmented MP4 the recorder already writes.</item>
/// </list>
///
/// So the wall picks per camera: MSE where the substream is H.264, stills elsewhere. The other
/// ten need MediaMTX or similar as a WebRTC relay with a substream-only transcode, which is a
/// separate decision with a separate cost, and until it is made they keep the stills they have.
///
/// <b>One RTSP session per camera, however many people are watching.</b> Cameras cap concurrent
/// sessions and every camera on this fleet is already carrying two from Blue Iris plus up to two
/// from the recorder; a session per browser tab is how a wall left open on three screens starts
/// costing recording frames. Subscribers fan out from the one session and the session stops a few
/// seconds after the last of them leaves.
/// </summary>
public sealed class LiveStreamHub(ILogger<LiveStreamHub> log)
{
    private readonly object _gate = new();
    private readonly Dictionary<string, CameraStream> _streams = [];

    /// <summary>
    /// Whether this camera's <i>view</i> profile is something MSE will play.
    ///
    /// Answered here rather than in the page, because "can the browser decode this" is a judgement
    /// about the fleet and belongs with the rest of the codec knowledge. Note it is a claim about
    /// the config, not about the wire - the session re-checks the SDP and refuses if the camera is
    /// really sending HEVC, because ONVIF has been caught reporting an H.265 encoder as H.264 on
    /// this very fleet.
    /// </summary>
    public static bool Supports(CameraConfig cam) =>
        cam.View is { Uri.Length: > 0, Codec: { } codec }
        && (codec.Contains("264", StringComparison.OrdinalIgnoreCase)
            || codec.Equals("AVC", StringComparison.OrdinalIgnoreCase));

    public async Task ServeAsync(CameraConfig cam, WebSocket socket, CancellationToken ct)
    {
        Subscriber? sub = null;

        // The stream can be shutting down between the lookup and the join, so take whatever the
        // dictionary holds and try again once if it has already closed its doors.
        for (var attempt = 0; attempt < 3 && sub is null; attempt++)
        {
            CameraStream stream;

            lock (_gate)
            {
                if (!_streams.TryGetValue(cam.Id, out var existing) || existing.Stopped)
                {
                    existing = new CameraStream(cam, log);

                    // Identity, not id: a stream that ends after its replacement is already in
                    // the dictionary must not evict the replacement on its way out.
                    var self = existing;
                    self.Stopping += () => Forget(cam.Id, self);

                    _streams[cam.Id] = existing;
                    existing.Start();
                }

                stream = existing;
            }

            sub = stream.Subscribe(socket);
            if (sub is null) Forget(cam.Id, stream);
        }

        if (sub is null)
        {
            await CloseAsync(socket, "The live stream for this camera would not start.");
            return;
        }

        try { await sub.RunAsync(ct); }
        finally { sub.Owner.Unsubscribe(sub); }
    }

    private void Forget(string id, CameraStream stream)
    {
        lock (_gate)
        {
            if (_streams.TryGetValue(id, out var held) && ReferenceEquals(held, stream))
                _streams.Remove(id);
        }
    }

    /// <param name="fatal">
    /// Whether reconnecting could ever help. A camera that dropped its session is transient and
    /// the page should retry; a camera whose substream the browser cannot decode is not, and
    /// retrying it forever is load on the camera for a picture that will never appear.
    /// </param>
    internal static async Task CloseAsync(WebSocket socket, string why, bool fatal = false)
    {
        if (socket.State is not (WebSocketState.Open or WebSocketState.CloseReceived)) return;

        try
        {
            // The reason travels as a normal text frame as well as in the close handshake: the
            // browser is not given the close reason in every case, and the page wants to say why
            // a tile fell back to stills rather than just showing a dead rectangle.
            var note = JsonSerializer.SerializeToUtf8Bytes(new { type = "error", message = why, fatal });
            await socket.SendAsync(note, WebSocketMessageType.Text, true, CancellationToken.None);
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "stream ended", CancellationToken.None);
        }
        catch (WebSocketException) { }
        catch (OperationCanceledException) { }
    }
}

/// <summary>
/// Raised when this camera can never be played in a browser - as opposed to the ordinary case of
/// a session that failed and will probably work on the next try. The distinction reaches the page,
/// which retries one and not the other.
/// </summary>
internal sealed class LiveUnsupportedException(string message) : Exception(message);

/// <summary>
/// One camera's RTSP session, turned into fragmented MP4 and fanned out to whoever is watching.
/// </summary>
internal sealed class CameraStream(CameraConfig cam, ILogger log)
{
    /// <summary>Raised once, when the session has ended and every viewer has been let go.</summary>
    public event Action? Stopping;

    /// <summary>
    /// How long the RTSP session is held open after the last viewer leaves.
    ///
    /// Not zero, because a page reload or a resize that re-renders the wall would otherwise tear
    /// down and rebuild a session per tile in the same second, and RTSP setup is the expensive
    /// part. Not long either, because an idle session is a session slot taken from the recorder.
    /// </summary>
    private static readonly TimeSpan Linger = TimeSpan.FromSeconds(5);

    private readonly object _gate = new();
    private readonly List<Subscriber> _subs = [];
    private readonly CancellationTokenSource _life = new();

    private byte[]? _init;
    private string? _ready;          // the JSON "ready" frame, once the codec is known
    private Task? _pump;


    public bool Stopped { get; private set; }

    public void Start() => _pump = Task.Run(() => PumpAsync(_life.Token));

    public Subscriber? Subscribe(WebSocket socket)
    {
        lock (_gate)
        {
            if (Stopped) return null;

            var sub = new Subscriber(this, socket);
            _subs.Add(sub);

            // Late joiners are caught up in Broadcast: they are handed the init segment and then
            // held until the next fragment that starts with a keyframe, because that is the only
            // place MSE may begin. On these cameras that is a wait of up to one GOP - 1.7-2.5s.
            if (_ready is not null && _init is not null) sub.Prime(_ready, _init);

            return sub;
        }
    }

    public void Unsubscribe(Subscriber sub)
    {
        lock (_gate)
        {
            _subs.Remove(sub);
            if (_subs.Count > 0) return;
        }

        _ = LingerThenStopAsync();
    }

    private async Task LingerThenStopAsync()
    {
        try { await Task.Delay(Linger, _life.Token); } catch (OperationCanceledException) { return; }

        lock (_gate)
        {
            if (_subs.Count > 0) return;
            Stopped = true;
        }

        log.LogInformation("live {Camera}: no viewers, stopping the RTSP session", cam.Id);
        _life.Cancel();
    }

    // ------------------------------------------------------------------ the session

    private async Task PumpAsync(CancellationToken ct)
    {
        var why = "The camera stopped sending.";
        var fatal = false;

        try
        {
            await SessionAsync(ct);
        }
        catch (OperationCanceledException) { why = "Stopped."; }
        catch (Exception ex)
        {
            why = ex.Message;
            fatal = ex is LiveUnsupportedException;
            log.LogWarning("live {Camera}: {Message}", cam.Id, ex.Message);
        }
        finally
        {
            List<Subscriber> leaving;

            lock (_gate)
            {
                Stopped = true;
                leaving = [.. _subs];
                _subs.Clear();
            }

            // Everyone is dropped when the session ends rather than being held for a reconnect.
            // A new session starts a new Fmp4Writer at decode time zero, and pushing that into a
            // SourceBuffer that is already an hour along is a mess for no gain - the page simply
            // reconnects, which rebuilds the MediaSource cleanly and makes the drop visible.
            foreach (var sub in leaving) sub.Finish(why, fatal);

            Stopping?.Invoke();
            _life.Dispose();
        }
    }

    private async Task SessionAsync(CancellationToken ct)
    {
        // Revealed per session and never held: the same rule the rest of the app follows.
        var pass = cam.Password.Reveal(w => log.LogWarning("live {Camera}: {Warning}", cam.Id, w))
            ?? throw new InvalidOperationException("This camera's password could not be read; re-enter it.");

        using var client = new RtspClient(new Uri(cam.View!.Uri), cam.Username, pass);
        await client.ConnectAsync(ct);

        var video = (await client.DescribeAsync(ct)).FirstOrDefault(m => m.IsVideo)
            ?? throw new RtspException("No video media in the SDP.");

        // The SDP is ground truth and the config is a hint. A camera that has been reconfigured
        // to HEVC since it was added would otherwise be handed to MSE as H.264 and produce a
        // black tile with no explanation.
        if (video.Codec?.Contains("264", StringComparison.OrdinalIgnoreCase) != true)
            throw new LiveUnsupportedException(
                $"This camera's substream is {video.Codec ?? "an unknown codec"}, which the browser " +
                "cannot decode. Run 'config rescan' and the wall will fall back to stills.");

        var depack = new H264Depacketiser();
        depack.SeedParameterSets(video.ParameterSets);

        await client.SetupAsync(video, ct);
        await client.PlayAsync(ct);

        log.LogInformation("live {Camera}: {Codec} {Width}x{Height} session open",
            cam.Id, video.Codec, cam.View.Width, cam.View.Height);

        // Fmp4Writer writes to a stream; here that stream is a buffer we drain after every call,
        // so each write becomes one WebSocket message. The init segment and each fragment are
        // exactly the units MSE wants appended, so no reframing is needed on either side.
        var buffer = new MemoryStream();
        Fmp4Writer? writer = null;

        // One frame is held back on purpose. Its duration is only knowable once the next frame's
        // RTP timestamp arrives, and a fragment whose duration is guessed makes the player's
        // timeline drift against the wall clock. The cost is one frame of latency - 250 ms on a
        // 4 fps Reolink - which is a fair price for a timeline that does not slide.
        EncodedFrame? pending = null;

        try
        {
        await foreach (var packet in client.ReadPacketsAsync(ct))
        {
            if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                is not { } frame) continue;

            if (writer is null)
            {
                // Nothing can be described until a keyframe has brought the parameter sets with
                // it - the depacketiser prepends them - so wait for one rather than emit an
                // init segment with no SPS in it.
                if (!frame.IsKeyframe) continue;

                writer = new Fmp4Writer(buffer, "H264", depack.ParameterSets);
                if (writer.Width == 0 || writer.Height == 0) { writer = null; continue; }

                writer.WriteInitSegment();

                var init = Drain(buffer);
                var ready = JsonSerializer.Serialize(new
                {
                    type = "ready",
                    codec = CodecString(depack.ParameterSets),
                    width = writer.Width,
                    height = writer.Height,
                    fps = cam.View.Fps
                });

                lock (_gate)
                {
                    _init = init;
                    _ready = ready;
                    foreach (var sub in _subs) sub.Prime(ready, init);
                }
            }

            if (pending is { } previous)
            {
                writer.WriteFragment([previous], frame.RtpTimestamp);
                Broadcast(Drain(buffer), previous.IsKeyframe);
            }

            pending = frame;
        }
        }
        finally
        {
            // TEARDOWN, not just a closed socket. Dropping the TCP connection leaves the session
            // registered on the camera, and a Reolink then replays every stream it still believes
            // in down the *next* connection - which is how one camera came to be sending three
            // interleaved copies of itself. Closing properly is what stops us causing that.
            await client.TeardownAsync(CancellationToken.None);

            if (client.ForeignPackets > 0)
                log.LogWarning("live {Camera}: dropped {Count} packets from other RTP sources - " +
                    "this camera is replaying stale sessions onto our connection",
                    cam.Id, client.ForeignPackets);
        }
    }

    private static byte[] Drain(MemoryStream buffer)
    {
        var bytes = buffer.ToArray();
        buffer.SetLength(0);        // also rewinds Position, since it is past the new length
        return bytes;
    }

    /// <summary>
    /// The RFC 6381 codec string MSE needs, which is the SPS's profile_idc, its constraint byte
    /// and its level_idc - the same three bytes avcC copies. Guessing it wrong is not a soft
    /// failure: <c>addSourceBuffer</c> throws and the tile never starts.
    /// </summary>
    private static string CodecString(IReadOnlyList<byte[]> parameterSets)
    {
        var sps = parameterSets.FirstOrDefault(n => n.Length > 3 && (n[0] & 0x1F) == 7);
        return sps is null ? "avc1.42E01E" : $"avc1.{sps[1]:X2}{sps[2]:X2}{sps[3]:X2}";
    }

    private void Broadcast(byte[] chunk, bool startsWithKeyframe)
    {
        if (chunk.Length == 0) return;

        lock (_gate)
            foreach (var sub in _subs) sub.Offer(chunk, startsWithKeyframe);
    }
}

/// <summary>One browser watching one camera.</summary>
internal sealed class Subscriber(CameraStream owner, WebSocket socket)
{
    /// <summary>
    /// How many messages may queue for a viewer before it is disconnected.
    ///
    /// Dropping fragments is not an option - every non-keyframe is a delta from its predecessor,
    /// so a hole in the middle of a GOP is smeared blocks until the next IDR. A viewer that
    /// cannot keep up is therefore cut loose, and its page reconnects and starts cleanly at the
    /// next keyframe. At one fragment per frame this is around thirty seconds of slack.
    /// </summary>
    private const int Backlog = 128;

    private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(Backlog) { SingleReader = true, FullMode = BoundedChannelFullMode.DropWrite });

    private bool _primed;           // has the init segment been queued
    private bool _waitingForKey = true;
    private string? _ending;
    private bool _fatal;

    public CameraStream Owner { get; } = owner;

    /// <summary>Queues the description and the init segment. Called under the stream's lock.</summary>
    public void Prime(string ready, byte[] init)
    {
        if (_primed) return;
        _primed = true;
        _waitingForKey = true;

        _queue.Writer.TryWrite(Encoding.UTF8.GetBytes(ready));
        _queue.Writer.TryWrite(init);
    }

    /// <summary>Called under the stream's lock, so it must not block.</summary>
    public void Offer(byte[] chunk, bool startsWithKeyframe)
    {
        if (!_primed) return;

        // The first media segment appended after an init segment has to be a random access
        // point; anything else and the decoder has nothing to start from.
        if (_waitingForKey)
        {
            if (!startsWithKeyframe) return;
            _waitingForKey = false;
        }

        if (!_queue.Writer.TryWrite(chunk))
        {
            _ending = "This viewer fell too far behind the camera.";
            _queue.Writer.TryComplete();
        }
    }

    public void Finish(string why, bool fatal = false)
    {
        _ending ??= why;
        _fatal |= fatal;
        _queue.Writer.TryComplete();
    }

    public async Task RunAsync(CancellationToken ct)
    {
        // A browser that navigates away closes the socket, and nothing else is ever read from it,
        // so a receive that completes is the signal to stop sending.
        var closed = WatchForCloseAsync(ct);

        try
        {
            await foreach (var chunk in _queue.Reader.ReadAllAsync(ct))
            {
                if (closed.IsCompleted) break;

                // The description is JSON and everything after it is fMP4. The page tells them
                // apart by frame type rather than by sniffing bytes.
                var kind = chunk.Length > 0 && chunk[0] == (byte)'{'
                    ? WebSocketMessageType.Text
                    : WebSocketMessageType.Binary;

                await socket.SendAsync(chunk, kind, true, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }

        await LiveStreamHub.CloseAsync(socket, _ending ?? "Stream ended.", _fatal);
    }

    private async Task WatchForCloseAsync(CancellationToken ct)
    {
        var scratch = new byte[256];

        try
        {
            while (socket.State == WebSocketState.Open)
            {
                var result = await socket.ReceiveAsync(scratch, ct);
                if (result.MessageType == WebSocketMessageType.Close) break;
            }
        }
        catch { }

        Finish("The viewer disconnected.");
    }
}

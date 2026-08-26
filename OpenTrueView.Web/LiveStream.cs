using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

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
    /// Whether this camera has a substream to offer at all. Deliberately <b>not</b> a judgement
    /// about codecs any more.
    ///
    /// <para>This used to answer "is the view profile H.264", and that refusal cost eight cameras
    /// their live tiles for two months on a false premise. The premise came from a real
    /// measurement - Chromium on this host refused an HEVC file FFmpeg decoded perfectly - but
    /// that file was <b>3840x2160</b>. Re-measured 2026-08-19 by feeding recorded fMP4 substream
    /// segments straight into a <c>SourceBuffer</c>: 320x240, 352x240, 640x360, 704x480 and
    /// 1024x480 HEVC <i>all played</i>, and only the 4K main stream still failed. The limit is
    /// picture size and decoder level, not the codec - and live video only ever uses the
    /// substream.</para>
    ///
    /// <para>So this refuses nothing on codec grounds, because <b>the browser is the only thing
    /// that can answer whether the browser can decode something</b>, the answer differs per
    /// viewing machine, and the page already handles a real decode failure by dropping back to
    /// stills. It is the same rule the codec, the dimensions and the keyframe interval are already
    /// governed by on this fleet, applied to the one place that was still deciding by
    /// inspection.</para>
    /// </summary>
    public static bool Supports(CameraConfig cam) => cam.View is { Uri.Length: > 0 };

    /// <summary>
    /// Whether there is a record stream to offer the expanded view. The same non-judgement as
    /// <see cref="Supports"/>: whether a browser can decode a 4K main stream is the browser's
    /// question - this host plays 4096x1944 H.264 and refuses the same picture in H.265, another
    /// machine answers differently - so the page attempts it and falls back to the still.
    /// </summary>
    public static bool SupportsMain(CameraConfig cam) => cam.Record is { Uri.Length: > 0 };

    /// <param name="audio">
    /// Carry the camera's microphone as a second track in the same fragmented MP4.
    ///
    /// <para><b>Its own session, deliberately.</b> A stream with audio and one without produce
    /// different init segments and cannot share a fan-out, so this keys a session of its own -
    /// which is exactly what <c>main</c> beside it already does, and for the same reason. That is
    /// affordable because listening is inherently the one-camera case: nobody wants fourteen tiles
    /// talking at once, and the phone shows one camera at a time. It costs one more RTSP session
    /// on that camera <i>while somebody is actually listening</i>, and the five-second linger
    /// takes it away again.</para>
    /// </param>
    public async Task ServeAsync(CameraConfig cam, bool main, Listening listening, WebSocket socket, CancellationToken ct)
    {
        Subscriber? sub = null;

        // Keyed per tier as well as per camera: the expanded view watching the main stream must
        // not be handed the substream session the tiles share, or vice versa. And per audio, for
        // the reason above - the init segments differ, so these are not the same stream.
        var key = $"{cam.Id}|{(main ? "main" : "sub")}{(listening == Listening.Allowed ? "|listen" : "")}";

        // The stream can be shutting down between the lookup and the join, so take whatever the
        // dictionary holds and try again once if it has already closed its doors.
        for (var attempt = 0; attempt < 3 && sub is null; attempt++)
        {
            CameraStream stream;

            lock (_gate)
            {
                if (!_streams.TryGetValue(key, out var existing) || existing.Stopped)
                {
                    existing = new CameraStream(cam, main, listening, log);

                    // Identity, not id: a stream that ends after its replacement is already in
                    // the dictionary must not evict the replacement on its way out.
                    var self = existing;
                    self.Stopping += () => Forget(key, self);

                    _streams[key] = existing;
                    existing.Start();
                }

                stream = existing;
            }

            sub = stream.Subscribe(socket);
            if (sub is null) Forget(key, stream);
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
/// What a caller asked for in the way of sound, and whether the site allows it.
///
/// <para>Three values rather than a bool, because <b>"did not ask"</b> and <b>"asked and the site
/// has not switched this camera on"</b> are different answers and a caller can act on only one of
/// them. Collapsing them is how a phone app ends up showing a listen button that does nothing and
/// says nothing.</para>
/// </summary>
public enum Listening
{
    /// <summary>No audio was requested. The stream is byte-identical to what it always was.</summary>
    NotAsked,

    /// <summary>Requested, and this camera is opted in.</summary>
    Allowed,

    /// <summary>Requested, and this camera is not opted in. Video is still served.</summary>
    NotEnabled
}

/// <summary>
/// Raised when retrying cannot help: a camera that can never be played in a browser, or a stored
/// password that will not open until somebody re-enters it - as opposed to the ordinary case of
/// a session that failed and will probably work on the next try. The distinction reaches the page,
/// which retries one and not the other.
/// </summary>
internal sealed class LiveUnsupportedException(string message) : Exception(message);

/// <summary>
/// One camera's RTSP session - the substream for the tiles, or the record stream for an expanded
/// view that zoomed in - turned into fragmented MP4 and fanned out to whoever is watching.
/// </summary>
internal sealed class CameraStream(CameraConfig cam, bool main, Listening listening, ILogger log)
{
    /// <summary>The profile this session pulls. Chosen once; a stream is one tier for its life.</summary>
    private ProfileRef Profile => (main ? cam.Record : cam.View)!;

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
        //
        // Fatal, not retried: a password that will not decrypt does not start decrypting on the
        // next backoff, so retrying is a websocket accept, a config load and a DPAPI attempt per
        // tile per backoff, forever - and the page's stills layer already covers the camera.
        var pass = cam.Password.Reveal(w => log.LogWarning("live {Camera}: {Warning}", cam.Id, w))
            ?? throw new LiveUnsupportedException("This camera's password could not be read; re-enter it.");

        using var client = new RtspClient(new Uri(Profile.Uri), cam.Username, pass);
        await client.ConnectAsync(ct);

        // The whole SDP is kept, not just the video section. Described ONCE: asking a second
        // time after SETUP to go and find the audio track is what cost cam-24 every clip it
        // should have recorded - Dahua enforces the RTSP state machine and answers 455.
        var media = await client.DescribeAsync(ct);

        var video = media.FirstOrDefault(m => m.IsVideo)
            ?? throw new RtspException("No video media in the SDP.");

        // The SDP is ground truth and the config is a hint - ONVIF has been caught on this fleet
        // reporting an H.265 encoder as H.264, because Media1 has no legal H265 value. So the
        // depacketiser is chosen from what the camera is about to send, never from what it was
        // recorded as offering.
        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" or "AVC" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            var other => throw new LiveUnsupportedException(
                $"This camera's {(main ? "main stream" : "substream")} is {other ?? "an unknown codec"}, " +
                "which is neither H.264 nor H.265, so there is nothing to hand a browser. " +
                "The wall stays on stills.")
        };

        var hevc = depack is H265Depacketiser;
        depack.SeedParameterSets(video.ParameterSets);

        await client.SetupAsync(video, ct);

        // Audio after video, so video keeps channel 0 and nothing about the existing path moves.
        // The same order, the same channel and the same construction as ClipRecorder, because a
        // second way of doing this is a second thing to get subtly wrong on a track whose failure
        // sounds like noise rather than looking like a broken picture.
        AudioDepacketiser? audioDepack = null;
        var audioChannel = -1;
        Fmp4Writer.AudioTrack? audioTrack = null;
        string? audioRefused = null;

        if (listening == Listening.NotEnabled)
        {
            audioRefused = "listening is not switched on for this camera";
        }
        else if (listening == Listening.Allowed)
        {
            var audioMedia = media.FirstOrDefault(m => m.IsAudio);

            // Which tier, in words, because it is the difference between "this camera has no
            // microphone" and "ask the other stream" - cam-22 on this fleet offers audio on its
            // main stream and none at all on its substream.
            if (audioMedia is null)
                audioRefused = $"this camera offers no audio on its {(main ? "main stream" : "substream")}";
            else if (AudioDepacketiser.For(audioMedia) is not { } made)
                audioRefused = $"this camera's audio is {audioMedia.Codec ?? "an unknown format"}, " +
                               "which is not one this can carry";
            else
            {
                audioDepack = made;
                await client.SetupAsync(audioMedia, ct, channel: 2);

                // The GRANTED channel, never the requested one. A camera may hand back a
                // different pair than it was asked for - cam-17 does exactly that on the
                // backchannel - and reading the request back would point the audio at a channel
                // nothing arrives on.
                audioChannel = client.Interleaved[audioMedia];

                log.LogInformation("live {Camera}: video on channel {Video}, audio on channel {Audio}",
                    cam.Id, client.Interleaved[video], audioChannel);

                audioTrack = new Fmp4Writer.AudioTrack(
                    made.Kind, (uint)made.ClockRate, made.Channels,
                    (made as AacDepacketiser)?.Config ?? []);
            }

            if (audioRefused is not null)
                log.LogInformation("live {Camera}: listening asked for, but {Why}", cam.Id, audioRefused);
        }

        await client.PlayAsync(ct);

        log.LogInformation("live {Camera}: {Codec} {Width}x{Height} {Tier} session open{Audio}",
            cam.Id, video.Codec, Profile.Width, Profile.Height, main ? "main-stream" : "substream",
            audioTrack is null ? "" : $", listening in {audioDepack!.Kind} {audioDepack.ClockRate} Hz");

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

        // Audio accumulated since the last fragment went out, and where the track begins.
        //
        // Anything that arrives before the first video keyframe is dropped rather than held: the
        // file has no timeline until the writer exists, and audio cannot be placed before the
        // picture it belongs beside. A listener therefore starts hearing at the same moment they
        // start seeing, which is the only honest place to start.
        var audioPending = new List<AudioFrame>();
        var audioStarted = false;
        DateTimeOffset videoStart = default;

        try
        {
        await foreach (var packet in client.ReadPacketsAsync(ct))
        {
            // Audio first, and never through the video depacketiser. The two arrive on one
            // socket and are told apart by the interleaved channel the camera granted.
            if (packet.Channel == audioChannel && audioDepack is not null)
            {
                if (writer is not null)
                    foreach (var au in audioDepack.Push(packet.Payload, packet.Timestamp, DateTimeOffset.UtcNow))
                        audioPending.Add(au);

                continue;
            }

            if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                is not { } frame) continue;

            if (writer is null)
            {
                // Nothing can be described until a keyframe has brought the parameter sets with
                // it - the depacketiser prepends them - so wait for one rather than emit an
                // init segment with no SPS in it.
                if (!frame.IsKeyframe) continue;

                writer = new Fmp4Writer(buffer, hevc ? "H265" : "H264", depack.ParameterSets,
                                        audio: audioTrack);
                if (writer.Width == 0 || writer.Height == 0) { writer = null; continue; }

                videoStart = frame.Utc;
                writer.WriteInitSegment();

                var mse = CodecString(depack.ParameterSets, hevc) + AudioCodecString(audioTrack);

                // Logged because it is the one value here that a browser can reject outright: a
                // wrong RFC 6381 string makes addSourceBuffer throw and the tile never starts, and
                // when that happens this line is what says which camera and which string.
                log.LogInformation("live {Camera}: offering {Codec} as {Mse}", cam.Id, video.Codec, mse);

                var init = Drain(buffer);
                // What the stream actually contains, not what was asked for. A client that
                // asked to listen and got a camera with no microphone must be able to say so
                // rather than waiting for sound that is never coming.
                var ready = JsonSerializer.Serialize(new
                {
                    type = "ready",
                    codec = mse,
                    width = writer.Width,
                    height = writer.Height,
                    fps = Profile.Fps,
                    audio = audioTrack is null ? null : new
                    {
                        codec = audioDepack!.Kind.ToString().ToLowerInvariant(),
                        rate = audioDepack.ClockRate,
                        channels = audioDepack.Channels
                    },
                    audioUnavailable = audioRefused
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
                // Where the audio track begins on the timeline, set once. Both tracks start at
                // zero unless told otherwise, so audio that really began a fraction of a second
                // after the first picture would otherwise be pulled forward to sit under it -
                // silently, and permanently out of step by that much.
                if (audioTrack is not null && !audioStarted && audioPending.Count > 0)
                {
                    writer.StartAudioAt(audioPending[0].Utc - videoStart);
                    audioStarted = true;
                }

                writer.WriteFragment([previous], frame.RtpTimestamp, audioPending);
                if (audioPending.Count > 0) audioPending.Clear();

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
    /// The RFC 6381 codec string MSE needs. Guessing it wrong is not a soft failure:
    /// <c>addSourceBuffer</c> throws and the tile never starts.
    /// </summary>
    private static string CodecString(IReadOnlyList<byte[]> parameterSets, bool hevc) =>
        hevc ? HevcCodecString(parameterSets) : AvcCodecString(parameterSets);

    /// <summary>
    /// The audio half of the RFC 6381 string, or empty for a video-only stream.
    ///
    /// <para><b>G.711 is named honestly and that is a decision.</b> <c>ulaw</c> and <c>alaw</c>
    /// are the real MP4 sample entry types and are what the file actually contains, and no browser
    /// MSE implementation decodes either - so a page that appends one will have
    /// <c>addSourceBuffer</c> throw. That is the correct outcome and the page is written to expect
    /// it: the alternative is naming something the file is not, which turns a clean refusal at the
    /// door into a decoder failure halfway through, on the one track where a failure sounds like
    /// noise instead of looking like a broken picture.</para>
    ///
    /// <para>Which is also why a native app is where this lands first. It gets the same bytes and
    /// has no such restriction - decoding G.711 is a 256-entry lookup table - and on this fleet
    /// seven of the eleven microphones are G.711.</para>
    /// </summary>
    private static string AudioCodecString(Fmp4Writer.AudioTrack? audio) => audio?.Kind switch
    {
        AudioKind.Aac  => ",mp4a.40.2",
        AudioKind.Pcmu => ",ulaw",
        AudioKind.Pcma => ",alaw",
        _ => ""
    };

    /// <summary>H.264: profile_idc, the constraint byte and level_idc - the three bytes avcC copies.</summary>
    private static string AvcCodecString(IReadOnlyList<byte[]> parameterSets)
    {
        var sps = parameterSets.FirstOrDefault(n => n.Length > 3 && (n[0] & 0x1F) == 7);
        return sps is null ? "avc1.42E01E" : $"avc1.{sps[1]:X2}{sps[2]:X2}{sps[3]:X2}";
    }

    /// <summary>
    /// H.265, which is a great deal fussier than H.264 and where every part of the format is a
    /// place to get it wrong. The string is <c>hvc1.{space}{profile}.{compat}.{tier}{level}.{constraints}</c>,
    /// e.g. <c>hvc1.1.6.L93.B0</c>, and the fields come from profile_tier_level in the SPS - the
    /// same twelve bytes <see cref="Fmp4Writer"/> copies into hvcC, at the same offset, for the
    /// same reason: they are laid out in exactly the order both records want them.
    ///
    /// <para>Two traps live in here. The <b>compatibility flags are written in reverse bit
    /// order</b> - the Main profile's 0x60000000 becomes the "6" everyone recognises in
    /// <c>hvc1.1.6.…</c> - and the <b>six constraint bytes drop their trailing zeros</b>, which is
    /// why the string usually ends at ".B0" rather than carrying five more empty bytes.</para>
    /// </summary>
    private static string HevcCodecString(IReadOnlyList<byte[]> parameterSets)
    {
        // HEVC NAL header is two bytes with the type at bits 1-6 of the first; SPS is type 33.
        var sps = parameterSets.FirstOrDefault(n => n.Length >= 15 && (n[0] >> 1 & 0x3F) == 33);

        // Main profile at level 3.1 - a deliberate lowest-common-denominator guess for a camera
        // whose SPS never arrived, and the tile falls back to stills if it is wrong anyway.
        if (sps is null) return "hvc1.1.6.L93.B0";

        // Emulation prevention undone first, or profile_tier_level is read at the wrong offsets -
        // it is mostly zero bytes and therefore full of inserted 0x03s. Skipping this produced
        // `hvc1.1.C0000006.L0.…` on this fleet, a string naming level zero. Same trap as hvcC,
        // and the same fix.
        var body = BitReader.Unescape(sps, 2);
        if (body.Length < 13) return "hvc1.1.6.L93.B0";

        // body[0] is vps_id / max_sub_layers / nesting; profile_tier_level follows it.
        var ptl = body.AsSpan(1, 12);

        var space = (ptl[0] >> 6) & 0x03;          // 0 is the only value in practice
        var tier = (ptl[0] >> 5) & 0x01;
        var profile = ptl[0] & 0x1F;

        var compat = (uint)(ptl[1] << 24 | ptl[2] << 16 | ptl[3] << 8 | ptl[4]);

        uint reversed = 0;
        for (var i = 0; i < 32; i++) { reversed = reversed << 1 | compat & 1; compat >>= 1; }

        var text = new StringBuilder("hvc1.");

        if (space > 0) text.Append((char)('A' + space - 1));
        text.Append(profile).Append('.').Append(reversed.ToString("X"));
        text.Append('.').Append(tier == 0 ? 'L' : 'H').Append(ptl[11]);

        // The six constraint bytes, least significant first, with trailing zero bytes omitted.
        var constraints = ptl.Slice(5, 6).ToArray();
        var last = Array.FindLastIndex(constraints, b => b != 0);

        for (var i = 0; i <= last; i++) text.Append('.').Append(constraints[i].ToString("X2"));

        return text.ToString();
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

    // Wait, not DropWrite: under Wait a full channel's TryWrite returns false, which is what
    // arms the cut-loose branch in Offer. DropWrite returns true and discards the fragment in
    // silence - the mid-GOP hole described above, with the viewer never disconnected to recover.
    private readonly Channel<byte[]> _queue = Channel.CreateBounded<byte[]>(
        new BoundedChannelOptions(Backlog) { SingleReader = true, FullMode = BoundedChannelFullMode.Wait });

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

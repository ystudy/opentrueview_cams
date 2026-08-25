using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// Talking through a camera's speaker: PCM in over a WebSocket, G.711 RTP out over the camera's
/// ONVIF backchannel.
///
/// <para><b>This is the only thing in Open True View that emits.</b> Everything else here reads a
/// camera, a disk or a config; this puts a sound into a room. That is why it is operator-only,
/// why it is off per camera until somebody switches it on, why it is written to the event log,
/// and why only one person can hold a camera at a time.</para>
///
/// <para><b>One talker per camera, refused rather than queued.</b> Two people talking at once
/// does not mix, it interleaves - two RTP streams with two sequence numbers into one decoder,
/// which is noise. A refusal is a thing a client can show; a queue would leave somebody speaking
/// into a camera that plays them thirty seconds later.</para>
///
/// <para><b>The wire contract in is plain 16-bit PCM, mono, little-endian, at the rate the ready
/// frame names.</b> Not G.711: which law a camera takes varies across this fleet - cam-17 offers
/// A-law and µ-law, cam-23 wants µ-law at 16 kHz - so a client that encoded would have to know
/// each camera's menu and would be wrong the first time one was replaced. The rate is named
/// rather than assumed for the same reason.</para>
/// </summary>
public sealed class TalkStreamHub(ILogger<TalkStreamHub> log)
{
    private readonly object _gate = new();
    private readonly HashSet<string> _busy = [];

    /// <summary>
    /// How much unsent audio may pile up before the oldest is dropped.
    ///
    /// <para><b>Dropped, not buffered</b>, and this is the opposite of the rule the live video
    /// path follows. There a hole in a GOP is smeared blocks until the next IDR, so a viewer that
    /// falls behind is cut loose to reconnect cleanly. Here the payload is somebody's voice
    /// arriving in real time: a gap is a gap, and half a second of latency is worse than a
    /// missing syllable because the speaker cannot hear themselves being late.</para>
    /// </summary>
    private static readonly TimeSpan Backlog = TimeSpan.FromMilliseconds(400);

    public async Task ServeAsync(CameraConfig cam, WebSocket socket, Actor who, CancellationToken ct)
    {
        lock (_gate)
        {
            if (!_busy.Add(cam.Id))
            {
                _ = LiveStreamHub.CloseAsync(socket,
                    "Somebody else is already talking through this camera.", fatal: true);
                return;
            }
        }

        try { await TalkAsync(cam, socket, who, ct); }
        catch (OperationCanceledException) { }
        catch (WebSocketException ex)
        {
            // A talker walking away is the ordinary end of a talk session, not a fault. A phone
            // losing signal mid-sentence closes without a handshake every time, and logging that
            // as a warning would fill the log of a site where talkback is working perfectly.
            log.LogInformation("talk {Camera}: the talker disconnected ({Message})", cam.Id, ex.Message);
        }
        catch (Exception ex)
        {
            log.LogWarning("talk {Camera}: {Message}", cam.Id, ex.Message);
            await LiveStreamHub.CloseAsync(socket, ex.Message, fatal: ex is LiveUnsupportedException);
        }
        finally
        {
            lock (_gate) _busy.Remove(cam.Id);
        }
    }

    private async Task TalkAsync(CameraConfig cam, WebSocket socket, Actor who, CancellationToken ct)
    {
        var pass = cam.Password.Reveal(w => log.LogWarning("talk {Camera}: {Warning}", cam.Id, w))
            ?? throw new LiveUnsupportedException("This camera's password could not be read; re-enter it.");

        // The backchannel lives on the camera's own stream URI, so the record profile is where it
        // is asked for. Which tier is irrelevant to sound going the other way - nothing about the
        // video is set up here at all.
        var uri = (cam.Record ?? cam.View)?.Uri
            ?? throw new LiveUnsupportedException("This camera has no stream to talk through.");

        using var client = new RtspClient(new Uri(uri), cam.Username, pass);
        await client.ConnectAsync(ct);

        // Asked for with the Require header, ONCE. RFC 2326 obliges a camera that does not
        // understand the option to refuse with 551 rather than quietly returning its ordinary
        // SDP, which is what makes "this camera has no backchannel" a status code instead of an
        // absence somebody has to interpret.
        var media = await client.DescribeAsync(ct, backchannel: true);

        var back = Backchannel(media)
            ?? throw new LiveUnsupportedException(
                "This camera offered no backchannel, so there is nothing to talk through.");

        var format = Probe.Backchannel.Choose(back)
            ?? throw new LiveUnsupportedException(
                "This camera's backchannel offers no format this can send - it wants " +
                string.Join(", ", back.Formats.Select(f => f.Summary)) + ".");

        // Only the backchannel is set up. There is no reason to pull video down a session whose
        // whole purpose is to push sound up, and on a fleet where every camera is already carrying
        // sessions from the recorder and from Blue Iris, an unnecessary video track is a real cost
        // charged for nothing.
        await client.SetupAsync(back, ct, channel: 0);
        var channel = client.Interleaved[back];

        await client.PlayAsync(ct);

        var samplesPerPacket = (int)(format.Rate * Probe.Backchannel.PacketLength.TotalSeconds);
        var bytesPerPacket = samplesPerPacket * 2;          // 16-bit mono in

        log.LogInformation("talk {Camera}: {Who} is talking, {Format}, channel {Channel}",
            cam.Id, who.Name, format.Summary, channel);

        var ready = JsonSerializer.Serialize(new
        {
            type = "ready",
            send = "pcm_s16le",
            rate = format.Rate,
            channels = 1,
            packetMs = (int)Probe.Backchannel.PacketLength.TotalMilliseconds,
            codec = format.Format.Codec
        });

        await socket.SendAsync(Encoding.UTF8.GetBytes(ready), WebSocketMessageType.Text, true, ct);

        var ssrc = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);
        var sequence = (ushort)Random.Shared.Next(0, ushort.MaxValue);
        var timestamp = (uint)Random.Shared.Next(int.MinValue, int.MaxValue);

        // The first packet of a burst carries the marker bit, which is what RFC 3551 says it means
        // for audio: a talkspurt beginning after silence.
        var starting = true;

        var pending = new List<byte>(bytesPerPacket * 4);
        var maxPending = (int)(format.Rate * 2 * Backlog.TotalSeconds);

        var scratch = new byte[64 * 1024];
        var packets = 0;

        try
        {
            while (socket.State == WebSocketState.Open && !ct.IsCancellationRequested)
            {
                var result = await socket.ReceiveAsync(scratch, ct);

                if (result.MessageType == WebSocketMessageType.Close) break;

                // A text frame is a control message, not audio. Nothing sends one today; treating
                // it as samples would put the bytes of a JSON object through somebody's speaker.
                if (result.MessageType != WebSocketMessageType.Binary) continue;

                pending.AddRange(scratch.AsSpan(0, result.Count));

                // A client that bursts must not be forwarded as a burst: the camera would play it
                // faster than real time and then fall silent. The oldest goes, because the newest
                // is what the person is saying now.
                if (pending.Count > maxPending)
                {
                    var drop = pending.Count - maxPending;
                    pending.RemoveRange(0, drop - (drop % 2));      // whole samples only
                    starting = true;                                 // a gap ends the talkspurt
                }

                while (pending.Count >= bytesPerPacket)
                {
                    var chunk = System.Runtime.InteropServices.CollectionsMarshal.AsSpan(pending)[..bytesPerPacket];
                    var payload = G711.Encode(chunk, format.Law);

                    var packet = Probe.Backchannel.Packet(
                        (byte)format.Format.PayloadType, sequence, timestamp, ssrc, payload, starting);

                    await client.SendInterleavedAsync(channel, packet, ct);

                    pending.RemoveRange(0, bytesPerPacket);
                    sequence++;
                    timestamp += (uint)samplesPerPacket;
                    starting = false;
                    packets++;
                }
            }
        }
        finally
        {
            log.LogInformation("talk {Camera}: {Who} stopped after {Packets} packet(s)",
                cam.Id, who.Name, packets);

            // Only when sound actually left. A session that negotiated and carried nothing is not
            // somebody talking through a camera, and recording it as such would put a line in the
            // one log that exists to say a voice went into the property.
            // How much AUDIO went in, not how long the socket was held. They differ by however
            // long the client sat connected without speaking, and the question this entry answers
            // is how much sound went into the property - so it is counted in packets, which is
            // the only thing here that maps one to one onto sound leaving the speaker.
            if (packets > 0)
                SiteEvents.Talked(who, cam, packets * Probe.Backchannel.PacketLength, format.Summary);

            // TEARDOWN, not a dropped socket - the same rule the live path follows, and the same
            // reason: a session left registered is one a Reolink replays onto the next connection.
            await client.TeardownAsync(CancellationToken.None);
        }

        await LiveStreamHub.CloseAsync(socket, "Finished talking.");
    }

    /// <summary>
    /// Which media section is the backchannel.
    ///
    /// <para><b>Chosen by its direction attribute, which was measured rather than assumed.</b>
    /// All six cameras on this fleet that offer one mark it <c>sendonly</c> - which reads like the
    /// opposite of what it means, because SDP directions are written from the point of view of
    /// whoever composed the SDP, and that is the camera. Their microphone tracks are
    /// <c>recvonly</c> or unmarked.</para>
    ///
    /// <para>The fallback is the <b>last</b> audio section, because a backchannel is appended to
    /// the ordinary description when the Require header asks for it - which is exactly how
    /// <see cref="CameraAudio"/> detects one, by diffing against a plain DESCRIBE. Doing that diff
    /// here would cost a second DESCRIBE on every press of the button, so the direction is used
    /// first and this only catches a camera that marks it some other way.</para>
    /// </summary>
    private static SdpMedia? Backchannel(List<SdpMedia> media)
    {
        var audio = media.Where(m => m.IsAudio).ToList();

        return audio.FirstOrDefault(m => m.Direction == "sendonly")
            ?? (audio.Count > 1 ? audio[^1] : null);
    }
}

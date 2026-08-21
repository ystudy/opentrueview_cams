using System.Diagnostics;
using CamWatch.Probe;

namespace CamWatch.Web;

/// <summary>
/// One frame of a camera's substream, in exactly the geometry pixel detection works in, for
/// somebody to draw a detection zone on.
///
/// <para><b>Why not the snapshot path.</b> The obvious canvas is the picture the wall already
/// polls, and it is the wrong one. Cameras on this fleet ignore the profile on a snapshot
/// request - it is written up under the live wall, and it is still true: asked for cam-23's
/// substream, the camera returns the same 3840x2160 main-stream JPEG it returns for the main
/// profile. Meanwhile that camera's substream is <b>352x240</b>, which is 4:3, and the detector
/// scales it to 160x90, which is 16:9. So the detector's picture is that substream stretched,
/// and a rectangle drawn on the main-stream snapshot would be a rectangle in a different
/// coordinate space. Nothing would look wrong; the zone would simply cover the wrong part of the
/// scene, and a zone covering the wrong part of the scene is invisible by construction - what it
/// suppresses just never happens.</para>
///
/// <para>So this pulls the substream itself, over the same RTSP client the recorder uses, and
/// scales it the same way the detector does - to 16:9 regardless of what shape it arrived in.
/// What comes back is what the differencer sees, in colour and large enough to recognise.</para>
///
/// <para>Cached, because it costs an RTSP session: opening one per keystroke on a settings page
/// is real load on a camera that is also recording.</para>
/// </summary>
public sealed class ZoneFrame(ILogger<ZoneFrame> log)
{
    private readonly Dictionary<string, (DateTimeOffset At, byte[] Jpeg)> _cache = new();
    private readonly SemaphoreSlim _gate = new(2);

    /// <summary>Long enough that opening a few cards costs one session each, short enough to refresh.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);

    public async Task<byte[]?> GetAsync(CameraConfig cam, bool force, CancellationToken ct)
    {
        lock (_cache)
            if (!force && _cache.TryGetValue(cam.Id, out var hit)
                && DateTimeOffset.UtcNow - hit.At < Fresh)
                return hit.Jpeg;

        await _gate.WaitAsync(ct);

        try
        {
            var jpeg = await GrabAsync(cam, ct);
            if (jpeg is null) return null;

            lock (_cache) _cache[cam.Id] = (DateTimeOffset.UtcNow, jpeg);
            return jpeg;
        }
        catch (Exception ex)
        {
            log.LogWarning("zone frame {Camera}: {Message}", cam.Id, ex.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<byte[]?> GrabAsync(CameraConfig cam, CancellationToken ct)
    {
        if (cam.View?.Uri is not { Length: > 0 } uri) return null;

        var pass = cam.Password.Reveal(w => log.LogWarning("zone frame {Camera}: {Warning}", cam.Id, w));
        if (pass is null) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));

        using var client = new RtspClient(new Uri(uri), cam.Username, pass);
        await client.ConnectAsync(timeout.Token);

        var video = (await client.DescribeAsync(timeout.Token)).FirstOrDefault(m => m.IsVideo);
        if (video is null) return null;

        // From the SDP, never from the config: this fleet has been caught reporting an H.265
        // encoder as H.264, and a frame handed to the wrong decoder is not a picture.
        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" or "AVC" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            _ => null!
        };

        if (depack is null) return null;

        depack.SeedParameterSets(video.ParameterSets);

        await client.SetupAsync(video, timeout.Token);
        await client.PlayAsync(timeout.Token);

        try
        {
            // A keyframe and the one after it. One alone decodes, but some firmware here emits a
            // first IDR on PLAY that is visibly darker than the stream settles to, and a picture
            // somebody is about to draw on should look like the scene rather than like the
            // moment a session opened.
            var annexB = new MemoryStream();
            var frames = 0;

            await foreach (var packet in client.ReadPacketsAsync(timeout.Token))
            {
                if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                    is not { } frame) continue;

                if (frames == 0 && !frame.IsKeyframe) continue;

                annexB.Write(frame.Data);
                if (++frames >= 2) break;
            }

            if (frames == 0) return null;

            return await RenderAsync(annexB.ToArray(), depack is H265Depacketiser, timeout.Token);
        }
        finally
        {
            await client.TeardownAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Decodes the frame and forces it to 16:9 - the same stretch <c>scale=160:90</c> applies in
    /// the detector, which does not preserve aspect ratio either. A 4:3 substream therefore looks
    /// slightly wide here, and that is correct rather than a bug: it is the shape the differencer
    /// is working in, and the shape a zone's fractions refer to.
    /// </summary>
    private static async Task<byte[]?> RenderAsync(byte[] annexB, bool hevc, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("ffmpeg",
            $"-hide_banner -loglevel error -flags low_delay -probesize 32 -analyzeduration 500000 " +
            $"-f {(hevc ? "hevc" : "h264")} -i pipe:0 -frames:v 1 -vf scale=640:360 -q:v 4 -f mjpeg pipe:1")
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var ffmpeg = Process.Start(psi);
        if (ffmpeg is null) return null;

        var output = new MemoryStream();
        var drain = ffmpeg.StandardOutput.BaseStream.CopyToAsync(output, ct);
        var errors = ffmpeg.StandardError.ReadToEndAsync(ct);

        try
        {
            await ffmpeg.StandardInput.BaseStream.WriteAsync(annexB, ct);
            await ffmpeg.StandardInput.BaseStream.FlushAsync(ct);
        }
        catch (IOException) { /* ffmpeg had enough after one frame */ }

        ffmpeg.StandardInput.Close();

        await drain;
        await errors;
        await ffmpeg.WaitForExitAsync(ct);

        return output.Length > 0 ? output.ToArray() : null;
    }
}

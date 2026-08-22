using System.Diagnostics;

namespace OpenTrueView.Probe;

/// <summary>
/// One picture from a camera's substream, in exactly the geometry pixel detection works in.
///
/// <para><b>Not the snapshot path</b>, and that is the whole reason this exists. Cameras on this
/// fleet ignore the profile on a snapshot request: asked for cam-23's substream, the camera
/// returns the same 3840x2160 main-stream JPEG it returns for the main profile. Meanwhile that
/// camera's substream is 352x240, which is 4:3, and detection scales to 16:9 - so a snapshot is a
/// picture of the same scene in a different coordinate space, and anything measured on it lands
/// somewhere else. For a detection zone that means suppressing the wrong part of the view; for a
/// classifier's boxes it means drawing them over the wrong part of the picture. Neither looks
/// wrong.</para>
///
/// <para>Extracted out of the web app when <c>config ai --try</c> became a second caller - the
/// fifth thing shared this way after probing, health, tuning and clocks, and for the same reason:
/// what would drift between two copies is <i>which picture the measurement was made on</i>, and
/// the wrong copy would not announce itself.</para>
/// </summary>
public static class SubstreamFrame
{
    /// <summary>
    /// Pulls a keyframe and the frame after it off the substream, as Annex-B.
    ///
    /// <para>Two frames rather than one: a single IDR decodes perfectly well, but some firmware
    /// here emits a first keyframe on PLAY that is visibly darker than the stream settles to, and
    /// a picture somebody is about to draw on - or a picture a classifier is about to be judged
    /// by - should look like the scene rather than like the moment a session opened.</para>
    /// </summary>
    public static async Task<(byte[] AnnexB, bool Hevc)?> GrabAsync(
        CameraConfig cam, Action<string>? log, CancellationToken ct)
    {
        if (cam.View?.Uri is not { Length: > 0 } uri) return null;

        var pass = cam.Password.Reveal(w => log?.Invoke(w));
        if (pass is null) return null;

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));

        using var client = new RtspClient(new Uri(uri), cam.Username, pass);
        await client.ConnectAsync(timeout.Token);

        var video = (await client.DescribeAsync(timeout.Token)).FirstOrDefault(m => m.IsVideo);
        if (video is null) return null;

        // From the SDP, never from the config: this fleet has been caught reporting an H.265
        // encoder as H.264, and a frame handed to the wrong decoder is not a picture.
        DepacketiserBase? depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" or "AVC" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            _ => null
        };

        if (depack is null) return null;

        depack.SeedParameterSets(video.ParameterSets);

        await client.SetupAsync(video, timeout.Token);
        await client.PlayAsync(timeout.Token);

        try
        {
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

            return frames == 0 ? null : (annexB.ToArray(), depack is H265Depacketiser);
        }
        finally
        {
            await client.TeardownAsync(CancellationToken.None);
        }
    }

    /// <summary>
    /// Decodes those frames to a JPEG at a given size, <b>stretching</b> rather than preserving
    /// the aspect ratio - which is the same thing <c>scale=160:90</c> does in the differencer and
    /// what the classifier's input scaling does. A 4:3 substream therefore comes out slightly
    /// wide, and that is correct rather than a bug: it is the shape the measurements are in, and
    /// the shape any fraction returned about them refers to.
    /// </summary>
    public static async Task<byte[]?> RenderAsync(
        byte[] annexB, bool hevc, int width, int height, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("ffmpeg",
            $"-hide_banner -loglevel error -flags low_delay -probesize 32 -analyzeduration 500000 " +
            $"-f {(hevc ? "hevc" : "h264")} -i pipe:0 -frames:v 1 " +
            $"-vf scale={width}:{height} -q:v 4 -f mjpeg pipe:1")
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

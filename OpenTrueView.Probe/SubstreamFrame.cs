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
    public static Task<(byte[] AnnexB, bool Hevc)?> GrabAsync(
        CameraConfig cam, Action<string>? log, CancellationToken ct) =>
        GrabFromAsync(cam, cam.View?.Uri, log, ct);

    /// <summary>
    /// The same grab off the <b>record</b> profile - the full-resolution stream the clips are cut
    /// from. It exists for one measured reason: a camera's snapshot path and its video path are
    /// independent encoders, and on cam-17 the JPEG encoder tops out at 1024x480 while the stream
    /// records 4096x1944 - so a "main stream" still served from the snapshot was a quarter of the
    /// detail the camera actually has. The caller decides *when* this is worth an RTSP session
    /// (see <see cref="JpegImage.Undersells"/>); this only knows how.
    /// </summary>
    public static Task<(byte[] AnnexB, bool Hevc)?> GrabRecordAsync(
        CameraConfig cam, Action<string>? log, CancellationToken ct) =>
        GrabFromAsync(cam, cam.Record?.Uri, log, ct);

    private static async Task<(byte[] AnnexB, bool Hevc)?> GrabFromAsync(
        CameraConfig cam, string? streamUri, Action<string>? log, CancellationToken ct)
    {
        if (streamUri is not { Length: > 0 } uri) return null;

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
        // Fifteen seconds decodes one frame many times over; past it the process is wedged, and
        // until 2026-08-24 this was one of the three run sites with no timeout and no kill.
        var run = await FfmpegCapture.RunAsync(
            $"-hide_banner -loglevel error -flags low_delay -probesize 32 -analyzeduration 500000 " +
            $"-f {(hevc ? "hevc" : "h264")} -i pipe:0 -frames:v 1 " +
            $"-vf scale={width}:{height} -q:v 4 -f mjpeg pipe:1",
            TimeSpan.FromSeconds(15), ct, stdin: annexB);

        return run is { ProducedOutput: true } ? run.Output : null;
    }

    /// <summary>
    /// Decodes to a JPEG at the stream's own size - no scaling at all, because this render exists
    /// to be zoomed into and every resampling step before the viewer is detail spent for nothing.
    /// The 15-second ceiling covers a 4K HEVC frame several times over (measured at ~300-400 ms
    /// on this host); past it the process is wedged, not slow.
    /// </summary>
    public static async Task<byte[]?> RenderNativeAsync(byte[] annexB, bool hevc, CancellationToken ct)
    {
        var run = await FfmpegCapture.RunAsync(
            $"-hide_banner -loglevel error -flags low_delay -probesize 32 -analyzeduration 500000 " +
            $"-f {(hevc ? "hevc" : "h264")} -i pipe:0 -frames:v 1 -q:v 3 -f mjpeg pipe:1",
            TimeSpan.FromSeconds(15), ct, stdin: annexB);

        return run is { ProducedOutput: true } ? run.Output : null;
    }
}

using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// Renders runs of frames out of recorded footage, as JPEG, for review of the footage this
/// browser cannot decode itself.
///
/// <para><b>Why this exists.</b> Ten of the fourteen cameras record H.265 and browser HEVC
/// playback rides on hardware decode that a leasing-office desktop generally does not have -
/// proven on this very host, where Chromium refuses a file FFmpeg decodes without a single error.
/// Without this, review works on the four Reolinks and nothing else, which is not a reviewable
/// archive. With it, every camera can be scrubbed frame by frame on any machine, because the
/// decoding happens here and the browser only ever receives JPEG.</para>
///
/// <para><b>Why this does not break the no-transcode rule.</b> That rule is about the recording
/// path, and this is not on it: nothing rendered here is ever written to the archive, and the
/// clip itself is served untouched to anything that can play it. It is the same bargain the live
/// wall already makes with snapshots - decode where it is unavoidable, never on the way to disk.
/// Review is also not real time, which is exactly why this is affordable here and a transcoding
/// relay for the live wall still is not.</para>
///
/// <para><b>A run, not a frame.</b> The expensive part is the seek and the process launch, not the
/// decoding: measured on this fleet, one frame out of a 352x240 HEVC substream segment costs
/// ~70 ms, of which the decode is a few milliseconds. Asking for eight consecutive frames in one
/// pass therefore costs barely more than asking for one, and it is what makes slow playback
/// possible at all - the client buffers a run ahead of the playhead and shows the frames on its
/// own clock. A 4K main-stream clip costs ~377 ms a frame at 960 px wide, which is fine for
/// stepping and honest slow motion and would be hopeless one request at a time.</para>
/// </summary>
public sealed class FrameServer(ILogger<FrameServer> log)
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(25);

    /// <summary>
    /// How many renders may run at once. Review happens while the recorder is running, and the
    /// recorder is the reason any of this footage exists - so this is deliberately a fraction of
    /// the machine rather than all of it.
    /// </summary>
    private readonly SemaphoreSlim _slots = new(Math.Max(2, Environment.ProcessorCount / 4));

    /// <summary>
    /// JPEG start-of-image. The client splits the returned run on these, which is safe because
    /// inside entropy-coded data every 0xFF byte is followed by 0x00 - a bare FF D8 is always a
    /// real marker and never picture data.
    /// </summary>
    public const string ContentType = "application/octet-stream";

    public async Task<byte[]?> RunAsync(
        string path, double at, int count, double fps, int width, CancellationToken ct)
    {
        var inv = System.Globalization.CultureInfo.InvariantCulture;

        // How this host decodes, from what was measured on it - and software until something has
        // been. Never a guess: `machine --decode --measure` found that on the host this was
        // written on every working hardware path is slower than software at this run length, and
        // that hardware acceleration on the substream tier is five times slower. An unmeasured
        // host gets the method that cannot be several times worse. See DecodeBench.
        var method = DecodeBench.Chosen();

        var psi = new System.Diagnostics.ProcessStartInfo("ffmpeg",
            // -ss ahead of -i seeks by keyframe without decoding everything before it, which on a
            // 4K HEVC clip is the difference between a moment and several seconds. Modern FFmpeg
            // still lands accurately on the requested time, decoding forward from the keyframe.
            $"-hide_banner -loglevel error {method.Input} -ss {at.ToString("0.###", inv)} -i \"{path}\" " +
            $"-vf \"{method.ChainFor(fps, width)}\" -frames:v {count} " +
            "-q:v 6 -f mjpeg pipe:1")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        await _slots.WaitAsync(ct);

        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return null;

            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(Timeout);

            var output = new MemoryStream();
            var copy = p.StandardOutput.BaseStream.CopyToAsync(output, window.Token);
            var errors = p.StandardError.ReadToEndAsync(window.Token);

            try
            {
                await copy;
                await p.WaitForExitAsync(window.Token);
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                log.LogWarning("frames: rendering {Path} at {At}s took too long and was abandoned", path, at);
                return null;
            }

            if (output.Length > 0) return output.ToArray();

            // An empty run is the normal answer for a time past the end of a file, so this is a
            // note rather than a failure - the client asks for one run beyond the playhead by
            // design and the end of a segment is where it finds out there is nothing there.
            log.LogDebug("frames: nothing at {At}s in {Path} - {Error}", at, path, (await errors).Trim());
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning("frames: could not render {Path} - {Message}", path, ex.Message);
            return null;
        }
        finally
        {
            _slots.Release();
        }
    }

    /// <summary>
    /// Resolves a clip id or a continuous segment id to a file on disk. Both id shapes travel on
    /// the same endpoint because a reviewer moves between the two tiers constantly, and both are
    /// resolved by the index that owns them so the traversal guard is never written twice.
    /// </summary>
    public static string? Resolve(OpenTrueViewConfig config, string id) =>
        ClipIndex.Find(config, id)?.Path ?? ContinuousIndex.Find(config, id)?.Path;
}

using System.Globalization;

namespace OpenTrueView.Probe;

/// <summary>
/// The one picture that stands for a clip, and the one implementation of how it is made.
///
/// <para><b>It lives here rather than in the web app because there are now two callers.</b> The
/// archive renders one on demand when a card first scrolls into view; the recorder renders one
/// when a clip closes. Two copies of "which frame, at what width, with which ffmpeg arguments"
/// is the drift this project has paid for repeatedly - the same reason CameraHealth, CameraTuner
/// and CameraProvision are each one implementation with two front ends.</para>
///
/// <para><b>Why the recorder renders one at all, when the archive already can.</b> Measured on
/// this site on 2026-08-27: of the 200 newest clips - which is exactly what the archive shows on
/// opening - <b>none</b> had a thumbnail, and each costs about 250 ms of ffmpeg seeking into a 4K
/// file. The cache only ever helps somebody who comes back, and the clips anybody opens the
/// archive to look at are the ones that have just been recorded. So the busiest site gets the
/// slowest page, permanently.</para>
///
/// <para><b>This reverses a decision, and the premise it rested on is what changed.</b> The
/// archive's own note says rendering at record time "would put an FFmpeg launch on the recording
/// path for every clip, and most clips are never looked at". That was true when the only place to
/// do it was the frame loop. <see cref="ClipRemux"/> now exists: a single background worker that
/// already runs one ffmpeg per closed clip, off the loop, precisely so post-close work cannot
/// stall the camera it just recorded. A thumbnail is one more short run on a worker that is
/// already doing a longer one, and the "most clips are never looked at" objection is answered by
/// what it costs - about 250 ms per clip, against a recorder that writes a clip every few
/// seconds and uses a fifth of one core doing it.</para>
/// </summary>
public static class ClipThumbnail
{
    /// <summary>Wide enough to read a card, small enough that a page of them is a few hundred KB.</summary>
    public const int Width = 320;

    /// <summary>
    /// Long enough for a 4K HEVC seek on a loaded machine, short enough that a broken file cannot
    /// hold the worker - or a page request - open indefinitely.
    /// </summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public const string Extension = ".jpg";

    /// <summary>Where a clip's thumbnail lives: beside it, so retention deletes both together.</summary>
    public static string PathFor(string clipPath) => clipPath + Extension;

    /// <summary>
    /// Which moment of the clip to show.
    ///
    /// <para><b>The trigger, not the start.</b> Frame zero of every clip is reliably a picture of
    /// a scene where nothing has happened yet - that is what pre-roll is - so thumbnailing it
    /// would make every card in the archive look identical.</para>
    ///
    /// <para><b>Clamped inside the clip</b>, because a sidecar from a clip cut short at shutdown
    /// can name a moment the file never reaches, and asking ffmpeg to seek past the end returns
    /// nothing at all rather than the last frame.</para>
    /// </summary>
    public static double MomentFor(double triggerAtSeconds, double clipSeconds) =>
        triggerAtSeconds > 0 && (clipSeconds <= 0 || triggerAtSeconds < clipSeconds - 0.5)
            ? triggerAtSeconds
            : Math.Max(0, clipSeconds > 2 ? 1 : 0);

    /// <summary>
    /// <c>-ss</c> goes <b>before</b> <c>-i</c>, which seeks by keyframe without decoding
    /// everything up to it. On a 4K HEVC clip that is the difference between a moment and several
    /// seconds, and it is the whole reason this is affordable at all.
    /// </summary>
    public static string Arguments(string clipPath, double at) =>
        $"-hide_banner -loglevel error -ss {at.ToString("0.###", CultureInfo.InvariantCulture)} " +
        $"-i \"{clipPath}\" -frames:v 1 -vf scale={Width}:-2 -q:v 5 -f mjpeg pipe:1";

    /// <summary>
    /// Renders one, or null when the file will not give a frame. Never throws: a thumbnail is a
    /// convenience, and nothing that depends on it should fail because a clip is unreadable.
    /// </summary>
    public static async Task<byte[]?> RenderAsync(
        string clipPath, double at, CancellationToken ct = default)
    {
        try
        {
            var run = await FfmpegCapture.RunAsync(Arguments(clipPath, at), Timeout, ct);
            return run is { TimedOut: false, ProducedOutput: true } ? run.Output : null;
        }
        catch (OperationCanceledException) { return null; }
        catch { return null; }
    }

    /// <summary>
    /// Renders and writes one beside the clip, unless it is already there. Answers whether a file
    /// now exists, so a caller can say what it did.
    ///
    /// <para><b>Written through a temp file and moved</b>, the same rule the sidecar and the
    /// config follow: the archive must never read a half-written JPEG and cache the result, and a
    /// crash mid-write must leave no file rather than a broken one.</para>
    /// </summary>
    public static async Task<bool> EnsureAsync(
        string clipPath, double triggerAtSeconds, double clipSeconds, CancellationToken ct = default)
    {
        var path = PathFor(clipPath);
        if (File.Exists(path)) return true;

        var jpeg = await RenderAsync(clipPath, MomentFor(triggerAtSeconds, clipSeconds), ct);
        if (jpeg is null || jpeg.Length == 0) return false;

        var temp = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temp, jpeg, ct);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch
        {
            try { if (File.Exists(temp)) File.Delete(temp); } catch { /* nothing left to do */ }
            return false;
        }
    }
}

using System.Collections.Concurrent;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// Serves the clip archive: the listing, a thumbnail per clip, and the clip itself.
///
/// <para><b>Thumbnails are made on demand and kept.</b> Making one at record time would put an
/// FFmpeg launch on the recording path for every clip, and most clips are never looked at - on a
/// quiet week that is thousands of processes spawned to render pictures nobody opens. Making one
/// per request instead would cost ~200 ms on every scroll of the archive. So the first request
/// for a clip renders it and writes it next to the clip, and every later request is a file read.
/// It lands inside the day folder, so retention deletes it with the footage it belongs to and
/// nothing has to know it exists.</para>
///
/// <para><b>The frame is taken at the trigger, not at the start.</b> A clip opens a full pre-roll
/// before anything happened, so frame zero is reliably a picture of an empty scene - which would
/// make every thumbnail in the archive look identical. The sidecar records where the trigger
/// actually landed, and that is the one moment in the clip known to be worth seeing.</para>
/// </summary>
public sealed class ClipArchive(ILogger<ClipArchive> log)
{
    /// <summary>Wide enough for a card in the archive grid, small enough to send a page of them.</summary>
    private const int ThumbWidth = 320;

    private static readonly TimeSpan RenderTimeout = TimeSpan.FromSeconds(20);

    /// <summary>
    /// One render at a time per clip. Without it, a browser laying out a grid asks for forty
    /// thumbnails at once, and forty FFmpeg processes seeking into 4K HEVC files is a good way
    /// to take CPU away from the recorder for a page of pictures.
    /// </summary>
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _renders = new();

    public static string ThumbPathFor(ClipEntry clip) => clip.Path + ".jpg";

    public async Task<byte[]?> ThumbnailAsync(ClipEntry clip, CancellationToken ct)
    {
        var path = ThumbPathFor(clip);

        if (!clip.Recording && File.Exists(path))
        {
            try { return await File.ReadAllBytesAsync(path, ct); }
            catch (IOException) { /* being written right now; fall through and render */ }
        }

        var gate = _renders.GetOrAdd(clip.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);

        var onDisk = false;
        try
        {
            // A clip still being recorded is rendered every time and never cached, and that is a
            // direct consequence of clips becoming readable while open. Before that they simply
            // failed here; now they succeed, and caching one would freeze the archive's picture of
            // the incident at whatever was on screen a second in - the trigger position is not
            // known until the recorder closes the clip and writes its sidecar. A permanent
            // thumbnail of the wrong moment is worse than no thumbnail.
            //
            // Rendered INSIDE the per-clip gate, though: this used to sit above it, so the archive
            // open on N screens - each re-fetching on the ten-second cache header - spawned N
            // concurrent ffmpegs seeking into the one file the recorder holds open.
            if (clip.Recording) return await RenderAsync(clip, ct);

            if (File.Exists(path))
            {
                onDisk = true;
                return await File.ReadAllBytesAsync(path, ct);
            }

            var jpeg = await RenderAsync(clip, ct);
            if (jpeg is null) return null;

            // Temp then move, so a reader never sees a half-written JPEG.
            try
            {
                var temp = path + ".tmp";
                await File.WriteAllBytesAsync(temp, jpeg, ct);
                File.Move(temp, path, overwrite: true);
                onDisk = true;
            }
            catch (IOException ex)
            {
                // A thumbnail that cannot be cached is still a thumbnail. The disk being full is
                // the retention sweep's problem, not a reason to show a broken image.
                log.LogWarning("archive: could not cache the thumbnail for {Clip} - {Message}", clip.Id, ex.Message);
            }

            return jpeg;
        }
        finally
        {
            gate.Release();

            // Once the thumbnail is on disk every later request takes the file-read path above
            // and never needs the gate again - so the entry goes, or the dictionary grows by one
            // semaphore for every clip ever thumbnailed, for the life of the process. The narrow
            // race this admits (a waiter on the removed gate beside a fresh one) costs at most a
            // duplicate render, and the re-check of the file inside the gate absorbs it.
            if (onDisk) _renders.TryRemove(clip.Id, out _);
        }
    }

    private async Task<byte[]?> RenderAsync(ClipEntry clip, CancellationToken ct)
    {
        // Where the trigger landed, when that is known. Clamped inside the clip: a sidecar from a
        // clip that was cut short at shutdown can name a moment the file does not reach.
        var at = clip.TriggerAt > 0 && (clip.Seconds <= 0 || clip.TriggerAt < clip.Seconds - 0.5)
            ? clip.TriggerAt
            : Math.Max(0, clip.Seconds > 2 ? 1 : 0);

        // -ss before -i seeks by keyframe without decoding everything up to it, which on a
        // 4K HEVC clip is the difference between a moment and several seconds.
        var args =
            $"-hide_banner -loglevel error -ss {at.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} " +
            $"-i \"{clip.Path}\" -frames:v 1 -vf scale={ThumbWidth}:-2 -q:v 5 -f mjpeg pipe:1";

        try
        {
            var run = await FfmpegCapture.RunAsync(args, RenderTimeout, ct);
            if (run is null) return null;

            if (run.TimedOut)
            {
                log.LogWarning("archive: rendering {Clip} took too long and was abandoned", clip.Id);
                return null;
            }

            if (run.ProducedOutput) return run.Output;

            log.LogWarning("archive: no frame from {Clip} - {Error}", clip.Id, run.Errors);
            return null;
        }
        catch (OperationCanceledException)
        {
            return null;   // the page moved on; the run was killed on the way out
        }
        catch (Exception ex)
        {
            log.LogWarning("archive: could not render {Clip} - {Message}", clip.Id, ex.Message);
            return null;
        }
    }
}

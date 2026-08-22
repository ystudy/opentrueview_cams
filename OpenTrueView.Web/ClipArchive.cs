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

        // A clip still being recorded is rendered every time and never cached, and that is a
        // direct consequence of clips becoming readable while open. Before that they simply
        // failed here; now they succeed, and caching one would freeze the archive's picture of
        // the incident at whatever was on screen a second in - the trigger position is not known
        // until the recorder closes the clip and writes its sidecar. A permanent thumbnail of the
        // wrong moment is worse than no thumbnail, because nothing ever re-renders it.
        if (clip.Recording) return await RenderAsync(clip, ct);

        if (File.Exists(path))
        {
            try { return await File.ReadAllBytesAsync(path, ct); }
            catch (IOException) { /* being written right now; fall through and render */ }
        }

        var gate = _renders.GetOrAdd(clip.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);

        try
        {
            if (File.Exists(path)) return await File.ReadAllBytesAsync(path, ct);

            var jpeg = await RenderAsync(clip, ct);
            if (jpeg is null) return null;

            // Temp then move, so a reader never sees a half-written JPEG.
            try
            {
                var temp = path + ".tmp";
                await File.WriteAllBytesAsync(temp, jpeg, ct);
                File.Move(temp, path, overwrite: true);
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
        }
    }

    private async Task<byte[]?> RenderAsync(ClipEntry clip, CancellationToken ct)
    {
        // Where the trigger landed, when that is known. Clamped inside the clip: a sidecar from a
        // clip that was cut short at shutdown can name a moment the file does not reach.
        var at = clip.TriggerAt > 0 && (clip.Seconds <= 0 || clip.TriggerAt < clip.Seconds - 0.5)
            ? clip.TriggerAt
            : Math.Max(0, clip.Seconds > 2 ? 1 : 0);

        var psi = new System.Diagnostics.ProcessStartInfo("ffmpeg",
            // -ss before -i seeks by keyframe without decoding everything up to it, which on a
            // 4K HEVC clip is the difference between a moment and several seconds.
            $"-hide_banner -loglevel error -ss {at.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture)} " +
            $"-i \"{clip.Path}\" -frames:v 1 -vf scale={ThumbWidth}:-2 -q:v 5 -f mjpeg pipe:1")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return null;

            using var window = CancellationTokenSource.CreateLinkedTokenSource(ct);
            window.CancelAfter(RenderTimeout);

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
                log.LogWarning("archive: rendering {Clip} took too long and was abandoned", clip.Id);
                return null;
            }

            if (output.Length > 0) return output.ToArray();

            log.LogWarning("archive: no frame from {Clip} - {Error}", clip.Id, (await errors).Trim());
            return null;
        }
        catch (Exception ex)
        {
            log.LogWarning("archive: could not render {Clip} - {Message}", clip.Id, ex.Message);
            return null;
        }
    }
}

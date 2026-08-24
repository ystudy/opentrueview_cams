namespace OpenTrueView.Probe;

/// <summary>
/// <c>reindex [camera] [--days n] [--apply]</c> - finds every clip still in the recorder's
/// fragmented form and rewrites it with its index, which is what makes it open in milliseconds
/// instead of a half-minute walk. See <see cref="ClipRemux"/> for the measurements.
///
/// <para><b>The tool exists for the clips no close will ever announce.</b> The recorder indexes
/// each clip as it closes, and a starting run catches up on yesterday's and today's orphans by
/// itself - so what is left for a command is the deeper archive: everything recorded before the
/// indexing existed, and anything a power cut stranded further back than the catch-up looks.
/// Rewriting an archive of evidence is done at somebody's instruction, not as a side effect, so
/// this is a dry run until <c>--apply</c> - the same shape as retention and config tune.</para>
///
/// <para>Every rule the ordinary path follows applies unchanged, because it is the same code:
/// a stream copy of the camera's own bytes, a read-back against the original's own duration, a
/// held clip left byte-for-byte as recorded, an open clip left to its close, and every failure
/// leaving the fragmented original exactly as it was.</para>
/// </summary>
public static class ReindexCommand
{
    public static int Run(string[] args, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        if (config.Cameras.Count == 0)
        {
            Console.Error.WriteLine("No cameras configured, so there is no archive to look at.");
            return 1;
        }

        var apply = args.Contains("--apply");
        var days = IntAfter(args, "--days");
        var camera = args.Skip(1).FirstOrDefault(a => !a.StartsWith('-') && !int.TryParse(a, out _));

        if (camera is not null && config.Find(camera) is null)
        {
            Console.Error.WriteLine($"No camera called '{camera}'. Try 'config list'.");
            return 1;
        }

        var firstDay = days is { } d ? DateTime.Today.AddDays(-(d - 1)) : (DateTime?)null;

        var survey = ClipRemux.Survey(config, firstDay, camera, DateTimeOffset.UtcNow);
        var wanted = survey.Where(e => e.Wants).OrderBy(e => e.Path, StringComparer.Ordinal).ToList();
        var heldBack = survey.Count(e => e.Fragmented && e.Held);
        var open = survey.Count(e => e.Open);

        Console.WriteLine("\n== Clips without an index ==\n");

        if (wanted.Count == 0)
        {
            Console.WriteLine(survey.Count == 0
                ? "  No clips found at all in that window."
                : $"  Every one of the {survey.Count} clip(s) looked at already has its index" +
                  (heldBack > 0 ? $", except {heldBack} on legal hold, which stay as recorded." : "."));
            return 0;
        }

        foreach (var group in wanted.GroupBy(e => (e.Camera, e.Day)).OrderBy(g => (g.Key.Camera, g.Key.Day)))
            Console.WriteLine($"  {group.Key.Camera,-10} {group.Key.Day}  {group.Count(),4} clip(s)  {Gb(group.Sum(e => e.Bytes))}");

        Console.WriteLine();
        Console.WriteLine($"  {wanted.Count} of {survey.Count} clip(s) are still in the recorder's fragmented " +
                          "form - playable, and slow to open.");
        Console.WriteLine($"  Rewriting them streams {Gb(wanted.Sum(e => e.Bytes))} through ffmpeg; " +
                          "the encoded frames are untouched.");
        if (heldBack > 0)
            Console.WriteLine($"  {heldBack} held clip(s) are left byte-for-byte as recorded, and are not in the count.");
        if (open > 0)
            Console.WriteLine($"  {open} clip(s) written to in the last minute are left to their own close.");

        if (!apply)
        {
            Console.WriteLine("\nThis is a dry run. Nothing has been rewritten. Add --apply to rewrite them.");
            return 0;
        }

        // The one check worth making before a long loop rather than discovering on its first
        // file: whether this account can start ffmpeg at all.
        var probe = Ffmpeg.Probe();
        if (!probe.Resolvable)
        {
            Console.Error.WriteLine($"\nffmpeg is not startable from here - {probe.Failure} " +
                                    "Nothing has been rewritten.");
            return 1;
        }

        Console.WriteLine();
        var done = 0;
        var failed = 0;

        foreach (var entry in wanted)
        {
            if (ct.IsCancellationRequested) break;

            if (ClipRemux.RemuxNow(entry.Path, recordedSeconds: null,
                    m => Console.WriteLine($"  {m}")))
                done++;
            else failed++;
        }

        Console.WriteLine();
        Console.WriteLine(ct.IsCancellationRequested
            ? $"Stopped early: {done} rewritten, {failed} refused, " +
              $"{wanted.Count - done - failed} not reached. Run it again to continue."
            : failed == 0
                ? $"{done} clip(s) rewritten with their index. Every failure mode leaves the " +
                  "original, and there were none."
                : $"{done} clip(s) rewritten, {failed} refused - each refusal says why above, " +
                  "and each of those clips is exactly as it was.");

        return failed == 0 ? 0 : 1;
    }

    private static string Gb(long bytes) =>
        bytes >= 1_000_000_000 ? $"{bytes / 1e9:0.00} GB" : $"{bytes / 1e6:0.0} MB";

    private static int? IntAfter(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && i + 1 < args.Length && int.TryParse(args[i + 1], out var n) && n > 0 ? n : null;
    }
}

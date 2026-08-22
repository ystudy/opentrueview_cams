namespace OpenTrueView.Probe;

/// <summary>One day of one camera's footage, as the day picker needs to know about it.</summary>
public sealed record FootageDay(DateOnly Day, int Clips, int Segments, long Bytes)
{
    /// <summary>Whether there is anything at all. A day folder can exist and be empty.</summary>
    public bool Any => Clips > 0 || Segments > 0;

    /// <summary>
    /// A day with clips and no continuous segments, which is a real and slightly alarming state:
    /// the safety net was not running while something was triggering. Worth marking, because the
    /// reviewer will otherwise assume the substream is there and find only the clips.
    /// </summary>
    public bool ClipsOnly => Clips > 0 && Segments == 0;

    /// <summary>
    /// The opposite, and the ordinary state of a quiet day: the safety net ran and nothing
    /// triggered. Not a fault, and the whole reason the continuous tier exists.
    /// </summary>
    public bool ContinuousOnly => Segments > 0 && Clips == 0;
}

/// <summary>
/// Which days a camera has footage for, and what kind.
///
/// <para><b>Why this replaced the continuous-only day list.</b> The review page's day picker used
/// to ask a day list that knew only about the substream tier. A day with motion clips and no
/// continuous segments - which is exactly what a day looks like when the safety net was off for
/// that camera - was <b>invisible in the picker</b>, and the clips on it were unreachable from the
/// review page even though the archive listed them. That is the sharpest possible version of the
/// failure this page exists to prevent: footage that exists and cannot be found. The old method is
/// gone rather than left beside this one, because a narrower answer under a name that reads like
/// the right one is a trap for whoever reaches for it next.</para>
///
/// <para>So the walk covers both tiers, and reports which of them a day actually has. It is a
/// directory listing with no file opened, the same walk <see cref="StorageUsage"/> does, which is
/// what keeps it cheap enough to run every time a camera is picked.</para>
/// </summary>
public static class FootageCalendar
{
    /// <summary>Every day this camera has anything for, newest first.</summary>
    public static List<FootageDay> For(OpenTrueViewConfig config, string cameraId)
    {
        var days = new List<FootageDay>();

        if (config.Find(cameraId) is not { } cam) return days;

        var cameraDir = Path.Combine(config.Storage.Root, cam.Id);
        if (!Directory.Exists(cameraDir)) return days;

        foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
        {
            if (!DateOnly.TryParseExact(Path.GetFileName(dayDir), "yyyy-MM-dd", out var day)) continue;

            long bytes = 0;
            var clips = 0;
            var segments = 0;

            try
            {
                // Non-recursive, so the continuous subfolder is not counted twice - the same trap
                // Retention and StorageUsage each had to avoid.
                foreach (var file in Directory.EnumerateFiles(dayDir, "*.mp4"))
                {
                    clips++;
                    bytes += Length(file);
                }

                var contDir = Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder);

                if (Directory.Exists(contDir))
                    foreach (var file in Directory.EnumerateFiles(contDir, "*.mp4"))
                    {
                        segments++;
                        bytes += Length(file);
                    }
            }
            catch (IOException)
            {
                // A folder retention is deleting while this walks. Skipped rather than fatal.
                continue;
            }

            var found = new FootageDay(day, clips, segments, bytes);

            // An empty day folder is not a day with footage. They exist: the recorder creates the
            // directory when it opens a file, and a run that is stopped in its first second leaves
            // one behind. Offering it in a picker is offering an empty page.
            if (found.Any) days.Add(found);
        }

        days.Sort((a, b) => b.Day.CompareTo(a.Day));
        return days;
    }

    private static long Length(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }
}

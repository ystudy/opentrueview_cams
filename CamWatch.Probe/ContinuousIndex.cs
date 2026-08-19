namespace CamWatch.Probe;

/// <summary>One continuous substream segment, as a timeline sees it.</summary>
public sealed record TimelineSegment
{
    /// <summary>Handle safe to put in a URL: <c>{camera}/{yyyy-MM-dd}/continuous/{file}</c>.</summary>
    public string Id { get; init; } = "";

    public string Camera { get; init; } = "";

    public string Path { get; init; } = "";

    public DateTimeOffset Started { get; init; }

    /// <summary>How long the segment runs, in seconds. See <see cref="ContinuousIndex"/> for how this is arrived at.</summary>
    public double Seconds { get; init; }

    public long Bytes { get; init; }

    public DateTimeOffset Ended => Started + TimeSpan.FromSeconds(Seconds);
}

/// <summary>
/// The continuous tier, read from the footage tree the same way <see cref="ClipIndex"/> reads the
/// clip tier - and for the same reasons. This is what makes the safety net reviewable: a clip
/// archive only ever shows what something decided was worth recording, and the whole point of
/// recording the substream continuously is the incident nothing decided anything about.
///
/// <para><b>Durations are derived, not read.</b> A segment carries no sidecar - it is written by
/// the second, forever, and a sidecar per segment would be tens of thousands of tiny files for a
/// tier whose entire value is that it is cheap. Opening each file with ffprobe to learn its length
/// is worse: a day of five-minute segments is 288 process launches for one page of timeline.
///
/// So a segment ends when it was <b>last written to</b>, which is when its final fragment was
/// flushed. The nominal segment length is the wrong answer and so is the next segment start: a
/// recorder that was stopped and started again leaves segments minutes or hours apart, and both
/// of those measures would silently stretch a 90-second segment across the gap. Measured on the
/// fleet: six of <c>cam-32</c> segments name starts up to 3.8 hours apart and none of them runs
/// longer than 99 seconds. The next start is still used as a ceiling, because two segments cannot
/// overlap.</para>
///
/// <para><b>A gap is information, not a defect.</b> Segments are deliberately <em>not</em> smoothed
/// into one continuous span: the space between two of them is a period where this camera recorded
/// nothing, and someone scrubbing for an incident needs to see that rather than scrub past it
/// believing they have looked.</para>
/// </summary>
public static class ContinuousIndex
{
    /// <summary>The recorder naming: <c>cont-yyyyMMdd-HHmmss.mp4</c>, stamped local.</summary>
    private const string Prefix = "cont-";

    /// <summary>
    /// A cap on a derived duration. A gap of days between two segments is a camera that was down,
    /// not a segment that ran for days, and without this one outage would draw a bar across the
    /// whole timeline and hide everything else on it.
    /// </summary>
    private static readonly TimeSpan MaxDerived = TimeSpan.FromHours(1);

    /// <summary>Segments for one camera on one local day, oldest first.</summary>
    public static List<TimelineSegment> Query(CamWatchConfig config, string cameraId, DateOnly day)
    {
        var results = new List<TimelineSegment>();

        if (config.Find(cameraId) is not { } cam) return results;

        var dayText = day.ToString("yyyy-MM-dd");
        var dir = Path.Combine(config.Storage.Root, cam.Id, dayText, CamWatchConfig.ContinuousFolder);
        if (!Directory.Exists(dir)) return results;

        var files = new List<FileInfo>();
        foreach (var file in Directory.EnumerateFiles(dir, Prefix + "*.mp4"))
        {
            var info = new FileInfo(file);
            if (info.Length > 0 && ParseStamp(info.Name) is not null) files.Add(info);
        }

        // The name is yyyyMMdd-HHmmss, so ordinal order is chronological order.
        files.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));

        var nominal = TimeSpan.FromMinutes(
            cam.Tuning?.SegmentMinutes ?? config.Defaults.SegmentMinutes ?? 5);

        for (var i = 0; i < files.Count; i++)
        {
            var info = files[i];
            var started = ParseStamp(info.Name)!.Value;

            // When the last fragment was flushed, capped so a segment can never run into the one
            // after it. A file copied between disks keeps its write time, so this survives the
            // move that a creation time would not.
            var end = new DateTimeOffset(info.LastWriteTime);

            if (i + 1 < files.Count && ParseStamp(files[i + 1].Name) is { } nextStart && nextStart < end)
                end = nextStart;

            // A write time older than the name means the clock moved or the file was touched by
            // something else; fall back to the nominal length rather than drawing a zero-width bar
            // that says the camera recorded nothing when it plainly did.
            var length = end - started;
            if (length <= TimeSpan.Zero) length = nominal;
            if (length > MaxDerived) length = MaxDerived;

            results.Add(new TimelineSegment
            {
                Id = $"{cam.Id}/{dayText}/{CamWatchConfig.ContinuousFolder}/{info.Name}",
                Camera = cam.Id,
                Path = info.FullName,
                Started = started,
                Seconds = Math.Round(length.TotalSeconds, 3),
                Bytes = info.Length
            });
        }

        return results;
    }

    /// <summary>Which local days this camera has continuous footage for, newest first.</summary>
    public static List<DateOnly> DaysWithFootage(CamWatchConfig config, string cameraId)
    {
        var days = new List<DateOnly>();

        if (config.Find(cameraId) is not { } cam) return days;

        var cameraDir = Path.Combine(config.Storage.Root, cam.Id);
        if (!Directory.Exists(cameraDir)) return days;

        foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
        {
            if (!DateOnly.TryParseExact(Path.GetFileName(dayDir), "yyyy-MM-dd", out var day)) continue;

            var dir = Path.Combine(dayDir, CamWatchConfig.ContinuousFolder);
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, Prefix + "*.mp4").Any())
                days.Add(day);
        }

        days.Sort((a, b) => b.CompareTo(a));
        return days;
    }

    /// <summary>
    /// Turns an id from a URL into a segment. The only place that conversion happens, exactly as
    /// <see cref="ClipIndex.Find"/> is for clips: the id arrives from a request and is therefore
    /// hostile, so the path is rebuilt from validated components and nothing from the caller
    /// string ever reaches <see cref="Path.Combine"/> unexamined.
    /// </summary>
    public static TimelineSegment? Find(CamWatchConfig config, string id)
    {
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4) return null;

        var (camera, day, folder, file) = (parts[0], parts[1], parts[2], parts[3]);

        if (!string.Equals(folder, CamWatchConfig.ContinuousFolder, StringComparison.Ordinal)) return null;
        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", out var date)) return null;
        if (!file.StartsWith(Prefix, StringComparison.Ordinal)) return null;
        if (!file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return null;
        if (ParseStamp(file) is null) return null;
        if (config.Find(camera) is not { } cam || !cam.Id.Equals(camera, StringComparison.Ordinal)) return null;

        // Answered from the day listing rather than from the file alone, so the segment carries
        // the same derived duration the timeline drew - a player that disagreed with the timeline
        // it was clicked on would be worse than one that reported nothing.
        return Query(config, cam.Id, date).FirstOrDefault(s => s.Id == id);
    }

    /// <summary>
    /// The recorder stamps the name in <em>local</em> time, which is also how the day folder is
    /// named, so the name is read back as local. It is the better source than the file timestamp:
    /// a copy to another disk keeps its name and loses its creation time.
    /// </summary>
    private static DateTimeOffset? ParseStamp(string fileName)
    {
        var stem = Path.GetFileNameWithoutExtension(fileName);
        if (!stem.StartsWith(Prefix, StringComparison.Ordinal)) return null;

        var text = stem[Prefix.Length..];   // yyyyMMdd-HHmmss

        return DateTime.TryParseExact(text, "yyyyMMdd-HHmmss", null,
            System.Globalization.DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local))
            : null;
    }
}

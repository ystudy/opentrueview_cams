namespace OpenTrueView.Probe;

/// <summary>Which clock a day's recording time was measured with. They are not equally good.</summary>
public enum RecordedFrom
{
    /// <summary>Nothing was written that day, so there is nothing to divide by.</summary>
    Nothing,

    /// <summary>
    /// The continuous tier, which is exact: it writes fixed-length segments whenever the recorder
    /// is up and stops when it is not, so it measures uptime and not activity.
    /// </summary>
    Segments,

    /// <summary>
    /// The span the clips themselves cover, used when the substream is not kept - see
    /// <see cref="StorageDay.RecordedHours"/>. It measures the window clips were being cut in
    /// rather than how long the recorder was up, and reads high on a fleet that is quiet at night.
    /// </summary>
    ClipSpan
}

/// <summary>One day of footage as it sits on disk, per tier.</summary>
/// <param name="FirstWrite">
/// Earliest and latest write across both tiers that day, or null if nothing was written. They are
/// the fallback clock, and they are collected during the walk because it is already stat-ing every
/// file for its length.
/// </param>
public sealed record StorageDay(
    DateOnly Day, long ClipBytes, long ContinuousBytes, int Clips, int Segments,
    DateTime? FirstWrite = null, DateTime? LastWrite = null)
{
    public long Bytes => ClipBytes + ContinuousBytes;

    /// <summary>
    /// How long the recorder was actually running that day.
    ///
    /// <para>This is the part that makes a rate honest, and it is the part that quietly stopped
    /// being honest when the recording model changed. Dividing a day's bytes by 24 hours assumes
    /// the recorder ran all day, and dividing today's bytes by the hours since midnight assumes it
    /// started at midnight - the first soak started at 16:11, so that assumption reported
    /// <b>66 GB/day</b> for a fleet writing 194.</para>
    ///
    /// <para><b>The continuous tier was the answer, and it is still the best one where it
    /// exists</b>: it writes fixed-length segments whenever the recorder is up and stops when it
    /// is not, so segments divided by the cameras writing them is recording time, in units of one
    /// segment. It measures <i>uptime</i>, which is the thing actually wanted, rather than
    /// activity.</para>
    ///
    /// <para><b>But on 2026-08-21 the substream stopped being kept</b>, and this site has written
    /// no segments since. A day with clips and no segments answered <b>zero hours</b> while its
    /// bytes stayed in the numerator, so the fleet-wide rate became "every day's clips divided by
    /// the twelve hours of the soak" - and it grew every day, because the numerator grew and the
    /// denominator was frozen in August. It read 469 GB/day for a site writing about 80. See the
    /// storage section in CLAUDE.md.</para>
    ///
    /// <para>So where there are no segments the clips are the clock: first write to last write,
    /// which is exactly the span the old midnight-based version got wrong. It is a weaker
    /// measurement and <see cref="RecordedFrom"/> says so - a camera that sees nothing between
    /// midnight and six has those hours counted as not recording, so a quiet site reads high. It
    /// is bounded and wrong by tens of per cent, where the thing it replaces was wrong by six
    /// times.</para>
    /// </summary>
    /// <param name="now">
    /// Used only to extend today's span to the present: the last clip may have closed an hour ago
    /// on a quiet afternoon, and that hour was still recorded. Injected rather than read here so
    /// the self-test can drive a day that is not today.
    /// </param>
    public double RecordedHours(int cameras, double segmentMinutes, DateTime now)
    {
        if (cameras > 0 && Segments > 0)
            return Math.Min(24, (double)Segments / cameras * segmentMinutes / 60);

        if (FirstWrite is not { } first || LastWrite is not { } last) return 0;

        // Today is still running, so the span reaches now rather than the last thing written.
        var end = Day == DateOnly.FromDateTime(now) && now > last ? now : last;

        return Math.Clamp((end - first).TotalHours, 0, 24);
    }

    /// <summary>Which clock <see cref="RecordedHours"/> would use for this day.</summary>
    public RecordedFrom MeasuredFrom(int cameras) =>
        cameras > 0 && Segments > 0 ? RecordedFrom.Segments
        : FirstWrite is not null ? RecordedFrom.ClipSpan
        : RecordedFrom.Nothing;
}

/// <summary>
/// What one camera has cost, over the whole measured window.
///
/// <para>The walk already visits every camera's day folders, so this is free - and it is the
/// breakdown the storage decision actually turns on. The night after the first soak, working out
/// where 189 GB/day was going took an hour by hand and found that it was not one problem: one
/// camera watching a light switch on a timer, one camera whose own detector fires 35 times an hour
/// at nothing, three that want a threshold nudge, and the rest recording things that are really
/// there. None of that is visible in a fleet total, and lowering retention fixes none of it.</para>
/// </summary>
public sealed record StorageCamera(string Camera, long ClipBytes, long ContinuousBytes, int Clips, int Segments)
{
    public long Bytes => ClipBytes + ContinuousBytes;

    /// <summary>Mean clip size, which is the number that says whether the post-roll is the problem.</summary>
    public double MeanClipMb => Clips == 0 ? 0 : ClipBytes / 1024.0 / 1024 / Clips;
}

/// <summary>What the fleet has actually written, and what that implies for the policy.</summary>
public sealed record StorageUse
{
    public List<StorageDay> Days { get; init; } = [];

    /// <summary>Per camera over the same window, heaviest first.</summary>
    public List<StorageCamera> Cameras { get; init; } = [];

    /// <summary>
    /// Recording time all these days add up to, from the footage rather than the calendar. A day
    /// the recorder was down for half of is half a day here, which is what makes the rates below
    /// comparable across a fleet that has been stopped and started.
    /// </summary>
    public double RecordedHours { get; init; }

    /// <summary>
    /// The weakest clock any measured day used - so a caller can say which, and never quote a
    /// span-derived rate as though it were the segment-derived one.
    ///
    /// <para>Weakest rather than commonest, deliberately. A window that is mostly segments and
    /// partly spans is only as good as the spans in it, and this site's window is exactly that
    /// shape: two days of soak footage and three days of motion-only recording.</para>
    /// </summary>
    public RecordedFrom MeasuredFrom { get; init; } = RecordedFrom.Nothing;

    /// <summary>Per 24 hours of <i>recording</i>, not per calendar day.</summary>
    public double ClipGbPerDay { get; init; }
    public double ContinuousGbPerDay { get; init; }

    public long TotalBytes { get; init; }
    public long FreeBytes { get; init; }

    public double GbPerDay => ClipGbPerDay + ContinuousGbPerDay;

    /// <summary>Whether the rate rests on enough recording to be worth quoting.</summary>
    public bool Reliable => RecordedHours >= 1;

    /// <summary>What the configured policy would hold at this rate, in GB.</summary>
    public double HeldAtPolicyGb(int clipDays, int continuousDays) =>
        ClipGbPerDay * clipDays + ContinuousGbPerDay * continuousDays;

    /// <summary>Days until the disk is full at the measured rate, or null when nothing is known.</summary>
    public double? DaysUntilFull =>
        GbPerDay > 0.01 ? (FreeBytes / 1e9) / GbPerDay : null;
}

/// <summary>
/// Measures what is on disk rather than predicting what should be.
///
/// <para><b>Why this exists.</b> Both <c>config check</c> and the settings page already show a
/// storage figure, and until the first soak both were computed from bitrates: the continuous floor
/// (right) and a clip ceiling assuming every camera triggers constantly (a number no site reaches).
/// The first overnight run measured <b>194 GB/day</b> on this fleet against a predicted ceiling of
/// 23.8 TB over 30 days, and the useful fact - that the configured retention wants 5.3 TB against
/// 1.7 TB free - was in neither figure. A ceiling nobody reaches and a floor everybody exceeds do
/// not bracket anything.</para>
///
/// <para>So this walks the tree, which is the same authority the archive and retention already
/// use, and reports what each day actually cost. It is a directory walk over day folders with no
/// file opened, which is what keeps it cheap enough to put on a page.</para>
///
/// <para><b>Whole days only, for the average.</b> A site that started recording at six this
/// evening has one partial day, and treating it as a day understates the rate by a factor of four.
/// Where there are no whole days the partial day is extrapolated instead and labelled as such -
/// which is worth doing rather than showing nothing, because "we have been running four hours and
/// this is the rate so far" is exactly the question someone asks on the first night.</para>
/// </summary>
public static class StorageUsage
{
    public static StorageUse Measure(OpenTrueViewConfig config, int days = 30)
    {
        var use = new List<StorageDay>();
        var root = config.Storage.Root;

        if (!Directory.Exists(root))
            return new StorageUse { FreeBytes = Free(root) };

        var today = DateOnly.FromDateTime(DateTime.Today);
        var oldest = today.AddDays(-Math.Max(1, days));

        // Keyed by day, because a day is the unit retention deletes in and therefore the unit an
        // admin reasons about - not by camera, which is a detail underneath it.
        var byDay = new Dictionary<DateOnly, StorageDay>();
        var byCamera = new Dictionary<string, StorageCamera>();

        // Only configured cameras, matching the rule retention and the archive already follow: a
        // directory that is not a camera we know about is somebody else's data.
        foreach (var cam in config.Cameras)
        {
            var cameraDir = Path.Combine(root, cam.Id);
            if (!Directory.Exists(cameraDir)) continue;

            foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
            {
                if (!DateOnly.TryParseExact(Path.GetFileName(dayDir), "yyyy-MM-dd", out var day)) continue;
                if (day < oldest) continue;

                long clipBytes = 0, contBytes = 0;
                var clips = 0;
                var segments = 0;

                // The fallback clock, for the days no segment was ever written. Free here: the
                // walk is already stat-ing every file for its length.
                DateTime? first = null, last = null;

                // Non-recursive, so the continuous subfolder is not counted twice - the same trap
                // Retention had to avoid, where double-counting makes a space pass think it freed
                // twice what it did.
                foreach (var file in Directory.EnumerateFiles(dayDir, "*.mp4"))
                {
                    var (length, written) = Stat(file);
                    clipBytes += length;
                    clips++;
                    Span(written, ref first, ref last);
                }

                var contDir = Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder);
                if (Directory.Exists(contDir))
                    foreach (var file in Directory.EnumerateFiles(contDir, "*.mp4"))
                    {
                        var (length, written) = Stat(file);
                        contBytes += length;
                        segments++;
                        Span(written, ref first, ref last);
                    }

                var current = byDay.TryGetValue(day, out var existing)
                    ? existing
                    : new StorageDay(day, 0, 0, 0, 0);

                byDay[day] = current with
                {
                    ClipBytes = current.ClipBytes + clipBytes,
                    ContinuousBytes = current.ContinuousBytes + contBytes,
                    Clips = current.Clips + clips,
                    Segments = current.Segments + segments,

                    // Across every camera's folder for that day, because the recorder is one
                    // process: the day's recording window is the union, not one camera's slice.
                    FirstWrite = Earlier(current.FirstWrite, first),
                    LastWrite = Later(current.LastWrite, last)
                };

                var mine = byCamera.TryGetValue(cam.Id, out var seen)
                    ? seen
                    : new StorageCamera(cam.Id, 0, 0, 0, 0);

                byCamera[cam.Id] = mine with
                {
                    ClipBytes = mine.ClipBytes + clipBytes,
                    ContinuousBytes = mine.ContinuousBytes + contBytes,
                    Clips = mine.Clips + clips,
                    Segments = mine.Segments + segments
                };
            }
        }

        use.AddRange(byDay.Values.OrderByDescending(d => d.Day));

        // The segment length is per camera in principle; in practice a site runs one value, and
        // the site default is the right thing to measure a fleet-wide rate against.
        var segmentMinutes = config.Defaults.SegmentMinutes ?? 5;

        // Cameras that actually wrote something that day, not cameras configured: a camera added
        // yesterday must not make last week look like it was recorded by fifteen.
        var now = DateTime.Now;

        var hours = use.Sum(d => d.RecordedHours(
            CamerasWithSegments(config, root, d.Day), segmentMinutes, now));

        // The weakest clock any day with footage used. A window that is partly spans is only as
        // good as the spans in it.
        var measured = use.Select(d => d.MeasuredFrom(CamerasWithSegments(config, root, d.Day)))
                          .Where(m => m != RecordedFrom.Nothing)
                          .DefaultIfEmpty(RecordedFrom.Nothing)
                          .Max();

        return new StorageUse
        {
            Days = use,
            MeasuredFrom = measured,

            // Heaviest first, because the question this answers is "which camera is the bill" and
            // the answer is nearly always two of them.
            Cameras = byCamera.Values.OrderByDescending(c => c.Bytes).ToList(),

            RecordedHours = hours,

            // Per 24 hours of recording. Both tiers are divided by the same clock, so the split
            // between them stays meaningful even on a day the recorder only ran for an hour.
            ClipGbPerDay = hours > 0 ? use.Sum(d => d.ClipBytes) / 1e9 / hours * 24 : 0,
            ContinuousGbPerDay = hours > 0 ? use.Sum(d => d.ContinuousBytes) / 1e9 / hours * 24 : 0,

            TotalBytes = use.Sum(d => d.Bytes),
            FreeBytes = Free(root)
        };
    }

    /// <summary>
    /// How many cameras wrote continuous footage on a given day - the divisor that turns a segment
    /// count into recording time. Cameras that were added later, or that have continuous recording
    /// switched off, must not be counted or the day looks shorter than it was.
    /// </summary>
    private static int CamerasWithSegments(OpenTrueViewConfig config, string root, DateOnly day)
    {
        var count = 0;

        foreach (var cam in config.Cameras)
        {
            var dir = Path.Combine(root, cam.Id, day.ToString("yyyy-MM-dd"), OpenTrueViewConfig.ContinuousFolder);

            try
            {
                if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.mp4").Any()) count++;
            }
            catch (IOException) { }
        }

        return count;
    }

    /// <summary>
    /// A file that vanished between the listing and the measurement is not an error: retention
    /// deletes, and the recorder rotates, while this is walking.
    /// </summary>
    /// <summary>
    /// Size and last write in one stat. They are read together because the walk cannot afford two
    /// passes over tens of thousands of files, and because a file that vanished between them would
    /// otherwise contribute bytes to one answer and nothing to the other.
    /// </summary>
    private static (long Length, DateTime? Written) Stat(string path)
    {
        try
        {
            var info = new FileInfo(path);
            return (info.Length, info.LastWriteTime);
        }
        catch (IOException) { return (0, null); }
        catch (UnauthorizedAccessException) { return (0, null); }
    }

    private static void Span(DateTime? at, ref DateTime? first, ref DateTime? last)
    {
        first = Earlier(first, at);
        last = Later(last, at);
    }

    private static DateTime? Earlier(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : a < b ? a : b;

    private static DateTime? Later(DateTime? a, DateTime? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;

    private static long Free(string root)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace; }
        catch { return 0; }
    }
}

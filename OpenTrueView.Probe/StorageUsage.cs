namespace OpenTrueView.Probe;

/// <summary>One day of footage as it sits on disk, per tier.</summary>
public sealed record StorageDay(DateOnly Day, long ClipBytes, long ContinuousBytes, int Clips, int Segments)
{
    public long Bytes => ClipBytes + ContinuousBytes;

    /// <summary>
    /// How long the recorder was actually running that day, derived from the continuous tier.
    ///
    /// <para>This is the part that makes a rate honest. Dividing a day's bytes by 24 hours assumes
    /// the recorder ran all day, and dividing today's bytes by the hours since midnight assumes it
    /// started at midnight - the first soak started at 16:11, so that assumption reported
    /// <b>66 GB/day</b> for a fleet writing 194. The continuous tier is the clock: it writes
    /// fixed-length segments whenever the recorder is up and stops when it is not, so segments
    /// divided by the cameras writing them is recording time, in units of one segment.</para>
    /// </summary>
    public double RecordedHours(int cameras, double segmentMinutes) =>
        cameras <= 0 || Segments == 0
            ? 0
            : Math.Min(24, (double)Segments / cameras * segmentMinutes / 60);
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
    /// Recording time all these days add up to, from the continuous tier rather than the calendar.
    /// A day the recorder was down for half of is half a day here, which is what makes the rates
    /// below comparable across a fleet that has been stopped and started.
    /// </summary>
    public double RecordedHours { get; init; }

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

                // Non-recursive, so the continuous subfolder is not counted twice - the same trap
                // Retention had to avoid, where double-counting makes a space pass think it freed
                // twice what it did.
                foreach (var file in Directory.EnumerateFiles(dayDir, "*.mp4"))
                {
                    clipBytes += Length(file);
                    clips++;
                }

                var contDir = Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder);
                if (Directory.Exists(contDir))
                    foreach (var file in Directory.EnumerateFiles(contDir, "*.mp4"))
                    {
                        contBytes += Length(file);
                        segments++;
                    }

                var current = byDay.TryGetValue(day, out var existing)
                    ? existing
                    : new StorageDay(day, 0, 0, 0, 0);

                byDay[day] = current with
                {
                    ClipBytes = current.ClipBytes + clipBytes,
                    ContinuousBytes = current.ContinuousBytes + contBytes,
                    Clips = current.Clips + clips,
                    Segments = current.Segments + segments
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
        var hours = use.Sum(d => d.RecordedHours(CamerasWithSegments(config, root, d.Day), segmentMinutes));

        return new StorageUse
        {
            Days = use,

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
    private static long Length(string path)
    {
        try { return new FileInfo(path).Length; }
        catch (IOException) { return 0; }
        catch (UnauthorizedAccessException) { return 0; }
    }

    private static long Free(string root)
    {
        try { return new DriveInfo(Path.GetPathRoot(Path.GetFullPath(root))!).AvailableFreeSpace; }
        catch { return 0; }
    }
}

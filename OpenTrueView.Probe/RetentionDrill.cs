namespace OpenTrueView.Probe;

/// <summary>What one simulated day of the drill looked like after that day's sweep.</summary>
public sealed record DrillDay(
    DateTime Date,
    long BytesHeld,
    int ClipDays,
    int ContinuousDays,
    int OldestAgeDays,
    int Removed,
    long FreeBytes,
    List<string> Notes);

public sealed record DrillResult(
    string Root,
    int Cameras,
    double GbPerDay,
    double DiskGb,
    List<DrillDay> Days)
{
    /// <summary>
    /// How many of those cameras keep their substream, which decides what the space pass has to
    /// work with. Zero means a motion-first site: there is no expendable tier, so everything the
    /// space pass deletes is evidence. See <see cref="RetentionDrill"/>.
    /// </summary>
    public int SubstreamCameras { get; init; }

    /// <summary>Whether this fleet writes a substream tier at all.</summary>
    public bool HasSubstreamTier => SubstreamCameras > 0;

    /// <summary>The first day the tree stopped growing, or null if it never settled.</summary>
    public DrillDay? SteadyFrom => Days.FirstOrDefault(d =>
        Days.Where(o => o.Date >= d.Date).All(o => o.ClipDays == d.ClipDays));

    /// <summary>The day the modelled volume first ran out of room. The site's real question.</summary>
    public DrillDay? FirstSqueeze =>
        Days.FirstOrDefault(d => d.Notes.Any(n => n.Contains("free-space floor")));

    public bool SpacePassFired => FirstSqueeze is not null;
}

/// <summary>
/// Retention is the one major path in OpenTrueView with no evidence behind it. It has run hundreds
/// of times against the real fleet and correctly found nothing to do every single time, because
/// the oldest footage on disk is a day old against a thirty-day policy. "It has never thrown" is
/// not the same as "it works", and the first time it is wrong will be the first time it matters:
/// a sweep that deletes a day early destroys evidence, and one that deletes nothing fills the
/// volume and stops the recorder.
///
/// So this builds a tree of backdated day folders shaped like the real fleet and runs the
/// <i>real</i> sweep across it once per simulated day, advancing the clock. A quarter of a year
/// of operation in about a second.
///
/// <b>Footage is written at one byte per megabyte.</b> Proving a 5.4 TB policy does not fit a
/// 1.7 TB volume by writing 5.4 TB of zeroes is a test nobody runs twice, and the sweep does not
/// care how big a file is - it compares folder sizes to each other and to a floor. Both sides of
/// every comparison are scaled by the same constant, so the ordering and the arithmetic are the
/// ones the real fleet would produce. The free-space probe scales back up before answering, so
/// the floor the sweep reads out of the config is the site's genuine <c>minFreeGb</c> in real
/// gigabytes rather than a model of it.
///
/// <para><b>The tier a camera does not keep is not written at all, and that is the whole shape of
/// the answer rather than a detail of the fixture.</b> The space pass sheds continuous footage
/// first, regardless of age, because it is the expendable tier - so a drill that writes a
/// <c>continuous</c> folder for every camera every day hands the sweep something cheap to
/// sacrifice, and reports a policy settling at "N days of clips and 1 of continuous". On a site
/// that keeps no substream there is nothing cheap there: the first thing the space pass reaches
/// for is a day folder of motion clips, which is evidence. Same tree, same sweep, and the
/// opposite conclusion about what running out of disk costs.</para>
///
/// <para>This is the second place that trap has been found. The storage rate had it first, and it
/// was six times wrong for two days: <c>RecordedHours</c> derived recording time from the
/// continuous tier, which this site stopped writing on 2026-08-21, so every day answered zero
/// hours while its bytes stayed in the numerator. <i>A fixture that always supplies the tier
/// being divided by - or sacrificed - cannot find out what happens when it is gone.</i></para>
/// </summary>
public static class RetentionDrill
{
    /// <summary>One byte on disk stands for one megabyte of footage.</summary>
    private const long Scale = 1024L * 1024;

    /// <summary>
    /// What each camera wrote per day during the soak of 2026-08-19/20: 161 GB/day of motion
    /// clips and 19.3 GB/day of continuous, across fourteen cameras. Measured, not predicted -
    /// the predicted continuous floor was 1.7x the real figure, and a drill run on an estimate
    /// would answer the storage question with the estimate's error rather than the fleet's.
    ///
    /// <para><b>These are the fallback, not the answer.</b> They measure a fleet that was keeping
    /// its substream, and this site stopped on 2026-08-21 - so quoting them at a motion-first site
    /// overstates the clip rate by about two thirds and invents a substream tier underneath it.
    /// <c>retention --drill</c> measures the real tree with <see cref="StorageUsage"/> and only
    /// falls back here when there is nothing on disk to measure, which is a fresh install. Either
    /// way it says which it used, for the same reason the storage panel does.</para>
    /// </summary>
    public const double ClipsGbPerCameraDay = 161.0 / 14;

    public const double ContinuousGbPerCameraDay = 19.3 / 14;

    /// <summary>
    /// The fleet this drill would model: how many cameras, and how many of those keep the
    /// substream.
    ///
    /// <para>Exposed because the command has to size its per-camera rates <i>before</i> it can
    /// call <see cref="Run"/>, and counting the keepers itself would be a second answer to the
    /// question - one that disagrees on a config with no cameras at all, where the drill
    /// substitutes a synthetic fourteen and the command would have counted none. That is the
    /// shape of drift this project has paid for more than once.</para>
    /// </summary>
    public static (int Cameras, int Keeping) FleetShape(OpenTrueViewConfig config)
    {
        var fleet = Fleet(config);
        return (fleet.Count, fleet.Count(config.ContinuousEnabledFor));
    }

    /// <summary>The configured cameras, or a synthetic fourteen so the drill answers at all.</summary>
    private static List<CameraConfig> Fleet(OpenTrueViewConfig config) =>
        config.Cameras.Count > 0
            ? config.Cameras.ToList()
            : Enumerable.Range(1, 14).Select(i => new CameraConfig { Id = $"cam-{i:00}" }).ToList();

    public static DrillResult Run(
        OpenTrueViewConfig config,
        int days,
        double diskGb,
        double clipsGbPerCameraDay = ClipsGbPerCameraDay,
        double continuousGbPerCameraDay = ContinuousGbPerCameraDay,
        string? root = null,
        Action<DrillDay>? onDay = null)
    {
        root ??= Path.Combine(Path.GetTempPath(), $"opentrueview-drill-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var fleet = Fleet(config);
        var cameras = fleet.Select(c => c.Id).ToList();

        // Read off the real entries, before they are replaced below: whether a camera keeps its
        // substream is a per-camera override resolved against the site default, and the bare
        // stand-ins the sweep runs against carry no tuning. Getting this from the drill config
        // would silently answer with the site default for all fourteen.
        var keeps = fleet
            .Where(config.ContinuousEnabledFor)
            .Select(c => c.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var drillConfig = config with
        {
            Storage = config.Storage with { Root = root },
            Cameras = cameras.Select(id => new CameraConfig { Id = id, Host = "drill" }).ToList()
        };

        var capacity = Bytes(diskGb);
        var today = DateTime.Today;
        var log = new List<DrillDay>();

        // The last day written is today, so the tree ends in the state the real fleet would be
        // in after this many days of running - which is the state a sweep gets judged on.
        for (var i = days - 1; i >= 0; i--)
        {
            var date = today.AddDays(-i);

            foreach (var camera in cameras)
                WriteDay(root, camera, date, clipsGbPerCameraDay,
                    keeps.Contains(camera) ? continuousGbPerCameraDay : 0);

            var env = new SweepEnvironment(
                () => date,
                (_, notionallyFreed) =>
                    Math.Max(0, capacity - (DirectoryBytes(root) - notionallyFreed)) * Scale);

            var sweep = Retention.Sweep(drillConfig, dryRun: false, env);

            var held = DirectoryBytes(root);

            var day = new DrillDay(
                Date: date,
                BytesHeld: held * Scale,
                ClipDays: CountDays(root, continuousOnly: false),
                ContinuousDays: CountDays(root, continuousOnly: true),
                OldestAgeDays: OldestAgeDays(root, date),
                Removed: sweep.DirectoriesRemoved,
                FreeBytes: Math.Max(0, capacity - held) * Scale,
                Notes: sweep.Notes);

            log.Add(day);
            onDay?.Invoke(day);
        }

        // The mix, not a flat multiple: on this site fourteen cameras write clips and none writes
        // a substream, so a total that charged all fourteen for both tiers would be the soak's
        // fleet again under a measured-looking heading.
        var perDay = cameras.Count * clipsGbPerCameraDay + keeps.Count * continuousGbPerCameraDay;

        return new DrillResult(root, cameras.Count, perDay, diskGb, log)
        {
            SubstreamCameras = keeps.Count
        };
    }

    // ---------------------------------------------------------------- building the tree

    /// <summary>
    /// A day folder shaped the way the recorder writes one: several clips with a sidecar and a
    /// thumbnail beside each, and - only where that camera keeps its substream - a continuous
    /// subfolder of segments. The shape matters as much as the sizes: the sweep measures clip
    /// bytes non-recursively so the substream tier is not counted twice, and a drill run on empty
    /// folders could never catch that being wrong.
    ///
    /// <para><b>No substream means no folder, not an empty one.</b> An empty <c>continuous</c>
    /// directory is still enumerated by the sweep and still yielded as a tier folder, so the space
    /// pass would sort it to the front - it sorts substream first - delete it, free nothing, and
    /// go round again. Fourteen of those a day is a model of a fleet shedding an expendable tier
    /// that in fact has none, and the notes it produces would say so. The recorder does not create
    /// that directory when <c>ContinuousOptions.Keep</c> is false, and neither does this.</para>
    /// </summary>
    private static void WriteDay(string root, string camera, DateTime date, double clipsGb, double continuousGb)
    {
        var dayDir = Path.Combine(root, camera, date.ToString("yyyy-MM-dd"));
        Directory.CreateDirectory(dayDir);

        const int clipCount = 4;
        var clipBytes = Bytes(clipsGb) / clipCount;

        for (var i = 0; i < clipCount; i++)
        {
            var stem = Path.Combine(dayDir, $"{camera}-{date:yyyyMMdd}-{i:000000}");
            Write(stem + ".mp4", clipBytes);

            // A sidecar is a few hundred bytes and a thumbnail about 9 KB, so at one byte per
            // megabyte both round to nothing - which is the truth about what they cost. The
            // whole soak's thumbnails came to 54 KB against 88.6 GB of footage. They are here
            // for shape, not for weight: written at their real size they would have dominated
            // the model, and the first run of this drill filled the volume in three days
            // instead of nine because of exactly that.
            Write(stem + ".mp4.json", 1);
            Write(stem + ".mp4.jpg", 1);
        }

        if (continuousGb <= 0) return;

        var contDir = Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder);
        Directory.CreateDirectory(contDir);

        const int segmentCount = 3;
        var segmentBytes = Bytes(continuousGb) / segmentCount;

        for (var i = 0; i < segmentCount; i++)
            Write(Path.Combine(contDir, $"cont-{date:yyyyMMdd}-{i:000000}.mp4"), segmentBytes);
    }

    private static void Write(string path, long bytes)
    {
        // SetLength rather than writing zeroes: the sweep reads lengths, and a sparse file
        // keeps a quarter-year drill down to a few megabytes and a second of wall clock.
        using var f = File.Create(path);
        f.SetLength(Math.Max(1, bytes));
    }

    private static long Bytes(double gb) => (long)Math.Max(1, gb * 1024);

    // ---------------------------------------------------------------- reading it back

    public static long DirectoryBytes(string dir)
    {
        long total = 0;

        foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            try { total += new FileInfo(file).Length; } catch { }

        return total;
    }

    private static IEnumerable<(DateTime Date, bool HasContinuous)> DayFolders(string root)
    {
        foreach (var cameraDir in Directory.EnumerateDirectories(root))
            foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
                if (DateTime.TryParseExact(Path.GetFileName(dayDir), "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var date))
                    yield return (date, Directory.Exists(Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder)));
    }

    /// <summary>Distinct dates held, not folders - fourteen cameras share one day.</summary>
    private static int CountDays(string root, bool continuousOnly) =>
        DayFolders(root).Where(d => !continuousOnly || d.HasContinuous)
            .Select(d => d.Date).Distinct().Count();

    private static int OldestAgeDays(string root, DateTime today)
    {
        var dates = DayFolders(root).Select(d => d.Date).ToList();
        return dates.Count == 0 ? 0 : (int)(today - dates.Min()).TotalDays;
    }
}

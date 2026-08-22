namespace OpenTrueView.Probe;

/// <summary>Which detector cut a clip. Three answers, and the third is not a failure.</summary>
public enum TriggerSource
{
    /// <summary>The camera's own detector, reported over ONVIF.</summary>
    Camera,

    /// <summary>OpenTrueView's pixel differencer - either pinned, or promoted by the trigger audit.</summary>
    Pixel,

    /// <summary>
    /// No sidecar, so nothing recorded what fired. Every clip written before the sidecar existed
    /// is in this state, and so is one whose recorder died mid-clip. Counted separately rather
    /// than folded into either side, because a total that quietly absorbs the unknown is how a
    /// fleet gets described from a third of its data.
    /// </summary>
    Unrecorded
}

/// <summary>What one camera's clips say about what has been cutting them.</summary>
public sealed record CameraTriggers
{
    public string Camera { get; init; } = "";
    public string Name { get; init; } = "";

    public int Clips { get; init; }
    public int ByCamera { get; init; }
    public int ByPixel { get; init; }
    public int Unrecorded { get; init; }

    public long Bytes { get; init; }
    public double Seconds { get; init; }

    /// <summary>Hours of recording the clips are spread over, from first to last. Never zero.</summary>
    public double SpanHours { get; init; }

    /// <summary>
    /// The distinct trigger names seen, most common first - the ONVIF topics, and "pixel".
    /// Kept because a topic nobody recognises is exactly the fault <c>triggerTopics</c> exists for,
    /// and this is the only place it would show up after the fact.
    /// </summary>
    public List<(string Name, int Count)> Topics { get; init; } = [];

    /// <summary>Clips per hour of recording, which is the number that made cam-26 and cam-23
    /// stand out during the soak.</summary>
    public double PerHour => SpanHours > 0 ? Clips / SpanHours : 0;

    public double MeanSeconds => Clips > 0 ? Seconds / Clips : 0;
    public long MeanBytes => Clips > 0 ? Bytes / Clips : 0;

    /// <summary>
    /// The share cut by our own detector rather than the camera's. On this fleet that is either
    /// a pin or the trigger audit's promotion, and it is the number that says whether a promotion
    /// is doing anything in practice - which nothing else reports.
    /// </summary>
    public double PixelShare
    {
        get
        {
            var known = ByCamera + ByPixel;
            return known > 0 ? (double)ByPixel / known : 0;
        }
    }
}

/// <summary>
/// What has been cutting this site's clips, read off the archive.
///
/// <para><b>Re-scoped before building, which the notes asked for.</b> The camera-stats backlog line
/// wanted "trigger counts", and by the time it came up most of it already existed: the per-camera
/// storage split reports clips per camera, and every clip's sidecar records which detector fired.
/// So this is a query over data already on disk rather than a counter on the recorder's hot path -
/// which is the half that was genuinely missing and is deliberately still missing. See
/// <see cref="Caveat"/>.</para>
///
/// <para><b>It counts clips cut, not triggers raised, and it says so.</b> A trigger that arrived
/// while a clip was already open extends that clip rather than starting one - that is the merge
/// window, and it is the single most valuable thing the recorder does. So a camera that fired
/// fifty times during one person's walk across a lot appears here once. Naming this "trigger
/// counts" and printing a number that is not trigger counts would be the same fault as a topic
/// string assembled for a person and then matched on by a machine.</para>
///
/// <para>Pure over a list of <see cref="ClipEntry"/>, so it can be driven by the self-test and,
/// if a page ever wants it, by the page - the same arrangement as everything else here that has
/// two possible readers.</para>
/// </summary>
public static class TriggerStats
{
    /// <summary>
    /// What the sidecars cannot answer, in one sentence, printed next to every summary. The number
    /// that is missing is real and it is not free: counting merged triggers means a write on the
    /// path that is also assembling frames for every camera at once.
    /// </summary>
    public const string Caveat =
        "These are clips cut, not triggers raised. Motion arriving while a clip is already open " +
        "extends it rather than starting a new one, so one person crossing a lot is one clip and " +
        "not the fifty triggers behind it.";

    /// <summary>
    /// What fired, from a sidecar's trigger field. <c>null</c> means no sidecar at all, which is
    /// not the same as an unrecognised trigger and is not merged with it.
    /// </summary>
    public static TriggerSource Classify(string? trigger) => trigger switch
    {
        null or "" => TriggerSource.Unrecorded,

        // What PixelMotionDetector writes. Anything else came off the camera, including topics
        // this build has never heard of - which is the point, because those are the ones worth
        // seeing.
        "pixel" => TriggerSource.Pixel,
        _ => TriggerSource.Camera
    };

    /// <summary>One row per camera that has clips, heaviest first by clips per hour.</summary>
    public static List<CameraTriggers> Summarise(OpenTrueViewConfig config, IReadOnlyList<ClipEntry> clips)
    {
        var rows = new List<CameraTriggers>();

        foreach (var cam in config.Cameras)
        {
            var mine = clips.Where(c => c.Camera.Equals(cam.Id, StringComparison.OrdinalIgnoreCase)).ToList();
            if (mine.Count == 0) continue;

            var topics = mine
                .Select(c => c.Trigger)
                .Where(t => t is { Length: > 0 })
                .GroupBy(t => t!, StringComparer.OrdinalIgnoreCase)
                .Select(g => (Name: g.Key, Count: g.Count()))
                .OrderByDescending(t => t.Count)
                .ToList();

            rows.Add(new CameraTriggers
            {
                Camera = cam.Id,
                Name = cam.Name,
                Clips = mine.Count,
                ByCamera = mine.Count(c => Classify(c.Trigger) == TriggerSource.Camera),
                ByPixel = mine.Count(c => Classify(c.Trigger) == TriggerSource.Pixel),
                Unrecorded = mine.Count(c => Classify(c.Trigger) == TriggerSource.Unrecorded),
                Bytes = mine.Sum(c => c.Bytes),
                Seconds = mine.Sum(c => c.Seconds),
                SpanHours = SpanHoursOf(mine),
                Topics = topics
            });
        }

        rows.Sort((a, b) => b.PerHour.CompareTo(a.PerHour));
        return rows;
    }

    /// <summary>
    /// Clips per hour of the day, for one camera. This is the shape that found the dusk doubling
    /// during the soak - the fleet wrote twice its usual clips between 19:40 and 21:00 and no
    /// total would have shown it.
    /// </summary>
    public static int[] ByHour(IReadOnlyList<ClipEntry> clips)
    {
        var hours = new int[24];
        foreach (var clip in clips) hours[clip.Started.LocalDateTime.Hour]++;
        return hours;
    }

    /// <summary>
    /// How long the clips are spread over, first to last.
    ///
    /// <para>Deliberately not "hours since midnight" and not "days × 24". The first assumes the
    /// recorder started at midnight, which is exactly the mistake <c>StorageUsage</c> made and
    /// which understated this site's write rate by three times; the second assumes it ran all
    /// day. Measuring the clips' own extent assumes neither, and it is the honest denominator for
    /// a per-hour figure.</para>
    ///
    /// <para>Floored at a tenth of an hour, so a single clip cannot divide by zero and report an
    /// infinite rate.</para>
    /// </summary>
    public static double SpanHoursOf(IReadOnlyList<ClipEntry> clips)
    {
        if (clips.Count == 0) return 0;

        var first = clips.Min(c => c.Started);
        var last = clips.Max(c => c.Started.AddSeconds(c.Seconds));

        return Math.Max(0.1, (last - first).TotalHours);
    }
}

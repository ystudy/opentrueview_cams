namespace OpenTrueView.Probe;

/// <summary>
/// The retention policy a running recorder is sweeping to, held so the sweep loop reads it rather
/// than the copy it was started with.
///
/// <para><b>Site-wide, unlike <see cref="LiveSettings"/>, because the sweep is.</b> There is one
/// retention loop for the whole fleet and it takes the config as a whole, so the holder is one
/// object rather than one per camera - and it hands back a <see cref="StorageOptions"/> rather
/// than three loose numbers, so the sweep goes on reading exactly the type it always read.</para>
///
/// <para><b>Why a merge rather than a swap</b>, which is the same reason
/// <see cref="LiveSettings.Apply"/> merges. <see cref="StorageOptions"/> carries the three clocks
/// beside <see cref="StorageOptions.Root"/>, and the root is emphatically <b>not</b> live: every
/// recorder resolves its directory per clip and per segment from the root it started with, so a
/// root adopted here would have the sweep expiring one tree while the recorders wrote into
/// another, and nothing would look wrong until somebody went looking for last month. So
/// <see cref="Apply"/> overwrites only the three fields and keeps the root the recorder is really
/// using. Applying nothing but live settings stays a property of the code.</para>
///
/// <para><b>The next sweep is when it acts, and that is deliberate.</b> Lowering a clock does not
/// take effect from now on - it deletes everything already past the new cutoff, which on this site
/// is footage the space pass is fighting over daily. Waking the loop on a save would make a
/// settings form delete evidence seconds later with no dry run in front of it, where
/// <c>retention</c> at a console shows the whole plan first. So the sweep keeps its own timer and
/// the holder records when it last ran, purely so the reload can say how long until the change
/// bites. A live change with no evidence it landed is the thing this feature exists to avoid, and
/// on a thirty-minute timer "it is in force" is not evidence enough by itself.</para>
/// </summary>
public sealed class LiveRetention(StorageOptions storage)
{
    private volatile StorageOptions _storage = storage;

    /// <summary>What the sweep should expire to, as of now.</summary>
    public StorageOptions Storage => _storage;

    /// <summary>How many changes the policy has been told about. For the log and for the tests.</summary>
    public int Applied { get; private set; }

    /// <summary>When the sweep last ran, so a reload can say when the change will be acted on.</summary>
    public DateTimeOffset? LastSweep { get; set; }

    /// <summary>
    /// The keys this class actually applies, kept beside the code that applies them. See
    /// <see cref="LiveTunable.Applied"/> for what stops this drifting from the table.
    /// </summary>
    public static readonly IReadOnlySet<string> Applies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "storage.retentiondays", "storage.continuousretentiondays", "storage.minfreegb"
    };

    /// <summary>
    /// Adopts the live parts of a freshly read storage block, and returns what changed.
    ///
    /// <para>A clock going <i>down</i> says so in as many words, because that is the direction
    /// that deletes: the next sweep expires everything already older than the new cutoff, not
    /// merely everything that grows old from here.</para>
    /// </summary>
    public IReadOnlyList<string> Apply(StorageOptions next)
    {
        var current = _storage;
        var changed = new List<string>();

        if (current.RetentionDays != next.RetentionDays)
            changed.Add(Clock("clips", current.RetentionDays, next.RetentionDays));

        if (current.ContinuousRetentionDays != next.ContinuousRetentionDays)
            changed.Add(Clock("substream", current.ContinuousRetentionDays, next.ContinuousRetentionDays));

        if (current.MinFreeGb != next.MinFreeGb)
            changed.Add($"minFreeGb {current.MinFreeGb} -> {next.MinFreeGb} GB");

        if (changed.Count == 0) return [];

        // Only the three live fields. The root stays whatever this recorder opened its files
        // against, whatever the file now says.
        _storage = current with
        {
            RetentionDays = next.RetentionDays,
            ContinuousRetentionDays = next.ContinuousRetentionDays,
            MinFreeGb = next.MinFreeGb
        };

        Applied++;
        return changed;
    }

    /// <summary>How long until the change is acted on, in words, or null if that is not knowable.</summary>
    public string? NextSweepIn(TimeSpan interval, DateTimeOffset now)
    {
        if (LastSweep is not { } last) return null;

        var due = last + interval - now;
        return due <= TimeSpan.Zero ? "any moment now" : $"in about {due.TotalMinutes:0} minute(s)";
    }

    private static string Clock(string what, int from, int to) =>
        $"{what} retention {from} -> {to} days" +
        (to < from ? $" - the next sweep deletes {what} footage between {to} and {from} days old" : "");
}

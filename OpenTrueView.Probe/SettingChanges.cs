namespace OpenTrueView.Probe;

/// <summary>
/// What a save actually moved, in the vocabulary of <see cref="LiveTunable"/>, so that what is
/// said about a running recorder is decided by the change rather than by which form was posted.
///
/// <para><b>Why a diff rather than "this form touches recording settings".</b> The settings page
/// posts a whole card at once, and most saves move one field of the fifteen on it. Warning about
/// the fifteen is how the page came to advise a restart for a detection zone that is now instant,
/// and how <c>/api/storage</c> came to say nothing at all about clocks that are. A save can only
/// be described honestly by comparing what was stored with what is being stored.</para>
///
/// <para><b>Every one of these ends in a catch-all</b>, and that is the part worth keeping. The
/// named comparisons are normalised away and whatever is left of the record is compared
/// wholesale, so a field added to <see cref="CameraConfig"/> or <see cref="RecordingOverrides"/>
/// next year is reported under a name <see cref="LiveTunable"/> does not know - which resolves to
/// needing a restart. A silent hole is the failure this whole feature is shaped around; being
/// vague and cautious is not.</para>
/// </summary>
public static class SettingChanges
{
    /// <summary>The name a catch-all difference is reported under. Deliberately not a real key.</summary>
    public const string Unclassified = "(something else)";

    /// <summary>What differs between a stored camera and the one about to replace it.</summary>
    public static IReadOnlyList<string> Between(CameraConfig before, CameraConfig after)
    {
        var keys = new List<string>();

        Add(keys, before.Name != after.Name, "name");
        Add(keys, before.Host != after.Host, "host");
        Add(keys, before.Username != after.Username, "username");
        Add(keys, before.Enabled != after.Enabled, "enabled");
        Add(keys, before.ClockManual != after.ClockManual, "clockManual");
        Add(keys, before.ClockReadOnly != after.ClockReadOnly, "clockReadOnly");
        Add(keys, !Same(before.ObjectClasses, after.ObjectClasses), "objectClasses");
        Add(keys, !Same(before.TriggerTopics, after.TriggerTopics), "triggerTopics");

        keys.AddRange(Between(before.Tuning, after.Tuning, ""));

        // Everything named above is normalised, so what is compared here is the rest of the
        // record: the profiles, the password, the MAC. None of those is a config-set key and all
        // of them mean a recorder to stand up again.
        var rest = before with
        {
            Name = after.Name, Host = after.Host, Username = after.Username,
            Enabled = after.Enabled, ClockManual = after.ClockManual,
            ClockReadOnly = after.ClockReadOnly, ObjectClasses = after.ObjectClasses,
            TriggerTopics = after.TriggerTopics, Tuning = after.Tuning
        };

        Add(keys, rest != after, Unclassified);
        return keys;
    }

    /// <summary>
    /// What differs between two blocks of recording settings.
    /// </summary>
    /// <param name="prefix">
    /// <c>"defaults."</c> for the site block and empty for a camera's overrides - the two are the
    /// same record and different keys, which is exactly why the table lists both spellings.
    /// </param>
    public static IReadOnlyList<string> Between(
        RecordingOverrides? before, RecordingOverrides? after, string prefix)
    {
        var a = before ?? new RecordingOverrides();
        var b = after ?? new RecordingOverrides();
        var keys = new List<string>();

        Add(keys, a.PreRollSeconds != b.PreRollSeconds, prefix + "preRoll");
        Add(keys, a.PostRollSeconds != b.PostRollSeconds, prefix + "postRoll");
        Add(keys, a.MergeWindowSeconds != b.MergeWindowSeconds, prefix + "mergeWindow");
        Add(keys, a.MaxClipMinutes != b.MaxClipMinutes, prefix + "maxClipMinutes");
        Add(keys, a.SegmentMinutes != b.SegmentMinutes, prefix + "segmentMinutes");
        Add(keys, a.Continuous != b.Continuous, prefix + "continuous");
        Add(keys, a.RecordAudio != b.RecordAudio, prefix + "recordAudio");
        Add(keys, a.MotionMode != b.MotionMode, prefix + "motionMode");
        Add(keys, a.MotionThreshold != b.MotionThreshold, prefix + "motionThreshold");
        Add(keys, !Same(a.MotionIgnore, b.MotionIgnore), prefix + "motionIgnore");
        Add(keys, a.AiMode != b.AiMode, prefix + "aiMode");

        var rest = a with
        {
            PreRollSeconds = b.PreRollSeconds, PostRollSeconds = b.PostRollSeconds,
            MergeWindowSeconds = b.MergeWindowSeconds, MaxClipMinutes = b.MaxClipMinutes,
            SegmentMinutes = b.SegmentMinutes, Continuous = b.Continuous,
            RecordAudio = b.RecordAudio, MotionMode = b.MotionMode,
            MotionThreshold = b.MotionThreshold, MotionIgnore = b.MotionIgnore,
            AiMode = b.AiMode
        };

        Add(keys, rest != b, prefix + Unclassified);
        return keys;
    }

    /// <summary>What differs between the stored storage block and the one about to replace it.</summary>
    public static IReadOnlyList<string> Between(StorageOptions before, StorageOptions after)
    {
        var keys = new List<string>();

        // The root is compared the way the filesystem compares it, and the way StorageTarget
        // already resolved it - a case-different spelling of the same directory is not a move.
        Add(keys, !string.Equals(before.Root, after.Root, StringComparison.OrdinalIgnoreCase),
            "storage.root");

        Add(keys, before.RetentionDays != after.RetentionDays, "storage.retentionDays");
        Add(keys, before.ContinuousRetentionDays != after.ContinuousRetentionDays,
            "storage.continuousRetentionDays");
        Add(keys, before.MinFreeGb != after.MinFreeGb, "storage.minFreeGb");

        var rest = before with
        {
            Root = after.Root, RetentionDays = after.RetentionDays,
            ContinuousRetentionDays = after.ContinuousRetentionDays, MinFreeGb = after.MinFreeGb
        };

        Add(keys, rest != after, "storage." + Unclassified);
        return keys;
    }

    private static void Add(List<string> keys, bool changed, string key)
    {
        if (changed) keys.Add(key);
    }

    private static bool Same<T>(IReadOnlyList<T>? a, IReadOnlyList<T>? b)
    {
        if ((a is null || a.Count == 0) && (b is null || b.Count == 0)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        return a.SequenceEqual(b);
    }
}

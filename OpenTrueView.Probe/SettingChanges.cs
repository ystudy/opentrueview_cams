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
        Add(keys, a.ListenAudio != b.ListenAudio, prefix + "listenAudio");
        Add(keys, a.TalkAudio != b.TalkAudio, prefix + "talkAudio");
        Add(keys, a.PtzControl != b.PtzControl, prefix + "ptzControl");
        Add(keys, a.PtzPower != b.PtzPower, prefix + "ptzPower");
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
            AiMode = b.AiMode,

            // Named above and normalised here, and both halves are needed. A field compared
            // explicitly and left out of this record still differs when the catch-all runs, so a
            // save that moved only listening reported listenAudio AND "(something else)" - which
            // resolves to needing a restart, on two keys the recorder never reads. It was
            // unreachable until the settings page grew the controls, because nothing else could
            // move them.
            ListenAudio = b.ListenAudio, TalkAudio = b.TalkAudio,
            PtzControl = b.PtzControl, PtzPower = b.PtzPower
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

    /// <summary>
    /// What differs between the stored object-detector block and the one about to replace it.
    ///
    /// <para><b>Every key here needs the recorder restarted, and none of them is in
    /// <see cref="LiveTunable.Keys"/>.</b> That is deliberate rather than an omission: the table's
    /// self-test drives every key it holds through the real <c>config set</c>, and this block is
    /// not set that way - it is <c>config ai</c> and the settings panel. Putting these in the
    /// table would mean inventing <c>config set</c> keys nobody uses, so they rely on
    /// <see cref="LiveTunable.EffectOf(string)"/> falling through to
    /// <see cref="SettingEffect.NeedsRestart"/> for a key it does not know - which is the safe
    /// direction the fallback exists for, and is pinned by the self-test.</para>
    ///
    /// <para><b>Why they are all restart-only.</b> <c>SubjectWindow</c> is built once, when the
    /// run makes its plans, from the config loaded at start-up - so the command, the class list,
    /// the confidence floor, the frame size, the rate and the window are all captured then. The
    /// per-camera <c>aiMode</c> is the exception and is live, which is exactly why this had to be
    /// said: one half of this feature reports "picked up without a restart" and the other half
    /// needs one, and until now the panel said nothing at all about the second.</para>
    /// </summary>
    public static IReadOnlyList<string> BetweenAi(AiOptions? before, AiOptions? after)
    {
        // Switched on or off outright, which is one fact rather than six.
        if (before is null || after is null)
            return before is null && after is null ? [] : ["aiDetector"];

        var keys = new List<string>();

        Add(keys, before.Command != after.Command, "aiDetector");
        Add(keys, before.Arguments != after.Arguments, "aiArguments");
        Add(keys, !Same(before.Classes, after.Classes), "aiClasses");
        Add(keys, before.Confidence != after.Confidence, "aiConfidence");
        Add(keys, before.Width != after.Width || before.Height != after.Height, "aiFrameSize");
        Add(keys, before.Fps != after.Fps, "aiFps");
        Add(keys, before.WindowSeconds != after.WindowSeconds, "aiWindow");

        var rest = before with
        {
            Command = after.Command, Arguments = after.Arguments, Classes = after.Classes,
            Confidence = after.Confidence, Width = after.Width, Height = after.Height,
            Fps = after.Fps, WindowSeconds = after.WindowSeconds
        };

        // The catch-all every diff here ends in: a field added to AiOptions next year is reported
        // under a name nothing knows, which resolves to needing a restart.
        Add(keys, rest != after, "ai." + Unclassified);
        return keys;
    }

    /// <summary>
    /// What a dynamic-DNS save moved. Same shape as <see cref="BetweenAi"/> for the same reason:
    /// the panel posts the whole block, and warning about fields that did not move is how the
    /// settings page originally came to advise restarts for zones already in force.
    ///
    /// <para>The password compares by <see cref="Secret"/>'s own value equality, and that does the
    /// right thing for the one flow the page has: a blank field carries the stored instance
    /// through (equal - nothing moved), and a typed one is freshly protected, whose ciphertext
    /// differs even for the same plaintext (reported as changed - which a deliberately re-entered
    /// password is).</para>
    /// </summary>
    public static IReadOnlyList<string> BetweenDdns(DdnsOptions? before, DdnsOptions? after)
    {
        if (before is null || after is null)
            return before is null && after is null ? [] : ["ddns"];

        var keys = new List<string>();

        Add(keys, before.Hostname != after.Hostname, "ddnsHostname");
        Add(keys, before.Username != after.Username, "ddnsUsername");
        Add(keys, before.Password != after.Password, "ddnsPassword");
        Add(keys, before.UpdateUrl != after.UpdateUrl, "ddnsProvider");

        var rest = before with
        {
            Hostname = after.Hostname, Username = after.Username,
            Password = after.Password, UpdateUrl = after.UpdateUrl
        };

        // The catch-all every diff here ends in: a field added to DdnsOptions next year is
        // reported under a name nothing knows, which resolves to needing a restart.
        Add(keys, rest != after, "ddns." + Unclassified);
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

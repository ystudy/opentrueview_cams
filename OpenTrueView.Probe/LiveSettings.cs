namespace OpenTrueView.Probe;

/// <summary>
/// The settings a running recorder can be told about, held so that everything reading them sees a
/// change without anything being rebuilt.
///
/// <para><b>The per-camera holder</b>; <see cref="LiveRetention"/> is the site-wide one, and the
/// split is not tidiness - a camera's settings belong to a plan that outlives its recorders, and
/// the retention policy belongs to one sweep loop for the whole fleet. It holds two things: the
/// detection knobs, which are what somebody changes, looks at, and changes again, and the clip
/// timings, which decide when a clip closes. The segment length is the same *kind* of setting and
/// is not here yet. <see cref="Applies"/> is what keeps that honest: until a key is really applied
/// it stays <see cref="SettingEffect.NeedsRestart"/> in <see cref="LiveTunable"/>, and the
/// self-test fails if <see cref="LiveTunable.Applied"/> and the live set ever disagree.</para>
///
/// <para><b>The two halves are held differently, and the difference is worth reading before
/// adding a third.</b> The clip timings are a record of their own, carrying nothing but the three
/// live fields, because the options record a clip recorder is using is assembled per recorder -
/// with the directory and the classifier bolted on - and thrown away when that recorder is
/// replaced, so there is nothing durable to merge into. The detection settings are merged instead,
/// for the reason below. Both arrangements reach the same guarantee by different routes: nothing
/// that is not live can be applied.</para>
///
/// <para><b>Why a merge rather than a swap.</b> <see cref="PixelMotionOptions"/> mixes settings
/// that may change under a running recorder with ones that may not: the threshold may, the
/// analysis size and frame rate may not, because those are arguments to an FFmpeg process that is
/// already running. Adopting a freshly computed record wholesale would carry the second kind
/// across too, and the decoder would then be described by numbers it is not using. So
/// <see cref="Apply"/> takes the record in use and overwrites only the live fields. Applying
/// nothing but live settings is a property of the code rather than a rule somebody has to keep.</para>
///
/// <para><b>Why a volatile record rather than a lock.</b> It is one immutable record swapped in a
/// single assignment, and the reader takes its own copy at the top of each frame. It therefore
/// sees the old value or the new one and never a half-applied mixture - the same guarantee as
/// applying between access units, without a queue or a scheduling hop to get wrong.</para>
/// </summary>
public sealed class LiveSettings(
    PixelMotionOptions motion, ClipTimings clip, ContinuousTimings segment, TriggerFilter triggers)
{
    private volatile PixelMotionOptions _motion = motion;
    private volatile ClipTimings _clip = clip;
    private volatile ContinuousTimings _segment = segment;
    private volatile TriggerFilter _triggers = triggers;

    /// <summary>What the pixel differencer should decide with, as of now.</summary>
    public PixelMotionOptions Motion => _motion;

    /// <summary>
    /// What the <b>next</b> clip should be opened under, as of now.
    ///
    /// <para>Next rather than current, and that is a rule rather than an implementation detail:
    /// the post-roll and the merge window decide when an open file stops being written, so
    /// applying them to a clip already running would move its end after the fact.
    /// <see cref="ClipRecorder"/> reads this once, when it opens a clip, and uses that answer for
    /// the whole of it.</para>
    /// </summary>
    public ClipTimings Clip => _clip;

    /// <summary>
    /// What the <b>next</b> substream segment should be opened under, as of now. Next for the
    /// same reason <see cref="Clip"/> is: a file rotates on the length it began with, or its
    /// length is neither the old setting nor the new one.
    /// </summary>
    public ContinuousTimings Segment => _segment;

    /// <summary>
    /// Which notifications count as motion, as of now - and <b>now</b> rather than next, unlike
    /// the two above. They are matched per event and a notification is over the instant it is
    /// judged, so there is no file whose rules could change underneath it.
    /// </summary>
    public TriggerFilter Triggers => _triggers;

    /// <summary>How many changes this camera has been told about. For the log and for the tests.</summary>
    public int Applied { get; private set; }

    /// <summary>
    /// The keys this class actually applies, kept beside the code that applies them.
    ///
    /// <para>It is one half of <see cref="LiveTunable.Applied"/>, which the self-test asserts is
    /// exactly the set <see cref="LiveTunable"/> calls <see cref="SettingEffect.Live"/>. Without
    /// that, a key could be advertised as live while nothing applied it - which is the worst
    /// possible version of this feature: a site told no restart was needed, and a setting that
    /// silently never took effect.</para>
    /// </summary>
    public static readonly IReadOnlySet<string> Applies = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "motionthreshold", "motionignore",

        // Both spellings of each clip timing, because a camera's effective value resolves camera
        // override -> site default -> built-in, and Apply is handed whatever ClipOptionsFor made
        // of all three. Changing only the site default moves every camera with no override of its
        // own, so advertising one spelling as live and not the other would be right for part of
        // this fleet and silently wrong for the rest.
        "postroll", "mergewindow", "maxclipminutes",
        "defaults.postroll", "defaults.mergewindow", "defaults.maxclipminutes",

        // The substream tier's own, and both spellings for the same reason.
        "segmentminutes", "defaults.segmentminutes",

        // Per camera only - a topic set and a class list are what a camera says about itself,
        // discovered rather than chosen, so they have no site-wide spelling to keep in step.
        "objectclasses", "triggertopics"
    };

    /// <summary>
    /// Adopts the live parts of freshly computed settings, and returns what changed so the
    /// recorder can say so. An empty list means this camera's settings did not move, which is
    /// worth reporting too - it is the difference between "applied" and "nothing here was for me".
    /// </summary>
    public IReadOnlyList<string> Apply(
        PixelMotionOptions next, ClipTimings nextClip, ContinuousTimings nextSegment,
        TriggerFilter nextTriggers)
    {
        var current = _motion;
        var changed = new List<string>();

        if (Math.Abs(current.AreaThreshold - next.AreaThreshold) > double.Epsilon)
            changed.Add($"motionThreshold {current.AreaThreshold:P2} -> {next.AreaThreshold:P2}");

        if (!SameRegions(current.IgnoreRegions, next.IgnoreRegions))
            changed.Add($"motionIgnore {Regions(current.IgnoreRegions)} -> {Regions(next.IgnoreRegions)}");

        var clipMoved = ClipChanges(_clip, nextClip);
        changed.AddRange(clipMoved);

        var segmentMoved = _segment.SegmentLength != nextSegment.SegmentLength;

        if (segmentMoved)
            changed.Add($"segmentMinutes {_segment.SegmentLength.TotalMinutes:0.#}m -> " +
                        $"{nextSegment.SegmentLength.TotalMinutes:0.#}m - from the next segment; " +
                        "one already open rotates on the length it began with");

        // Compared by contents rather than by the record's own equality, which for an array
        // member is reference equality - two freshly parsed configs would differ every reload.
        var triggersMoved =
            !SameList(_triggers.ObjectClasses, nextTriggers.ObjectClasses) ||
            !SameList(_triggers.TriggerTopics, nextTriggers.TriggerTopics);

        if (!SameList(_triggers.ObjectClasses, nextTriggers.ObjectClasses))
            changed.Add($"objectClasses {List(_triggers.ObjectClasses)} -> {List(nextTriggers.ObjectClasses)}" +
                        " - matched against the next event");

        if (!SameList(_triggers.TriggerTopics, nextTriggers.TriggerTopics))
            changed.Add($"triggerTopics {List(_triggers.TriggerTopics)} -> {List(nextTriggers.TriggerTopics)}" +
                        " - matched against the next event");

        if (changed.Count == 0) return [];

        // Only the two live fields. The analysis geometry, the frame rate, the warm-up and the
        // lighting constants stay exactly as the running decoder has them.
        _motion = current with
        {
            AreaThreshold = next.AreaThreshold,
            IgnoreRegions = next.IgnoreRegions
        };

        // Wholesale, because there is nothing in a ClipTimings that is not live - which is the
        // whole reason it is a record of its own. See the class remarks.
        if (clipMoved.Count > 0) _clip = nextClip;
        if (segmentMoved) _segment = nextSegment;
        if (triggersMoved) _triggers = nextTriggers;

        Applied++;
        return changed;
    }

    /// <summary>
    /// What moved between two sets of clip timings, said in a way that admits when it lands.
    ///
    /// <para>Every line says "from the next clip", because that is the honest answer and because
    /// somebody who has just lowered the post-roll and is watching a ten-minute merged clip run on
    /// would otherwise reasonably conclude the change had not been picked up. Same reason
    /// <see cref="LiveRetention"/> says when the next sweep is due.</para>
    /// </summary>
    private static List<string> ClipChanges(ClipTimings current, ClipTimings next)
    {
        var changed = new List<string>();

        if (current.PostRoll != next.PostRoll)
            changed.Add(Moved("postRoll", current.PostRoll.TotalSeconds, next.PostRoll.TotalSeconds, "s"));

        if (current.MergeWindow != next.MergeWindow)
            changed.Add(Moved("mergeWindow", current.MergeWindow.TotalSeconds, next.MergeWindow.TotalSeconds, "s"));

        if (current.MaxClipLength != next.MaxClipLength)
            changed.Add(Moved("maxClipMinutes", current.MaxClipLength.TotalMinutes, next.MaxClipLength.TotalMinutes, "m"));

        return changed;

        static string Moved(string what, double from, double to, string unit) =>
            $"{what} {from:0.#}{unit} -> {to:0.#}{unit} - from the next clip; one already open " +
            "closes under the timings it opened with";
    }

    private static bool SameRegions(IReadOnlyList<MotionRegion>? a, IReadOnlyList<MotionRegion>? b)
    {
        if ((a is null || a.Count == 0) && (b is null || b.Count == 0)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        return !a.Where((r, i) => !r.Equals(b[i])).Any();
    }

    private static bool SameList(string[]? a, string[]? b)
    {
        if ((a is null || a.Length == 0) && (b is null || b.Length == 0)) return true;
        return a is not null && b is not null && a.SequenceEqual(b, StringComparer.Ordinal);
    }

    /// <summary>
    /// A list for a log line, and <c>(the camera's own)</c> rather than <c>(none)</c> for null -
    /// an absent topic override does not mean nothing triggers, it means the built-in
    /// classification decides, which is what almost every camera here uses.
    /// </summary>
    private static string List(string[]? v) =>
        v is { Length: > 0 } ? string.Join("/", v) : "(the built-in classification)";

    private static string Regions(IReadOnlyList<MotionRegion>? v) =>
        v is { Count: > 0 } ? $"{v.Count} region(s)" : "(none)";
}

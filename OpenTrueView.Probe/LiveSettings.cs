namespace OpenTrueView.Probe;

/// <summary>
/// The settings a running recorder can be told about, held so that everything reading them sees a
/// change without anything being rebuilt.
///
/// <para><b>It holds the detection knobs and nothing else, on purpose.</b> The threshold and the
/// detection zone are the settings somebody changes, looks at the result, and changes again -
/// which is the whole reason restarting was a hassle. This is the per-camera holder;
/// <see cref="LiveRetention"/> is the site-wide one, and the split is not tidiness - a camera's
/// settings belong to a plan that outlives its recorders, and the retention policy belongs to one
/// sweep loop for the whole fleet. The clip timings and the segment length are the same *kind* of
/// setting and will come here the same way, but they are reached through options records built
/// with callbacks in them, so wiring them is a restructure rather than a line. <see cref="Applies"/>
/// is what keeps that honest: until a key is really applied it stays
/// <see cref="SettingEffect.NeedsRestart"/> in <see cref="LiveTunable"/>, and the self-test fails
/// if <see cref="LiveTunable.Applied"/> and the live set ever disagree.</para>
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
public sealed class LiveSettings(PixelMotionOptions motion)
{
    private volatile PixelMotionOptions _motion = motion;

    /// <summary>What the pixel differencer should decide with, as of now.</summary>
    public PixelMotionOptions Motion => _motion;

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
        "motionthreshold", "motionignore"
    };

    /// <summary>
    /// Adopts the live parts of freshly computed settings, and returns what changed so the
    /// recorder can say so. An empty list means this camera's settings did not move, which is
    /// worth reporting too - it is the difference between "applied" and "nothing here was for me".
    /// </summary>
    public IReadOnlyList<string> Apply(PixelMotionOptions next)
    {
        var current = _motion;
        var changed = new List<string>();

        if (Math.Abs(current.AreaThreshold - next.AreaThreshold) > double.Epsilon)
            changed.Add($"motionThreshold {current.AreaThreshold:P2} -> {next.AreaThreshold:P2}");

        if (!SameRegions(current.IgnoreRegions, next.IgnoreRegions))
            changed.Add($"motionIgnore {Regions(current.IgnoreRegions)} -> {Regions(next.IgnoreRegions)}");

        if (changed.Count == 0) return [];

        // Only the two live fields. The analysis geometry, the frame rate, the warm-up and the
        // lighting constants stay exactly as the running decoder has them.
        _motion = current with
        {
            AreaThreshold = next.AreaThreshold,
            IgnoreRegions = next.IgnoreRegions
        };

        Applied++;
        return changed;
    }

    private static bool SameRegions(IReadOnlyList<MotionRegion>? a, IReadOnlyList<MotionRegion>? b)
    {
        if ((a is null || a.Count == 0) && (b is null || b.Count == 0)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        return !a.Where((r, i) => !r.Equals(b[i])).Any();
    }

    private static string Regions(IReadOnlyList<MotionRegion>? v) =>
        v is { Count: > 0 } ? $"{v.Count} region(s)" : "(none)";
}

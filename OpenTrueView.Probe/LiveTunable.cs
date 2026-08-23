namespace OpenTrueView.Probe;

/// <summary>What changing a setting does to a recorder that is already running.</summary>
public enum SettingEffect
{
    /// <summary>
    /// The running recorder picks it up without being restarted. These are decision inputs -
    /// numbers and small structures the detection and clip logic consults per frame or per
    /// trigger - rather than anything that defines a stream.
    /// </summary>
    Live,

    /// <summary>
    /// The recorder has to be restarted. Each of these decides the shape of a stream or of the
    /// process tree, not a decision made against one: a different profile means a new DESCRIBE,
    /// SETUP and PLAY, and turning a tier on or off means a pipeline that does or does not exist.
    /// </summary>
    NeedsRestart,

    /// <summary>
    /// Nothing about a running recorder depends on it, so there is nothing to restart for and
    /// nothing to apply. A camera's friendly name is the clearest case: the pages read it from
    /// the config every time they draw.
    ///
    /// <para>This bucket exists because without it the honest answer to "do I need to restart"
    /// gets rounded up to yes. It was: <c>NoteIfRecording</c> took no key at all, so
    /// <c>config set cam-17 name "OFFICE 1"</c> told somebody to restart the recorder that
    /// records their property. A warning that fires on things it does not apply to is a warning
    /// people learn to ignore, which is the same argument this project already makes about
    /// marking a down ONVIF service red on the health page.</para>
    /// </summary>
    NotTheRecorder
}

/// <summary>
/// Which settings a running recorder can be told about, and which need it restarted.
///
/// <para><b>This is one table on purpose, and it is the whole of the feature's correctness.</b>
/// The same fact is needed in three places - the recorder, which must refuse to apply anything
/// outside the live set; <c>config set</c>, which says whether a restart is needed; and the
/// settings page, which says the same thing in a browser. Three copies of one fact is precisely
/// the shape that let the built-in post-roll be 30 in one table and 10 in another for months,
/// invisible because each copy was right where it was read.</para>
///
/// <para><b>A key in neither bucket is the real failure</b>, which is why the self-test asserts
/// that every key <c>config set</c> accepts appears here exactly once. Missing a key means either
/// warning about a restart nobody needs, or - much worse - not warning about one they do, and
/// leaving somebody to believe a setting is in force when the recorder has never heard of it.</para>
/// </summary>
public static class LiveTunable
{
    /// <summary>
    /// Every key <c>config set</c> understands, and what it does to a running recorder. Keys are
    /// lower-case because that is how <c>config set</c> matches them.
    /// </summary>
    public static readonly IReadOnlyDictionary<string, SettingEffect> Keys =
        new Dictionary<string, SettingEffect>(StringComparer.OrdinalIgnoreCase)
        {
            // -- site-wide ------------------------------------------------------------------

            // Read by the retention loop each sweep once it reads through the holder. Nothing
            // per-frame depends on them, which makes these the cheapest members of the live set.
            ["storage.retentiondays"] = SettingEffect.Live,
            ["storage.continuousretentiondays"] = SettingEffect.Live,
            ["storage.minfreegb"] = SettingEffect.Live,

            // Open file handles into a tree, and every recorder resolves its directory per clip
            // and per segment from it. Moving it under a running recorder is a different feature.
            ["storage.root"] = SettingEffect.NeedsRestart,

            // Read when a clip opens, so they apply to the next one rather than to any clip that
            // is already running - see ClipRecorder, where all clip state is mutated on the frame
            // loop for the same reason.
            ["defaults.preroll"] = SettingEffect.Live,
            ["defaults.postroll"] = SettingEffect.Live,
            ["defaults.mergewindow"] = SettingEffect.Live,
            ["defaults.maxclipminutes"] = SettingEffect.Live,

            // Read per frame in the continuous recorder's rotation test, so a change lands at the
            // next rotation.
            ["defaults.segmentminutes"] = SettingEffect.Live,

            // Decides whether the substream tier is written at all, which is a pipeline rather
            // than a number.
            ["defaults.continuous"] = SettingEffect.NeedsRestart,

            // -- per camera -----------------------------------------------------------------

            ["preroll"] = SettingEffect.Live,
            ["postroll"] = SettingEffect.Live,
            ["mergewindow"] = SettingEffect.Live,
            ["maxclipminutes"] = SettingEffect.Live,
            ["segmentminutes"] = SettingEffect.Live,

            // A number compared against every frame's score, and a mask rasterised from a list of
            // rectangles. The mask is rebuilt in place; the differencer is never reconstructed,
            // because it carries the reference frame and the warm-up count between frames.
            ["motionthreshold"] = SettingEffect.Live,
            ["motionignore"] = SettingEffect.Live,

            // Starts or stops a subprocess, and the gate consults SubjectWindow per trigger.
            ["aimode"] = SettingEffect.Live,

            // Matched per event, against events that are already arriving.
            ["objectclasses"] = SettingEffect.Live,
            ["triggertopics"] = SettingEffect.Live,

            // Which detectors exist for this camera at all - an event pump, a pixel differencer,
            // or both - so it is a process tree rather than a decision.
            ["motionmode"] = SettingEffect.NeedsRestart,

            // A second RTP track, which means a new DESCRIBE, SETUP and PLAY.
            ["recordaudio"] = SettingEffect.NeedsRestart,

            // Whether the substream tier is written for this camera.
            ["continuous"] = SettingEffect.NeedsRestart,

            // Where and as whom to connect, and whether to record this camera at all. Each means
            // standing a recorder up or tearing one down.
            ["host"] = SettingEffect.NeedsRestart,
            ["username"] = SettingEffect.NeedsRestart,
            ["enabled"] = SettingEffect.NeedsRestart,

            // -- nothing a running recorder reads ---------------------------------------------

            // Drawn by the pages straight from the config. The recorder uses it for log prefixes
            // and nothing else.
            ["name"] = SettingEffect.NotTheRecorder,

            // Read by 'config time' and the health page when they talk to a camera. The recorder
            // never consults either: it stamps triggers with our clock on purpose, because a
            // camera years out would ask PreRollBuffer for a moment it has never held.
            ["clockmanual"] = SettingEffect.NotTheRecorder,
            ["clockreadonly"] = SettingEffect.NotTheRecorder
        };

    /// <summary>
    /// What changing <paramref name="key"/> does to a running recorder.
    ///
    /// <para>An unknown key answers <see cref="SettingEffect.NeedsRestart"/>, which is the safe
    /// direction and the only one available: a key nobody has classified might be anything, and
    /// telling somebody to restart when they need not costs a minute, while telling them not to
    /// when they must leaves a setting silently not in force. The self-test is what stops this
    /// fallback ever being reached in practice.</para>
    /// </summary>
    public static SettingEffect EffectOf(string key) =>
        Keys.TryGetValue(key, out var effect) ? effect : SettingEffect.NeedsRestart;

    /// <summary>Whether a running recorder can be told about this without being restarted.</summary>
    public static bool IsLive(string key) => EffectOf(key) == SettingEffect.Live;
}

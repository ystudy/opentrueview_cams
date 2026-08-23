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
            // NOT-YET-LIVE, and marked NeedsRestart deliberately.
            //
            // Several keys below are live in *kind* - they are numbers consulted per frame, per
            // clip or per sweep, exactly like the ones that are live - and are still marked
            // NeedsRestart because nothing applies them yet. That is the honest answer while it
            // is true: saying Live would tell a site no restart was needed and leave the setting
            // silently never in force, which is a worse failure than the restart it saves.
            //
            // Applied, below, is the other half. It lists what is really applied, and the
            // self-test asserts the two sets are identical - so moving a key into Live without
            // wiring it fails, and wiring one without moving it fails too. Each key marked
            // NOT-YET-LIVE below is a candidate, in rough order of value.

            // -- site-wide ------------------------------------------------------------------

            // LIVE. Read once per sweep with no per-frame state behind them, which made these the
            // cheapest of the candidates and the most wanted: this site fills its volume in days,
            // so a retention clock is exactly the thing somebody needs to change without stopping
            // the recording. LiveRetention holds them and the sweep loop reads through it.
            //
            // Acted on at the next sweep rather than at once, deliberately - see LiveRetention.
            ["storage.retentiondays"] = SettingEffect.Live,
            ["storage.continuousretentiondays"] = SettingEffect.Live,
            ["storage.minfreegb"] = SettingEffect.Live,

            // Open file handles into a tree, and every recorder resolves its directory per clip
            // and per segment from it. Moving it under a running recorder is a different feature.
            ["storage.root"] = SettingEffect.NeedsRestart,

            // NOT-YET-LIVE, except the pre-roll, which is genuinely restart-only.
            //
            // PreRollBuffer is constructed once with a window taken from the pre-roll, and evicts
            // anything older. Raising the pre-roll under a running recorder would therefore ask
            // for frames the buffer had already thrown away and quietly hand back a shorter clip
            // than the setting says - the reassuring direction, which is the one that must never
            // happen to evidence. It needs the buffer resized, not a value swapped.
            //
            // The other three are read when a clip opens, so they would apply to the next clip
            // rather than to one already running.
            ["defaults.preroll"] = SettingEffect.NeedsRestart,
            ["defaults.postroll"] = SettingEffect.NeedsRestart,
            ["defaults.mergewindow"] = SettingEffect.NeedsRestart,
            ["defaults.maxclipminutes"] = SettingEffect.NeedsRestart,

            // NOT-YET-LIVE. Read per frame in the continuous recorder's rotation test, so a
            // change would land at the next rotation.
            ["defaults.segmentminutes"] = SettingEffect.NeedsRestart,

            // Decides whether the substream tier is written at all, which is a pipeline rather
            // than a number.
            ["defaults.continuous"] = SettingEffect.NeedsRestart,

            // -- per camera -----------------------------------------------------------------

            // The per-camera twins of the site defaults above, and the same story: the pre-roll
            // is restart-only because of the buffer it sizes, and the rest are NOT-YET-LIVE.
            ["preroll"] = SettingEffect.NeedsRestart,
            ["postroll"] = SettingEffect.NeedsRestart,
            ["mergewindow"] = SettingEffect.NeedsRestart,
            ["maxclipminutes"] = SettingEffect.NeedsRestart,
            ["segmentminutes"] = SettingEffect.NeedsRestart,

            // LIVE, and the two that matter most: they are what somebody changes, looks at, and
            // changes again. A number compared against every frame's score, and a mask rasterised
            // from a list of rectangles. The mask is rebuilt only when the regions actually
            // differ, and the differencer is never reconstructed - it carries the reference frame,
            // the warm-up count and a half-made lighting decision between frames, so replacing it
            // would blind the camera at the exact moment somebody is watching to see whether the
            // change worked.
            ["motionthreshold"] = SettingEffect.Live,
            ["motionignore"] = SettingEffect.Live,

            // NOT-YET-LIVE, and the hardest of the candidates: it starts or stops a subprocess
            // rather than swapping a value, so it is a lifecycle change wearing a setting's
            // clothes. Worth doing after the cheap ones.
            ["aimode"] = SettingEffect.NeedsRestart,

            // NOT-YET-LIVE. Matched per event, against events already arriving, but reached
            // through the clip options record.
            ["objectclasses"] = SettingEffect.NeedsRestart,
            ["triggertopics"] = SettingEffect.NeedsRestart,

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
    /// Every key something in a running recorder really applies, composed from the holders that
    /// apply them.
    ///
    /// <para>The self-test asserts this is exactly the set <see cref="Keys"/> calls
    /// <see cref="SettingEffect.Live"/>, which is what stops a key being advertised as live while
    /// nothing applies it - a site told no restart was needed, and a setting that silently never
    /// took effect.</para>
    ///
    /// <para><b>The composition is here rather than in the test</b>, and that placement is the
    /// point: a holder left out of a union that lives in a test is a hole nobody sees until it
    /// matters, whereas the one edit that moves a key into <see cref="Keys"/> is made in this
    /// file, three lines from the list of who applies it. Adding a fourth holder without naming
    /// it here fails the moment its key is marked live.</para>
    /// </summary>
    public static IReadOnlySet<string> Applied =>
        new HashSet<string>(
            LiveSettings.Applies.Concat(LiveRetention.Applies), StringComparer.OrdinalIgnoreCase);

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

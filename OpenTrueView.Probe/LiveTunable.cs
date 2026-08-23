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

            // The pre-roll is genuinely restart-only, and is the trap this design missed first
            // time round. PreRollBuffer is constructed once with a window taken from it and
            // evicts anything older, so raising it under a running recorder would ask for frames
            // the buffer had already thrown away and hand back a shorter clip than the setting
            // says - quietly, in the reassuring direction, which is the one that must never
            // happen to evidence. It needs the buffer resized, not a value swapped.
            ["defaults.preroll"] = SettingEffect.NeedsRestart,

            // LIVE, and the three of them together decide when a clip stops being written. They
            // are latched when a clip opens and used for the whole of it, so a change lands on
            // the next clip and never moves the end of a file already being recorded. The reload
            // says exactly that rather than "in force now", because on a camera in the middle of
            // a ten-minute merge those are different claims.
            ["defaults.postroll"] = SettingEffect.Live,
            ["defaults.mergewindow"] = SettingEffect.Live,
            ["defaults.maxclipminutes"] = SettingEffect.Live,

            // LIVE, and latched when a segment opens for the same reason the clip timings are:
            // a file rotates on the length it began with, or its length is neither the old
            // setting nor the new one.
            ["defaults.segmentminutes"] = SettingEffect.Live,

            // Decides whether the substream tier is written at all, which is a pipeline rather
            // than a number.
            ["defaults.continuous"] = SettingEffect.NeedsRestart,

            // -- per camera -----------------------------------------------------------------

            // The per-camera twins of the site defaults above, and the same story throughout: the
            // pre-roll is restart-only because of the buffer it sizes, the other three are live
            // from the next clip. Both spellings have to move together - a camera's effective
            // value resolves camera override -> site default -> built-in, so a site that changed
            // only the default and was told to restart would be restarting for nothing, and one
            // told the opposite would be worse off still.
            ["preroll"] = SettingEffect.NeedsRestart,
            ["postroll"] = SettingEffect.Live,
            ["mergewindow"] = SettingEffect.Live,
            ["maxclipminutes"] = SettingEffect.Live,
            ["segmentminutes"] = SettingEffect.Live,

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

            // LIVE, and the only live keys that are not latched: they are matched per event, and
            // an event is over the instant it is judged, so there is no file whose rules could
            // change underneath it. They are also the only ones read off the event task rather
            // than the frame loop - see TriggerFilter for why that is safe.
            //
            // Per camera only. A topic set and a class list are what a camera says about itself,
            // discovered rather than chosen, so there is no site-wide spelling of either.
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
    /// When a live setting really takes effect, for the ones where that is not straight away.
    ///
    /// <para><b>Live and instant are not the same claim</b>, and until this existed both surfaces
    /// made the second one on the strength of the first: the settings page said "In force now" for
    /// a retention clock that will not be swept against for half an hour. That is the shape this
    /// whole feature exists to avoid, one step in - a site told a change had landed, watching
    /// nothing happen, and reasonably concluding the feature is broken. The recorder's own log has
    /// always said when; there was no way for anything else to.</para>
    ///
    /// <para>A key absent from here takes effect on the next frame, which is as near to now as an
    /// NVR has. The self-test asserts every key named here is one the table calls
    /// <see cref="SettingEffect.Live"/>, because a delay written against a setting that needs a
    /// restart is a sentence nobody will ever see and nobody will ever fix.</para>
    /// </summary>
    private static readonly IReadOnlyDictionary<string, string> Delays =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Half an hour at worst, and deliberately so: lowering a clock deletes everything
            // already past the new cutoff, so waking the sweep on a save would have a settings
            // form destroying evidence seconds after a click with no dry run in front of it.
            ["storage.retentiondays"] = "at the next retention sweep, within half an hour",
            ["storage.continuousretentiondays"] = "at the next retention sweep, within half an hour",
            ["storage.minfreegb"] = "at the next retention sweep, within half an hour",

            // A clip must not end under different rules than it began, so these are latched when
            // one opens. On a camera in the middle of a ten-minute merge that is a real wait.
            ["defaults.postroll"] = "from the next clip",
            ["defaults.mergewindow"] = "from the next clip",
            ["defaults.maxclipminutes"] = "from the next clip",
            ["postroll"] = "from the next clip",
            ["mergewindow"] = "from the next clip",
            ["maxclipminutes"] = "from the next clip",

            // Up to a whole segment on a quiet camera, which on the default is five minutes.
            ["defaults.segmentminutes"] = "from the next substream segment",
            ["segmentminutes"] = "from the next substream segment"
        };

    /// <summary>Every key that lands later than the next frame, for the self-test to check.</summary>
    public static IReadOnlyCollection<string> Delayed => Delays.Keys.ToList();

    /// <summary>
    /// When a change to <paramref name="key"/> is really acted on, or null for the next frame.
    /// </summary>
    public static string? LandsWhen(string key) => Delays.GetValueOrDefault(key);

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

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
    /// Live on some cameras and needs a restart on others, and <b>only the camera can say
    /// which</b>. Every other member of this enum is a property of the key; this one is a
    /// property of the key and the camera together, which is why it cannot be answered by
    /// <see cref="LiveTunable.Keys"/> alone.
    ///
    /// <para><c>aiMode</c> is the whole of it today and is the reason the member exists. Three of
    /// its four transitions are trivially live - gate on, gate off, and stopping a detector that
    /// is running. The fourth, starting one, needs frames, and frames come from the substream: on
    /// a camera whose substream is already open it is instant, and on one whose is not it means
    /// standing a substream recorder up, which is a restart. On this fleet every camera is in the
    /// first case and on somebody else's fleet they will not be.</para>
    ///
    /// <para><b>What must never happen is marking such a key <see cref="Live"/> and applying it
    /// where possible.</b> A site switching an event-only camera from off to gate would be told no
    /// restart was needed and the tier would silently never start - the exact failure this whole
    /// table exists to make impossible, arriving through the one key the table could not describe.
    /// So the answer is conditional and the condition is named, rather than the question being
    /// rounded to whichever answer is true more often.</para>
    ///
    /// <para><see cref="LiveTunable.EffectOf(string, CameraFacts?)"/> resolves it. With no camera
    /// to ask it resolves to <see cref="NeedsRestart"/>, which is the safe direction and the only
    /// one available.</para>
    /// </summary>
    PerCamera,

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
/// What a running recorder already has open for one camera - the facts a
/// <see cref="SettingEffect.PerCamera"/> answer needs, and deliberately nothing else.
///
/// <para><b>It is read off the heartbeat rather than off the config</b>, and that is the point of
/// it. The question is not "what is this camera configured to do" - the config is what has just
/// been changed - but "what is the process that is recording right now able to do without being
/// restarted". Only the recorder knows, and since 2026-08-22 it has been saying so.</para>
/// </summary>
/// <param name="CanClassify">
/// A detector could be started for this camera without restarting anything: its substream is
/// being pulled, and this site had a detector configured when the recorder built its plans.
///
/// <para><b>Not "one is running"</b> - a camera sitting on <c>aiMode off</c> with its substream
/// open answers true, which is exactly what a conditional live answer needs to know. Nor is it
/// the same as the substream being <i>kept</i>: pixel detection pulls it and throws it away, and
/// that is enough for a classifier to read.</para>
/// </param>
public readonly record struct CameraFacts(bool CanClassify)
{
    /// <summary>
    /// What the heartbeat says about one camera, or <c>null</c> when it says nothing - no
    /// heartbeat, no camera named, a camera the running recorder has no plan for, or a recorder
    /// too old to report the field.
    ///
    /// <para>Null is not "false with a shrug": callers turn it into
    /// <see cref="SettingEffect.NeedsRestart"/>, so a fact nobody can establish costs somebody a
    /// restart they may not have needed and never costs them a setting that silently never
    /// applied. Same direction as <see cref="HeartbeatCamera.Detecting"/> being nullable, for the
    /// same reason.</para>
    /// </summary>
    public static CameraFacts? Of(Heartbeat? beat, string? camera)
    {
        if (beat is null || string.IsNullOrWhiteSpace(camera)) return null;

        var row = beat.Cameras.FirstOrDefault(
            c => string.Equals(c.Camera, camera, StringComparison.OrdinalIgnoreCase));

        if (row is null) return null;

        return row.CanClassify is { } can ? new CameraFacts(can) : null;
    }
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
            // Nothing below is NOT-YET-LIVE any more, and that is worth saying plainly because
            // for two days most of it was. A key that is live in *kind* - a number consulted per
            // frame, per clip or per sweep - stayed NeedsRestart here until something actually
            // applied it, because saying Live would tell a site no restart was needed and leave
            // the setting silently never in force. Every one of those candidates has since been
            // wired up, and the last of them, aiMode, turned out not to have one answer at all.
            //
            // Applied, below, is the other half, and it is what kept that promise honest. It
            // lists what is really applied, and the self-test asserts the two sets are identical -
            // so moving a key into Live without wiring it fails, and wiring one without moving it
            // fails too. Restore that discipline before adding a key here, not after.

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

            // PER CAMERA, and the only key in this table whose answer is not the same on every
            // camera - see SettingEffect.PerCamera for why, and Conditions below for the fact it
            // turns on. It was called "a lifecycle change wearing a setting's clothes", which was
            // right and not specific enough: read per transition it comes apart into three that
            // are trivially live and one that needs the substream already open.
            ["aimode"] = SettingEffect.PerCamera,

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
            ["clockreadonly"] = SettingEffect.NotTheRecorder,

            // Live listening is served by the web app off the camera's own stream while somebody
            // is listening, so the recorder never reads it and a restart would change nothing.
            // Deliberately NOT beside recordAudio, which needs one: that one decides whether a
            // second RTP track is set up on a session the recorder opened at start-up, and this
            // one decides whether a listener may open a session of their own.
            ["listenaudio"] = SettingEffect.NotTheRecorder,

            // Talkback likewise: the web app opens a session of its own to the camera's
            // backchannel while somebody is holding the button, and the recorder is not involved
            // in it at any point.
            ["talkaudio"] = SettingEffect.NotTheRecorder,

            // Movement likewise, and for the same reason one step further out: the recorder reads
            // a stream, and where the camera is pointing while it does is not something the
            // recorder has an opinion about. Restarting it would change nothing at all.
            ["ptzcontrol"] = SettingEffect.NotTheRecorder,

            // And how hard a move pushes, for the same reason: it is read when somebody presses an
            // arrow, by the web app or by the console, and the recorder is not in that path at any
            // point. Nothing is latched anywhere, so the next press after a save is the first press
            // that uses it.
            ["ptzpower"] = SettingEffect.NotTheRecorder
        };

    /// <summary>
    /// Every key something in a running recorder really applies, composed from the holders that
    /// apply them.
    ///
    /// <para>The self-test asserts this is exactly the set <see cref="Keys"/> calls
    /// <see cref="SettingEffect.Live"/> or <see cref="SettingEffect.PerCamera"/>, which is what
    /// stops a key being advertised as live while nothing applies it - a site told no restart was
    /// needed, and a setting that silently never took effect. A conditional key belongs in this
    /// set because something does apply it; what varies is the camera, not whether anything is
    /// wired up.</para>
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
    /// What has to be true of a camera before a <see cref="SettingEffect.PerCamera"/> key is live
    /// on it, and what to say when it is not.
    ///
    /// <para>The condition and its explanation are one entry on purpose. A conditional answer that
    /// could say "restart needed" without saying why would be the worst version of this: on
    /// thirteen cameras of this fleet the same edit is instant, so somebody meeting the fourteenth
    /// would reasonably conclude the feature had broken rather than that the camera is
    /// different.</para>
    /// </summary>
    /// <param name="Live">Whether the key is live on a camera in this state.</param>
    /// <param name="WhyNot">
    /// A clause completing "... needs the recorder restarted, because ___", written to be read at
    /// a console and in a browser alike - the same split <see cref="LiveNotice"/> makes between a
    /// judgement and its remedy.
    /// </param>
    public sealed record Condition(Func<CameraFacts, bool> Live, string WhyNot);

    private static readonly IReadOnlyDictionary<string, Condition> Conditions =
        new Dictionary<string, Condition>(StringComparer.OrdinalIgnoreCase)
        {
            // The object tier reads the substream, at its own rate, alongside whatever else is
            // reading it. Switching it off, or from observe to gate and back, needs nothing this
            // camera has not already got. Switching it on needs frames, and a camera whose
            // substream nothing is pulling has none to give - so starting one means standing a
            // substream recorder up, which is a restart however the setting is spelled.
            ["aimode"] = new(
                f => f.CanClassify,
                // Reads after "... because", at a console and in a browser alike, and after "on
                // this camera" in both - hence "its" rather than "this camera's", which said it
                // twice in one sentence.
                "nothing is reading its substream, so there is no picture for a detector to " +
                "classify")
        };

    /// <summary>Every key whose answer depends on the camera, for the self-test to check.</summary>
    public static IReadOnlyCollection<string> Conditional => Conditions.Keys.ToList();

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

    /// <summary>
    /// What changing <paramref name="key"/> does to a running recorder <i>on this camera</i>.
    ///
    /// <para>Identical to <see cref="EffectOf(string)"/> for every key but the conditional ones,
    /// which resolve here to <see cref="SettingEffect.Live"/> or
    /// <see cref="SettingEffect.NeedsRestart"/> and never come back out as
    /// <see cref="SettingEffect.PerCamera"/> - a caller that has asked about a camera has been
    /// given an answer, not another question. A null <paramref name="camera"/> - a site-wide save,
    /// a recorder that has no plan for it, one too old to say - resolves to
    /// <see cref="SettingEffect.NeedsRestart"/>.</para>
    /// </summary>
    public static SettingEffect EffectOf(string key, CameraFacts? camera)
    {
        var effect = EffectOf(key);

        if (effect != SettingEffect.PerCamera) return effect;

        return camera is { } facts && Conditions.TryGetValue(key, out var condition)
               && condition.Live(facts)
            ? SettingEffect.Live
            : SettingEffect.NeedsRestart;
    }

    /// <summary>
    /// Why a conditional key is not live on this camera, or null when the question does not
    /// arise - the key is live here, or it needs a restart everywhere and the ordinary sentence
    /// already covers it.
    /// </summary>
    public static string? WhyNotLive(string key, CameraFacts? camera) =>
        EffectOf(key) == SettingEffect.PerCamera
        && EffectOf(key, camera) != SettingEffect.Live
        && Conditions.TryGetValue(key, out var condition)
            ? condition.WhyNot
            : null;

    /// <summary>Whether a running recorder can be told about this without being restarted.</summary>
    public static bool IsLive(string key) => EffectOf(key) == SettingEffect.Live;

    /// <summary>The same question about one camera. See <see cref="EffectOf(string, CameraFacts?)"/>.</summary>
    public static bool IsLive(string key, CameraFacts? camera) =>
        EffectOf(key, camera) == SettingEffect.Live;
}

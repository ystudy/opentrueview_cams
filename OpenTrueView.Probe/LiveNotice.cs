namespace OpenTrueView.Probe;

/// <summary>
/// What to say to somebody who has just saved a setting, given what they changed and what is
/// running - and nothing about how to say it.
///
/// <para><b>Why the judgement is here and the wording is not.</b> The same question is asked by
/// <c>config set</c> at a console and by the settings page in a browser, and until this existed
/// only the console could answer it: the page had a single boolean, <c>staleRecorder</c>, so it
/// warned about a restart for every recording setting - including the detection zone, which is
/// instant. That is the third surface of the drift <see cref="LiveTunable"/> exists to prevent,
/// and one table is no use if only two of the three read it. The remedies differ (the console
/// says "restart it", the page links to the machine panel), which is the same split
/// <c>Autostart.Blockers</c> already makes between a judgement and its remedy.</para>
///
/// <para><b>Unsure counts as not running</b>, throughout. No heartbeat, a stale one, or a file
/// that will not parse all mean silence - sending somebody to interrupt recording for no reason
/// is the worse mistake on an NVR, and it is the same direction <c>RecorderState</c> already
/// takes.</para>
/// </summary>
/// <param name="Pid">The running recorder, so a message can name it.</param>
/// <param name="PickedUp">
/// Live keys the running recorder is being asked to adopt. Non-empty only when the recorder is
/// one that can be told - an older build ignores the request entirely.
/// </param>
/// <param name="NeedRestart">Changed keys that will not be in force until it is restarted.</param>
/// <param name="OlderRecorder">
/// Live keys changed, and the recorder that is running cannot be told about them. They are in
/// <see cref="NeedRestart"/> as well, because from the site's point of view that is what they
/// are - this flag only exists so the message can say why.
/// </param>
/// <param name="Lands">
/// When the picked-up keys are really acted on, where that is later than the next frame - the
/// phrases <see cref="LiveTunable.LandsWhen"/> gives, deduplicated because several keys of one
/// save usually share one.
///
/// <para>Empty means every one of them is in force now, which is what makes it safe for a surface
/// to say so. It was not safe before: both surfaces said "in force now" about a retention clock
/// that will not be swept against for half an hour, and would have said it about a clip timing
/// that lands whenever the current clip closes.</para>
/// </param>
/// <param name="RestartWhy">
/// Why a key that is live on most cameras is not live on <i>this</i> one - the fourth shape of
/// answer, and the one <c>aiMode</c> needed.
///
/// <para>Empty is the ordinary case. When it is not, saying only "it needs a restart" would be
/// true and misleading: the same edit on the camera beside it is instant, so somebody meeting the
/// exception would reasonably conclude the feature had broken rather than that the camera is
/// different. The phrases come from <see cref="LiveTunable.WhyNotLive"/>, so both surfaces give
/// the same reason.</para>
/// </param>
public sealed record LiveNotice(
    int Pid,
    IReadOnlyList<string> PickedUp,
    IReadOnlyList<string> NeedRestart,
    bool OlderRecorder,
    IReadOnlyList<string> Lands,
    IReadOnlyList<string> RestartWhy)
{
    /// <summary>Nothing worth saying: no recorder, or nothing it reads was touched.</summary>
    public static readonly LiveNotice Nothing = new(0, [], [], false, [], []);

    public bool Silent => PickedUp.Count == 0 && NeedRestart.Count == 0;

    /// <summary>Whether the caller should drop a <c>recorder.reload</c> beside the config.</summary>
    public bool ShouldReload => PickedUp.Count > 0;

    /// <summary>
    /// Aliased to the one definition rather than restated: a comment claiming sameness is not
    /// the same as sameness, and this was a fresh constant under exactly such a comment.
    /// </summary>
    public static readonly TimeSpan Stale = RecorderHeartbeat.Stale;

    /// <summary>
    /// Judges one save. Pure: it neither reads the heartbeat nor asks for a reload, so the
    /// self-test can drive every combination without a running recorder and the caller keeps the
    /// one side effect where it can be seen.
    /// </summary>
    /// <param name="changed">
    /// The keys this save moved, spelled as <c>config set</c> spells them. A key
    /// <see cref="LiveTunable"/> does not know rounds to needing a restart, which is what makes
    /// this safe to hand a field nobody has classified.
    /// </param>
    /// <param name="camera">
    /// The camera whose settings these are, or null for a site-wide save.
    ///
    /// <para>It exists for the one key whose answer is not the same on every camera. Both call
    /// sites already have it - <c>config set</c> is given a camera to set, and the settings POST
    /// is addressed to one - so threading it here costs nothing and is the difference between
    /// answering <c>aiMode</c> honestly and rounding it to whichever answer is true more often.
    /// Null resolves conditional keys to needing a restart, which is the safe direction.</para>
    /// </param>
    public static LiveNotice For(
        IEnumerable<string> changed, Heartbeat? beat, DateTimeOffset now, string? camera = null)
    {
        // Anything a running recorder does not read is dropped before the heartbeat is even
        // consulted. This is the branch that stops renaming a camera advising somebody to restart
        // the recorder that records their property.
        var keys = changed.Where(k => LiveTunable.EffectOf(k) != SettingEffect.NotTheRecorder).ToList();
        if (keys.Count == 0) return Nothing;

        if (beat is null || beat.Age(now) >= Stale) return Nothing;

        // What this recorder has open for this camera, which is what a conditional key turns on.
        // Read off the heartbeat rather than off the config, because the config is the thing that
        // has just been edited.
        var facts = CameraFacts.Of(beat, camera);

        var live = keys.Where(k => LiveTunable.IsLive(k, facts)).ToList();
        var restart = keys.Where(k => !LiveTunable.IsLive(k, facts)).ToList();

        // An older recorder ignores recorder.reload entirely, so its live keys are restart keys -
        // and saying they had been picked up, on the strength of the build doing the telling
        // rather than the build doing the recording, would be a confident lie about a running NVR.
        if (live.Count > 0 && !beat.LiveTunables)
            return new LiveNotice(beat.Pid, [], [.. live, .. restart], true, [], []);

        var lands = live.Select(LiveTunable.LandsWhen)
                        .OfType<string>()
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

        // Only for the keys that really fell to a restart on this camera, so the sentence never
        // appears beside a key that needs one everywhere - there the ordinary wording is the whole
        // answer and a "because" would invite somebody to go looking for a camera to fix.
        var why = restart.Select(k => LiveTunable.WhyNotLive(k, facts))
                         .OfType<string>()
                         .Distinct(StringComparer.OrdinalIgnoreCase)
                         .ToList();

        return new LiveNotice(beat.Pid, live, restart, false, lands, why);
    }
}

/// <summary>
/// What to say to somebody who has just <b>removed</b> a camera, given what is running.
///
/// <para><b>It is a different sentence from <see cref="LiveNotice"/>, not a case of it</b>, and
/// that is why it is its own type. Everything <c>LiveNotice</c> answers is a question about keys -
/// which of them the running recorder has been asked to adopt, which of them wait for a restart.
/// A removal has no keys. And the direction is reversed: every message on that side says a change
/// is <i>not yet</i> in force, and this one says the camera <i>still is</i>.</para>
///
/// <para><b>What it is warning about is a fault with two halves, each of which is already
/// documented on its own and neither of which mentions the other.</b> The reload deliberately
/// skips a plan whose camera has gone - adding and removing cameras needs a restart, and
/// half-applying that would be the worst of both - so the recorder goes on pulling the stream and
/// writing clips into that camera's folder. Meanwhile <c>Retention</c> will only sweep a directory
/// whose camera is <b>configured</b>, which is the right call taken by itself and is what stops a
/// tidied list deleting evidence. Put together they compound: the tree keeps growing and nothing
/// will ever expire it, on a volume the drill says fills on day 15.</para>
///
/// <para>It also corrects the remedy both surfaces were giving. "Delete the folder by hand" is
/// good advice <i>after</i> a restart and cannot fully succeed before one - the recorder holds the
/// clip it is writing open, so the delete fails on exactly the newest file.</para>
///
/// <para><b>Unsure counts as not running</b>, the same as everywhere else here: no heartbeat, a
/// stale one, or a recorder with no plan for that camera all mean silence.</para>
/// </summary>
/// <param name="StillRecording">
/// A live recorder still has this camera open. Explicit rather than inferred from
/// <paramref name="Pid"/>, so nothing has to know that zero is not a pid.
/// </param>
/// <param name="Pid">The recorder, so a message can name it.</param>
/// <param name="Clips">It is still cutting motion clips into that folder.</param>
/// <param name="KeepingSubstream">It is still writing substream segments there too.</param>
public sealed record RemovalNotice(bool StillRecording, int Pid, bool Clips, bool KeepingSubstream)
{
    /// <summary>Nothing worth saying: no recorder, or none that knows this camera.</summary>
    public static readonly RemovalNotice Nothing = new(false, 0, false, false);

    /// <summary>Which tiers are still being written, for a message that names them.</summary>
    public IReadOnlyList<string> Writing =>
        (Clips, KeepingSubstream) switch
        {
            (true, true) => ["motion clips", "substream segments"],
            (true, false) => ["motion clips"],
            (false, true) => ["substream segments"],
            _ => []
        };

    /// <summary>
    /// Judges one removal. Pure, like <see cref="LiveNotice.For"/>, so the self-test can drive
    /// every combination without a running recorder.
    /// </summary>
    public static RemovalNotice For(string camera, Heartbeat? beat, DateTimeOffset now)
    {
        if (beat is null || beat.Age(now) >= LiveNotice.Stale) return Nothing;

        var row = beat.Cameras.FirstOrDefault(
            c => string.Equals(c.Camera, camera, StringComparison.OrdinalIgnoreCase));

        if (row is null) return Nothing;

        return new RemovalNotice(true, beat.Pid, row.Clips, row.KeepingSubstream);
    }
}

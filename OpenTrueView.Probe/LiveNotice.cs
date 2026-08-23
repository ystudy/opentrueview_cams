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
public sealed record LiveNotice(
    int Pid,
    IReadOnlyList<string> PickedUp,
    IReadOnlyList<string> NeedRestart,
    bool OlderRecorder,
    IReadOnlyList<string> Lands)
{
    /// <summary>Nothing worth saying: no recorder, or nothing it reads was touched.</summary>
    public static readonly LiveNotice Nothing = new(0, [], [], false, []);

    public bool Silent => PickedUp.Count == 0 && NeedRestart.Count == 0;

    /// <summary>Whether the caller should drop a <c>recorder.reload</c> beside the config.</summary>
    public bool ShouldReload => PickedUp.Count > 0;

    /// <summary>The same sixty seconds everything else treats as stale.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromSeconds(60);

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
    public static LiveNotice For(IEnumerable<string> changed, Heartbeat? beat, DateTimeOffset now)
    {
        // Anything a running recorder does not read is dropped before the heartbeat is even
        // consulted. This is the branch that stops renaming a camera advising somebody to restart
        // the recorder that records their property.
        var keys = changed.Where(k => LiveTunable.EffectOf(k) != SettingEffect.NotTheRecorder).ToList();
        if (keys.Count == 0) return Nothing;

        if (beat is null || beat.Age(now) >= Stale) return Nothing;

        var live = keys.Where(LiveTunable.IsLive).ToList();
        var restart = keys.Where(k => !LiveTunable.IsLive(k)).ToList();

        // An older recorder ignores recorder.reload entirely, so its live keys are restart keys -
        // and saying they had been picked up, on the strength of the build doing the telling
        // rather than the build doing the recording, would be a confident lie about a running NVR.
        if (live.Count > 0 && !beat.LiveTunables)
            return new LiveNotice(beat.Pid, [], [.. live, .. restart], true, []);

        var lands = live.Select(LiveTunable.LandsWhen)
                        .OfType<string>()
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .ToList();

        return new LiveNotice(beat.Pid, live, restart, false, lands);
    }
}

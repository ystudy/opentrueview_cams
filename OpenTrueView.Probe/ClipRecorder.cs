namespace OpenTrueView.Probe;

/// <summary>
/// The clip timings a clip is opened under, and the only part of <see cref="ClipOptions"/> a
/// running recorder can be told about.
///
/// <para><b>Why these three travel on their own</b>, rather than the holder keeping a whole
/// <see cref="ClipOptions"/> and merging into it the way <see cref="LiveSettings.Apply"/> merges
/// a <see cref="PixelMotionOptions"/>. The record the recorder is using is not the record the
/// config computes: <c>SuperviseClipsAsync</c> bolts <see cref="ClipOptions.DirectoryFor"/> and
/// <see cref="ClipOptions.Subject"/> onto it, per recorder, and recorders are replaced on every
/// reconnect - so a holder built at plan time has nothing to merge into and a holder built at
/// recorder time would be thrown away with it. Carrying only the live fields makes "nothing but
/// live settings is applied" true by construction rather than by a merge somebody has to keep
/// correct: there is nothing else in here to apply.
/// </para>
///
/// <para><b>Not the pre-roll</b>, which is the one clip timing that cannot be live at all.
/// <see cref="PreRollBuffer"/> is constructed once with a window taken from it and evicts
/// anything older, so raising it under a running recorder would ask for frames the buffer had
/// already thrown away and hand back a shorter clip than the setting says - quietly, in the
/// reassuring direction, which is the one that must never happen to evidence.</para>
/// </summary>
/// <param name="PostRoll">How long to keep recording after the last motion event.</param>
/// <param name="MergeWindow">Extra grace on top of it during which the file stays open.</param>
/// <param name="MaxClipLength">The cap that stops a stuck sensor filling the disk.</param>
public sealed record ClipTimings(TimeSpan PostRoll, TimeSpan MergeWindow, TimeSpan MaxClipLength);

/// <summary>
/// Which of a camera's own notifications count as motion, and what it has to say it saw - the
/// second live part of <see cref="ClipOptions"/>, and the one that is <b>not</b> latched.
///
/// <para><b>Read per event rather than per clip, which is the honest reading of what these do.</b>
/// The clip timings decide when a file stops being written, so they are fixed when it opens; these
/// decide whether a notification is a trigger at all, and a notification is over the instant it is
/// judged. There is nothing whose rules could change underneath it.</para>
///
/// <para><b>They are also the first live setting read off the event task rather than the frame
/// loop</b>, so "all clip state is mutated only on the frame loop" stops being the whole story and
/// is worth saying rather than leaving to be noticed. It is safe for a narrower reason than that
/// rule: this is one immutable record read in a single assignment and never written here, so an
/// event sees the old set or the new one and never a mixture. Nothing about a clip is touched -
/// the event task still does nothing but record that motion happened.</para>
/// </summary>
/// <param name="ObjectClasses">
/// If set, only events whose camera-reported class matches trigger a clip. A pre-filter, not the
/// final word - on this fleet one camera of fourteen classifies anything.
/// </param>
/// <param name="TriggerTopics">
/// Overrides which ONVIF topics count. Null uses <see cref="EventTopics"/>'s built-in
/// classification, which is what almost every install wants.
/// </param>
public sealed record TriggerFilter(string[]? ObjectClasses, string[]? TriggerTopics);

public sealed record ClipOptions
{
    /// <summary>
    /// Record the camera's audio track as well. Off unless a site has opted this camera in -
    /// see <see cref="OpenTrueViewConfig.AudioEnabledFor"/> for why this is per camera and has no
    /// site-wide default.
    /// </summary>
    public bool RecordAudio { get; init; }

    /// <summary>How far back from the trigger a clip should reach.</summary>
    public TimeSpan PreRoll { get; init; } = TimeSpan.FromSeconds(RecordingDefaults.PreRollSeconds);

    /// <summary>How long to keep recording after the last motion event.</summary>
    public TimeSpan PostRoll { get; init; } = TimeSpan.FromSeconds(RecordingDefaults.PostRollSeconds);

    /// <summary>
    /// Extra grace on top of the post-roll during which the file stays open. Motion that
    /// resumes inside this window continues the same clip instead of starting a new one.
    /// Without it, one person pacing a lot produces twenty-odd useless clips.
    /// </summary>
    public TimeSpan MergeWindow { get; init; } = TimeSpan.FromSeconds(RecordingDefaults.MergeWindowSeconds);

    /// <summary>
    /// If set, only events whose camera-reported object class matches will trigger a clip.
    /// A pre-filter, not the final word - the fleet's classification is wildly inconsistent
    /// (one camera does person/vehicle, five do face, four report nothing at all).
    /// </summary>
    public string[]? ObjectClasses { get; init; }

    /// <summary>
    /// Overrides which ONVIF topics count as a trigger. Null uses <see cref="EventTopics"/>'s
    /// built-in classification, which is what almost every install wants.
    /// </summary>
    public string[]? TriggerTopics { get; init; }

    public string OutputDirectory { get; init; } = ".";

    /// <summary>
    /// Resolves the directory for a clip from the moment it starts, so a recorder left running
    /// for weeks files Tuesday's clips under Tuesday. Fixing the directory at construction
    /// instead would quietly pile a month of footage into whichever day the service happened to
    /// start, and retention-by-directory would then have nothing to work with.
    /// </summary>
    public Func<DateTimeOffset, string>? DirectoryFor { get; init; }

    public string ResolveDirectory(DateTimeOffset clipStart)
    {
        var dir = DirectoryFor?.Invoke(clipStart) ?? OutputDirectory;
        Directory.CreateDirectory(dir);
        return dir;
    }

    /// <summary>Guards against a stuck sensor recording until the disk fills.</summary>
    public TimeSpan MaxClipLength { get; init; } = TimeSpan.FromMinutes(RecordingDefaults.MaxClipMinutes);

    /// <summary>
    /// The three timings a running recorder can be told about, on their own. See
    /// <see cref="ClipTimings"/> for why they travel apart from the rest of this record.
    /// </summary>
    public ClipTimings Timings => new(PostRoll, MergeWindow, MaxClipLength);

    /// <summary>
    /// The event-matching half a running recorder can be told about. See
    /// <see cref="TriggerFilter"/> for why it is read per event and not latched.
    /// </summary>
    public TriggerFilter Triggers => new(ObjectClasses, TriggerTopics);

    /// <summary>
    /// What the outside classifier makes of the scene right now, if this site has one and this
    /// camera is using it. Null is the ordinary case and means the tier is off here.
    ///
    /// <para>Consulted on <b>every</b> trigger, whichever source noticed the motion - the
    /// camera's own detector and ours reach the same place by design, and a palm tree fools both
    /// of them equally. Whether the answer is acted on is <see cref="GateOnSubject"/>: the
    /// observation and the policy are separate on purpose, because 'observe' wants the first
    /// without the second.</para>
    /// </summary>
    public Func<GateDecision>? Subject { get; init; }

    /// <summary>
    /// Whether a trigger with no subject behind it is dropped rather than merely noted.
    ///
    /// <para><b>The only setting in OpenTrueView that can stop a clip being recorded</b>, which is why
    /// it is off unless a site set it per camera, and why <see cref="GateDecision.Record"/> is
    /// true for every verdict except one. A classifier that has crashed or has not answered yet
    /// suppresses nothing.</para>
    ///
    /// <para><b>The value the run started with.</b> A recorder given a <see cref="LiveSettings"/>
    /// reads <see cref="LiveSettings.Ai"/> per trigger instead, so a gate can be backed out
    /// without a restart - which matters more here than for any other live setting, because this
    /// is the only one that can stop a clip being recorded and needing a restart to undo one
    /// would be exactly the wrong way round.</para>
    /// </summary>
    public bool GateOnSubject { get; init; }
}

public sealed record ClipResult(string Path, DateTimeOffset Started, int Frames, int Fragments, long Bytes, string? Trigger)
{
    public TimeSpan Length { get; init; }

    /// <summary>
    /// How far into the clip the trigger fired - the pre-roll, in other words, as it actually
    /// came out rather than as it was asked for. It is the one moment in the clip known to be
    /// worth looking at, so it is where the thumbnail is taken from and what the archive scrubs
    /// to. Snapping to a keyframe means it is never exactly the configured pre-roll.
    /// </summary>
    public TimeSpan TriggerAt { get; init; }

    public int Width { get; init; }
    public int Height { get; init; }
    public string? Codec { get; init; }

    /// <summary>
    /// What the outside classifier saw when this clip was triggered, e.g. <c>person 0.91</c>.
    /// Null when no classifier was running on this camera, which is the ordinary case.
    ///
    /// <para>Recorded whether or not it was acted on, which is the whole value of 'observe': a
    /// week of these says whether the classifier is worth gating on, without a single clip having
    /// been lost to finding out.</para>
    /// </summary>
    public string? Subject { get; init; }
}

/// <summary>
/// Joins the two halves of the recorder: ONVIF motion events on one side, a live RTSP stream
/// feeding <see cref="PreRollBuffer"/> on the other, producing motion-triggered fMP4 clips
/// that begin *before* the trigger fired.
///
/// The event pump and the frame pump run as separate tasks, but all clip state is mutated
/// only on the frame loop. The event task does nothing but record that motion happened; the
/// frame loop decides what that means. That keeps the pre-roll extraction free of races with
/// frames still arriving.
/// </summary>
/// <param name="options">
/// What this recorder starts with, and everything about it that cannot change under a running
/// recorder - the pre-roll that sized the buffer, the audio track, where the files go.
/// </param>
/// <param name="live">
/// The settings this camera may be told about while it is running, or null for a caller that
/// has none - <c>watch</c>, and the self-test. See <see cref="LiveSettings"/>.
/// </param>
public sealed class ClipRecorder(
    Uri rtspUrl,
    string? eventsUrl,
    string user,
    string pass,
    ClipOptions options,
    LiveSettings? live = null)
{
    private readonly object _gate = new();
    private DateTimeOffset? _pendingTrigger;
    private DateTimeOffset _lastMotion;
    private string? _pendingClass;

    /// <summary>
    /// What noticed the motion - the camera's own topic, or the detector that stood in for it.
    /// Recorded alongside the object class because on this fleet the class is almost always null:
    /// one camera of fourteen classifies. Knowing a clip came from pixel detection rather than
    /// from the camera is the difference between reading the archive and guessing at it, and it
    /// matters more now that the trigger audit can switch a camera over on its own.
    /// </summary>
    private string? _pendingSource;

    /// <summary>What the classifier saw when this clip was triggered, if one is running here.</summary>
    private string? _pendingSubject;

    /// <summary>Triggers the object gate dropped. Reported, never silent.</summary>
    public int GateSuppressed { get; private set; }

    /// <summary>Triggers where the classifier could not be asked, so the gate opened anyway.</summary>
    public int GateUnknown { get; private set; }

    /// <summary>
    /// Asks the classifier about this trigger, if there is one, and says whether to go on.
    ///
    /// <para>Called from both trigger paths - the camera's own detector and ours - because they
    /// are the same question. A camera-side detector firing on a palm in the wind is exactly the
    /// thing this is for, and gating only our own triggers would leave half the fleet ungated for
    /// no reason anybody could later reconstruct.</para>
    ///
    /// <para>Returns the subject when it saw one, whether or not gating is switched on. That is
    /// the whole of 'observe': the classifier's opinion reaches the sidecar and changes nothing,
    /// so a week of clips says whether to believe it without a clip having been lost to finding
    /// out.</para>
    /// </summary>
    private bool PassesGate(DateTimeOffset now, out string? subject)
    {
        subject = null;

        if (options.Subject is not { } ask) return true;

        // The live half, read here rather than latched: this decides whether a trigger becomes a
        // clip, and that is over the instant it is decided, so there is no file whose rules could
        // change underneath it. Falls back to what the run started with for a recorder given no
        // holder - `watch`, and the self-test.
        var tier = live?.Ai;

        // Off means off. The window is still here and still has the last thing the detector said,
        // and a stale sighting three seconds old must not put a subject into a sidecar on a camera
        // the site has just switched the tier off for.
        if (tier is { Running: false }) return true;

        GateDecision decision;

        try
        {
            decision = ask();
        }
        catch (Exception ex)
        {
            // A classifier that throws must not stop this camera recording. Same direction as
            // every other judgement here: the gate opens when it cannot be asked.
            Log?.Invoke($"ai: could not ask the detector, so this is being recorded anyway ({ex.Message})");
            GateUnknown++;
            return true;
        }

        if (decision.Verdict == GateVerdict.Subject) subject = decision.Reason;
        if (decision.Verdict == GateVerdict.Unknown) GateUnknown++;

        if (!(tier?.Gate ?? options.GateOnSubject) || decision.Record) return true;

        GateSuppressed++;

        // Once every ten seconds, like the external-motion log above and for the same reason:
        // this fires several times a second while something is moving. But it is logged at all,
        // deliberately - a gate that dropped clips silently would be indistinguishable from a
        // camera that had stopped seeing anything.
        if (_lastGateLog is null || now - _lastGateLog > TimeSpan.FromSeconds(10))
        {
            Log?.Invoke($"ai: not recording - {decision.Reason}");
            _lastGateLog = now;
        }

        return false;
    }

    private DateTimeOffset? _lastGateLog;

    public List<ClipResult> Clips { get; } = [];
    public int EventsSeen { get; private set; }
    public int EventsIgnored { get; private set; }

    /// <summary>
    /// Events from the camera's <i>own</i> detector that were acted on - not the total, which
    /// also counts external motion, ignored topics and replayed state. This is the only number
    /// that answers "does this camera's detector actually work", so it is counted separately
    /// rather than inferred from the others.
    /// </summary>
    public int OnvifTriggers { get; private set; }

    /// <summary>Property snapshots replayed on every subscribe; never a trigger.</summary>
    public int InitialStateEvents { get; private set; }

    /// <summary>Topics seen but not classified as motion, with how often each arrived.</summary>
    public Dictionary<string, int> NonTriggerTopics { get; } = [];

    /// <summary>How many times the ONVIF subscription had to be re-established.</summary>
    public int EventPumpRestarts { get; private set; }

    public event Action<string>? Log;

    /// <summary>
    /// Raised when the camera's own detector produces a trigger. The seam <see cref="TriggerAudit"/>
    /// listens on: a recorder is replaced on every restart, so the audit cannot simply read a
    /// counter off one instance and expect it to survive the night.
    /// </summary>
    public event Action? OnvifTriggered;

    /// <summary>
    /// Raised when the camera's event service completes a poll. Not when it accepts a
    /// subscription: `.17` accepts every subscription and answers no poll, and telling those two
    /// apart is the difference between blaming a camera's detector and blaming its event service.
    /// </summary>
    public event Action? EventServiceAnswered;

    /// <summary>
    /// Raised the moment a clip opens and the moment it closes, so the recorder can say so at
    /// once instead of on its next ten-second heartbeat - which is what lets the live wall show
    /// REC while the clip is being cut rather than after it is over. Best effort: a listener that
    /// throws is swallowed here, because this runs on the frame loop.
    /// </summary>
    public event Action<ClipResult>? ClipOpened;

    /// <inheritdoc cref="ClipOpened"/>
    public event Action<ClipResult>? ClipClosed;

    public async Task RunAsync(TimeSpan duration, CancellationToken ct = default)
    {
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);

        // TimeSpan.MaxValue means "until cancelled", which is how the service runs. CancelAfter
        // cannot express that - anything past int.MaxValue milliseconds throws - so an unbounded
        // run installs no timer at all and relies on the caller's token.
        if (duration > TimeSpan.Zero && duration.TotalMilliseconds < int.MaxValue)
            life.CancelAfter(duration);

        // A camera with no event service is not an error any more: the four Reolinks publish
        // nothing at all, and their triggers arrive through ExternalMotion from the pixel
        // detector instead.
        var events = eventsUrl is null ? Task.CompletedTask : PumpEventsAsync(life.Token);
        var frames = PumpFramesAsync(life.Token);

        try { await Task.WhenAll(events, frames); }
        catch (OperationCanceledException) { /* the run ended */ }
    }

    // ------------------------------------------------------------------ events

    /// <summary>
    /// Long-polls the camera for events, re-subscribing when the subscription dies.
    ///
    /// It *will* die. `.17` answered `ter:BlockedThreadUpperLimit` about a minute in, which is
    /// the camera refusing to hold any more long-polls - typically because an earlier session
    /// was not torn down cleanly. A recorder whose event pump quits silently goes on streaming
    /// and never records anything again, so failure here has to be recoverable, not fatal.
    /// </summary>
    private async Task PumpEventsAsync(CancellationToken ct)
    {
        // Backoff grows on repeated failure and is reset only by a *successful pull*. Resetting
        // it when SubscribeAsync succeeds looks equivalent and is not: on `.17` the subscribe
        // succeeds and the pull is what fails, so that version never backed off at all. It
        // re-subscribed 28 times in 3 minutes and caught 9 events, where a single subscription
        // left alone had caught 56. Hammering a camera that is out of threads keeps it out of
        // threads.
        var backoff = TimeSpan.FromSeconds(5);

        while (!ct.IsCancellationRequested)
        {
            // Non-null by construction: RunAsync only starts this pump when eventsUrl is set.
            var monitor = new EventMonitor(eventsUrl!, user, pass);
            var subscribed = false;

            try
            {
                // A shorter termination time means an abandoned subscription expires sooner,
                // which is what frees the thread this camera is short of.
                await monitor.SubscribeAsync(TimeSpan.FromSeconds(60), ct);
                subscribed = true;
                Log?.Invoke("events: subscribed");

                var nextRenew = DateTimeOffset.UtcNow.AddSeconds(30);

                while (!ct.IsCancellationRequested)
                {
                    if (DateTimeOffset.UtcNow >= nextRenew)
                    {
                        await monitor.RenewAsync(TimeSpan.FromSeconds(60), ct);
                        nextRenew = DateTimeOffset.UtcNow.AddSeconds(30);
                    }

                    foreach (var e in await monitor.PullAsync(TimeSpan.FromSeconds(10), 50, ct))
                        Consider(e);

                    backoff = TimeSpan.FromSeconds(5);   // the subscription is genuinely working

                    // Same evidence, told to the audit: a completed poll is proof the camera was
                    // in a position to report motion, which is what separates "its detector is
                    // decorative" from "we never got to ask it".
                    EventServiceAnswered?.Invoke();
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                EventPumpRestarts++;
                Log?.Invoke($"events: {ex.Message.Trim()} - retrying in {backoff.TotalSeconds:0}s");
            }

            if (subscribed)
                try { await monitor.UnsubscribeAsync(CancellationToken.None); } catch { }

            if (ct.IsCancellationRequested) return;

            try { await Task.Delay(backoff, ct); }
            catch (OperationCanceledException) { return; }

            backoff = TimeSpan.FromSeconds(Math.Min(60, backoff.TotalSeconds * 2));
        }
    }



    /// <summary>
    /// Reports motion detected somewhere other than the camera's own event service - today the
    /// pixel detector running on the substream.
    ///
    /// It joins the same path an ONVIF event takes, deliberately: pre-roll, post-roll and the
    /// merge window all behave identically whatever noticed the motion, so a camera that has no
    /// detector of its own produces clips indistinguishable from one that does. The topic
    /// allowlist is skipped because there is no vendor topic to classify - this source only
    /// ever reports motion.
    /// </summary>
    public void ExternalMotion(string source, string? objectClass = null)
    {
        EventsSeen++;

        var now = DateTimeOffset.UtcNow;

        if (!PassesGate(now, out var subject)) return;

        lock (_gate)
        {
            _lastMotion = now;
            _pendingTrigger ??= now;
            _pendingClass ??= objectClass;
            _pendingSource ??= source;
            _pendingSubject ??= subject;
        }

        // Only announce the start of a burst. The detector fires several times a second while
        // something is moving, and logging each one buries everything else.
        if (_lastExternalLog is null || now - _lastExternalLog > TimeSpan.FromSeconds(10))
        {
            Log?.Invoke($"motion: {source}{(objectClass is { } c ? $" <{c}>" : "")}");
            _lastExternalLog = now;
        }
    }

    private DateTimeOffset? _lastExternalLog;

    /// <summary>
    /// Writes the clip's sidecar, then hands the result back so the caller can record it.
    ///
    /// The sidecar carries what only the recorder ever knew: when the trigger actually fired
    /// relative to the file, what raised it, and how many frames went in. Probing the MP4 later
    /// recovers the duration and the dimensions but not one of those, and re-deriving them by
    /// opening every clip in the archive is exactly the cost an index exists to avoid.
    ///
    /// A file rather than a database, on purpose. The footage tree is already the authority -
    /// retention works by deleting directories - so an index that lives beside the clips is
    /// deleted with them, survives a copy to another disk, and can always be rebuilt by walking
    /// the tree. A missing sidecar degrades to a clip listed from its own filename, never to a
    /// clip that has vanished.
    /// </summary>
    private ClipResult Finish(ClipResult clip)
    {
        try { ClipIndex.WriteSidecar(clip); }
        catch (Exception ex) { Log?.Invoke($"clip: could not write the index entry - {ex.Message}"); }

        try { ClipClosed?.Invoke(clip); } catch { }

        return clip;
    }

    /// <summary>
    /// Writes the sidecar for a clip that has just opened, carrying everything already known and
    /// leaving the length to <see cref="Finish"/>.
    ///
    /// <para>Best-effort exactly as the close is, and for a sharper reason: this runs on the frame
    /// loop, at the one moment fourteen cameras may all be opening a clip at once. A sidecar that
    /// could not be written costs an export that has to wait for the close, which is where this
    /// started. A recording it took down would cost the footage itself.</para>
    /// </summary>
    private void Begin(ClipResult clip)
    {
        try { ClipIndex.WriteSidecar(clip, open: true); }
        catch (Exception ex) { Log?.Invoke($"clip: could not write the index entry - {ex.Message}"); }

        try { ClipOpened?.Invoke(clip); } catch { }
    }

    private void Consider(CameraEvent e)
    {
        EventsSeen++;

        // The initial property dump is state, not news. Every re-subscription replays it, and
        // the event pump re-subscribes by design.
        if (e.IsInitialState) { NoteNonTrigger(e.Topic, initial: true); return; }

        // Most of what a PullPoint subscription carries is not motion at all - Hikvision
        // publishes processor usage and reboot times down the same pipe, and acting on those
        // records continuously while nothing happens.
        //
        // Read through the holder once per event, so a topic override or a class list saved while
        // this runs is matched against the next notification rather than the next restart. Once,
        // rather than twice, so one event is judged against one set of rules however it arrives.
        var filter = live?.Triggers ?? options.Triggers;

        if (!EventTopics.IsRecordable(e.Topic, filter.TriggerTopics))
        {
            NoteNonTrigger(e.Topic, initial: false);
            return;
        }

        // The stop edge is not a trigger; it is the absence of one. Treat "no edge reported"
        // as a start, because several cameras send stateless pulses for their smart events.
        if (e.IsActive == false) return;

        if (filter.ObjectClasses is { Length: > 0 } wanted)
        {
            var cls = e.ObjectClass;
            if (cls is null || !wanted.Any(w => cls.Contains(w, StringComparison.OrdinalIgnoreCase)))
            {
                EventsIgnored++;
                return;
            }
        }

        OnvifTriggers++;

        // Raised before the gate, on purpose. This is what TriggerAudit counts to decide whether
        // a camera's own detector works at all, and that question is about the camera rather than
        // about what we did with what it said - gating here would have the audit condemn a
        // perfectly good detector on a quiet night, which is the exact mistake it exists to stop
        // somebody making by hand.
        OnvifTriggered?.Invoke();

        // Trust our own clock, not the camera's. Camera clocks on this fleet were up to
        // 21 years out; a trigger timestamped from one of those would ask the pre-roll buffer
        // for a moment it has never held.
        var now = DateTimeOffset.UtcNow;

        if (!PassesGate(now, out var subject)) return;

        lock (_gate)
        {
            _lastMotion = now;
            _pendingTrigger ??= now;
            _pendingClass ??= e.ObjectClass;
            _pendingSource ??= Short(e.Topic);
            _pendingSubject ??= subject;
        }

        Log?.Invoke($"motion: {Short(e.Topic)}{(e.ObjectClass is { } c ? $" <{c}>" : "")}");
    }

    /// <summary>
    /// Records that a topic was seen and not acted on. The tally exists so the *other*
    /// failure is visible: a camera whose detector this build does not recognise records
    /// nothing at all, and without this the only symptom is an empty archive.
    /// </summary>
    private void NoteNonTrigger(string topic, bool initial)
    {
        if (initial) { InitialStateEvents++; return; }

        lock (_gate)
        {
            NonTriggerTopics.TryGetValue(topic, out var count);
            NonTriggerTopics[topic] = count + 1;
        }
    }

    private static string Short(string topic) =>
        topic.Contains(':') ? topic[(topic.IndexOf(':') + 1)..] : topic;

    // ------------------------------------------------------------------ frames

    private async Task PumpFramesAsync(CancellationToken ct)
    {
        using var client = new RtspClient(rtspUrl, user, pass);
        await client.ConnectAsync(ct);

        // Described once and kept. DESCRIBE is only valid before the session enters the SETUP
        // state, and asking a second time to find the audio track cost cam-24 every clip it
        // should have recorded: "455 Method Not Valid in This State", a reconnect, and the same
        // thing again for ever. Dahua enforces the state machine; the D80A and the Reolinks do
        // not, so the fault was invisible on two of the three cameras it was tested against.
        var media = await client.DescribeAsync(ct);

        var video = media.FirstOrDefault(m => m.IsVideo)
            ?? throw new RtspException("No video media in the SDP.");

        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            var other => throw new RtspException($"Unsupported codec '{other}'.")
        };
        depack.SeedParameterSets(video.ParameterSets);

        // The clip tier needs this at least as much as the continuous one: a clip with no timing
        // is an incident nobody can play back. See RtpClockRepair.
        var rtpClock = new RtpClockRepair(video.ClockRate);
        rtpClock.Log += m => Log?.Invoke("clip: " + m);

        await client.SetupAsync(video, ct);

        // Audio, only where a site has opted this camera in. Set up after video so video keeps
        // channel 0 and nothing about the existing path moves.
        AudioDepacketiser? audioDepack = null;
        var audioChannel = -1;
        Fmp4Writer.AudioTrack? audioTrack = null;

        if (options.RecordAudio)
        {
            var audioMedia = media.FirstOrDefault(m => m.IsAudio);

            if (audioMedia is null)
            {
                // Said once, at info level, rather than silently: a site that ticked the box and
                // gets a silent file should be told the camera offers nothing rather than left
                // to wonder whether the recorder is broken. Three cameras here are like this.
                Log?.Invoke("audio: asked for, but this stream offers none");
            }
            else if (AudioDepacketiser.For(audioMedia) is not { } made)
            {
                Log?.Invoke($"audio: {audioMedia.Codec} is not a format this can record - video only");
            }
            else
            {
                audioDepack = made;
                await client.SetupAsync(audioMedia, ct, channel: 2);
                audioChannel = client.Interleaved[audioMedia];

                audioTrack = new Fmp4Writer.AudioTrack(
                    made.Kind, (uint)made.ClockRate, made.Channels,
                    (made as AacDepacketiser)?.Config ?? []);

                Log?.Invoke($"audio: {made.Kind} {made.ClockRate} Hz, {made.Channels} ch - RECORDING");
            }
        }

        await client.PlayAsync(ct);

        Log?.Invoke($"stream: {video.Codec}, keepalive {client.KeepaliveMethod} " +
                    $"every {Math.Max(5, client.SessionTimeout.TotalSeconds / 2):0}s");

        var buffer = new PreRollBuffer(options.PreRoll + TimeSpan.FromSeconds(10));

        Fmp4Writer? writer = null;
        FileStream? file = null;
        var gop = new List<EncodedFrame>();
        string? path = null;

        // Audio is buffered the same way video is, because a clip that reaches ten seconds back
        // for its pictures and starts its sound at the trigger is a clip where somebody speaks
        // and the words land under the wrong footage.
        var audioBuffer = new List<AudioFrame>();
        var audioPending = new List<AudioFrame>();
        var audioStarted = false;
        DateTimeOffset clipStart = default;
        DateTimeOffset clipTrigger = default;
        DateTimeOffset closeAt = default;

        // Latched when a clip opens and used for the whole of it. A clip must not end under
        // different rules than it began: post-roll and merge decide the closing time, so reading
        // them per frame would move the end of a file already being written - and the max length
        // is the same shape one step further out. Applying to the next clip is what "live" means
        // here, and the reload says so.
        var timings = options.Timings;
        string? trigger = null;
        string? subject = null;
        var clipFrames = 0;
        long clipBytes = 0;
        uint lastWritten = 0;
        var haveLastWritten = false;

        // One construction for all three places a sidecar is written - when the clip opens, the
        // ordinary close, and the shutdown finally. Written out three times, a field added to one
        // would silently differ on exactly the clips that were open when the run ended.
        ClipResult Snapshot(TimeSpan length) =>
            new(path!, clipStart, clipFrames, writer!.FragmentsWritten, clipBytes, trigger)
            {
                Length = length,
                TriggerAt = clipTrigger - clipStart,
                Width = writer.Width,
                Height = writer.Height,
                Codec = writer.Codec,
                Subject = subject
            };

        void CloseClip(TimeSpan length, string logSuffix)
        {
            Clips.Add(Finish(Snapshot(length)));

            Log?.Invoke($"clip: closed {Path.GetFileName(path!)}{logSuffix}");

            // Queued, never inline: this runs on the frame loop, and a multi-second ffmpeg here
            // would stall the camera it just recorded. See ClipRemux for what it buys and why a
            // failure costs the clip nothing but its opening speed.
            ClipRemux.Enqueue(path!, length, Log);
        }

        try
        {
            await foreach (var packet in client.ReadPacketsAsync(ct))
            {
                // Audio first, and never through the video depacketiser. The two arrive on one
                // socket and telling them apart by channel is the only thing that keeps a
                // G.711 packet out of an H.265 access unit.
                if (packet.Channel == audioChannel && audioDepack is not null)
                {
                    var arrived = DateTimeOffset.UtcNow;

                    foreach (var au in audioDepack.Push(packet.Payload, packet.Timestamp, arrived))
                    {
                        if (writer is null)
                        {
                            // Not recording yet: hold it for a pre-roll, trimmed to the same
                            // window the video buffer keeps.
                            audioBuffer.Add(au);

                            // The buffer is time-ordered, so only a prefix can ever be
                            // expired: count it and take it off in one move rather than
                            // testing every held unit on every arrival.
                            var cutoff = arrived - (options.PreRoll + TimeSpan.FromSeconds(10));
                            var expired = 0;
                            while (expired < audioBuffer.Count && audioBuffer[expired].Utc < cutoff)
                                expired++;
                            if (expired > 0) audioBuffer.RemoveRange(0, expired);
                        }
                        else audioPending.Add(au);
                    }

                    continue;
                }

                if (packet.Channel != 0) continue;

                if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                    is not { } raw) continue;

                var frame = rtpClock.Correct(raw);

                buffer.Add(frame);

                DateTimeOffset? startNow = null;
                DateTimeOffset lastMotion;
                string? cls, src, sub;

                lock (_gate)
                {
                    if (_pendingTrigger is { } t && writer is null) { startNow = t; _pendingTrigger = null; }
                    else if (writer is not null) _pendingTrigger = null;
                    lastMotion = _lastMotion;
                    cls = _pendingClass;
                    src = _pendingSource;
                    sub = _pendingSubject;
                }

                // ---- open a clip -------------------------------------------------
                if (startNow is { } triggeredAt && writer is null)
                {
                    var preRoll = buffer.Since(triggeredAt - options.PreRoll);
                    if (preRoll.Count == 0) continue;   // nothing decodable yet

                    // The one point at which a live change is picked up. Not the pre-roll above:
                    // that is bounded by a buffer sized at start-up, which is why it is the one
                    // clip timing that is honestly restart-only.
                    timings = live?.Clip ?? options.Timings;

                    var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
                    var suffix = cls is null ? "" : "-" + Sanitise(cls);
                    path = Path.Combine(options.ResolveDirectory(preRoll[0].Utc),
                        $"{rtspUrl.Host.Replace('.', '_')}-{stamp}{suffix}.mp4");

                    file = Fmp4Writer.CreateOutput(path);
                    writer = new Fmp4Writer(file, video.Codec!, depack.ParameterSets, audio: audioTrack);

                    if (writer.Width == 0 || writer.Height == 0)
                    {
                        Log?.Invoke("clip: no usable SPS yet, skipping trigger");
                        file.Dispose(); file = null; writer = null;
                        try { File.Delete(path); } catch { }
                        continue;
                    }

                    writer.WriteInitSegment();

                    // The pre-roll is written as one fragment. That is legal because
                    // PreRollBuffer guarantees it begins on a keyframe, and a fragment may
                    // span several GOPs so long as its first sample is a sync sample.
                    // The audio that belongs to those same pictures, and no earlier.
                    var preRollAudio = audioTrack is null
                        ? []
                        : audioBuffer.Where(a => a.Utc >= preRoll[0].Utc).ToList();

                    if (preRollAudio.Count > 0)
                    {
                        writer.StartAudioAt(preRollAudio[0].Utc - preRoll[0].Utc);
                        audioStarted = true;
                    }

                    writer.WriteFragment(preRoll, audio: preRollAudio);

                    audioBuffer.Clear();
                    audioPending.Clear();

                    clipStart = preRoll[0].Utc;
                    clipTrigger = triggeredAt;
                    clipFrames = preRoll.Count;
                    clipBytes = preRoll.Sum(f => (long)f.Size);
                    // The class when the camera gave one, otherwise what noticed it. Almost always the
                    // latter here: one camera of fourteen classifies anything.
                    trigger = cls ?? src;
                    subject = sub;
                    lastWritten = preRoll[^1].RtpTimestamp;
                    haveLastWritten = true;
                    gop.Clear();

                    Log?.Invoke($"clip: opened {Path.GetFileName(path)} with " +
                                $"{preRoll.Count} pre-roll frames ({(triggeredAt - clipStart).TotalSeconds:0.0}s before trigger)");

                    // The length is the only thing not yet knowable, and the footage start is the
                    // thing nothing else can recover: the filename is stamped at the trigger, so a
                    // reader left to reconstruct it from there is late by the whole pre-roll -
                    // 10.4s in the line just logged. Written now, an export taken while this clip
                    // is still open cuts from the right moment instead of being refused.
                    Begin(Snapshot(TimeSpan.Zero));
                }

                // ---- feed an open clip -------------------------------------------
                if (writer is null) continue;

                closeAt = lastMotion + timings.PostRoll + timings.MergeWindow;

                // Skip anything the pre-roll already covered.
                if (haveLastWritten && frame.RtpTimestamp == lastWritten) continue;
                if (haveLastWritten && unchecked(frame.RtpTimestamp - lastWritten) > uint.MaxValue / 2) continue;

                if (frame.IsKeyframe && gop.Count > 0)
                {
                    // A clip that opened before any audio had arrived still has to place its
                    // first sound correctly, so the offset is set on whichever fragment carries
                    // it rather than only on the first.
                    if (!audioStarted && audioPending.Count > 0)
                    {
                        writer.StartAudioAt(audioPending[0].Utc - clipStart);
                        audioStarted = true;
                    }

                    writer.WriteFragment(gop, audio: audioPending);
                    gop.Clear();
                    audioPending.Clear();
                }

                gop.Add(frame);
                clipFrames++;
                clipBytes += frame.Size;
                lastWritten = frame.RtpTimestamp;
                haveLastWritten = true;

                var tooLong = DateTimeOffset.UtcNow - clipStart > timings.MaxClipLength;

                // ---- close it ----------------------------------------------------
                if (DateTimeOffset.UtcNow < closeAt && !tooLong) continue;

                if (gop.Count > 0 || audioPending.Count > 0)
                {
                    writer.WriteFragment(gop, audio: audioPending);
                    gop.Clear();
                    audioPending.Clear();
                }

                var length = frame.Utc - clipStart;
                file!.Dispose();

                CloseClip(length,
                    $" - {clipFrames} frames, {length.TotalSeconds:0.0}s{(tooLong ? " (hit max length)" : "")}");

                writer = null; file = null; path = null; trigger = null; subject = null;
                haveLastWritten = false;
                lock (_gate) { _pendingClass = null; _pendingSource = null; _pendingSubject = null; }
            }
        }
        catch (OperationCanceledException) { }
        catch (RtspException ex) { Log?.Invoke($"stream: {ex.Message}"); }
        finally
        {
            // A clip still open when the run ends is still worth keeping - it is fMP4, so
            // everything already flushed is playable.
            if (writer is not null && file is not null)
            {
                if (gop.Count > 0) writer.WriteFragment(gop, audio: audioPending);
                file.Dispose();

                CloseClip(DateTimeOffset.UtcNow - clipStart, $" at shutdown - {clipFrames} frames");
            }

            await client.TeardownAsync(CancellationToken.None);

            // A camera replaying other sessions' streams onto ours is worth saying out loud. It
            // is silent otherwise, and the frames it injects are the kind that end up in a file
            // as real timing - see RtspClient.ReadPacketsAsync.
            if (client.ForeignPackets > 0)
                Log?.Invoke($"warning: dropped {client.ForeignPackets} RTP packets from other " +
                            "sources - this camera is replaying stale sessions onto our connection");

            // Said again at the end, because the verdict is reached once and a run is long. An
            // operator reading the tail of a night's log should not have to scroll back an hour to
            // find out the footage was timed from arrival.
            if (rtpClock.Summary() is { } clockNote) Log?.Invoke("warning: " + clockNote);
        }
    }

    private static string Sanitise(string s) =>
        new(s.Where(char.IsLetterOrDigit).Take(16).ToArray());
}

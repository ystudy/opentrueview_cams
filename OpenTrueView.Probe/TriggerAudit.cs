namespace OpenTrueView.Probe;

public enum TriggerVerdict
{
    /// <summary>Not enough has happened yet to say anything.</summary>
    Watching,

    /// <summary>The camera's own detector has fired. It is real, and the observer can stop.</summary>
    OnvifWorks,

    /// <summary>
    /// Things have visibly moved, several times, and the camera reported none of it. Its event
    /// service is advertisement without substance.
    /// </summary>
    OnvifSilent,

    /// <summary>
    /// Things have visibly moved and the camera reported none of it - but its event service never
    /// answered us either, so it was never in a position to report anything. A different fault
    /// with the same symptom, and very nearly the opposite remedy.
    /// </summary>
    OnvifUnreachable,

    /// <summary>Nothing has moved at all for a long time, so there is no evidence either way.</summary>
    NothingMoved,

    /// <summary>
    /// The camera was condemned and then its own detector fired after all. The verdict was
    /// premature, and the advice that went with it has to be withdrawn.
    /// </summary>
    OnvifLate
}

public sealed record TriggerFinding(TriggerVerdict Verdict, string Message);

/// <summary>
/// Decides, at runtime and from evidence, whether a camera's own motion detector actually works.
///
/// <para><b>Why this exists.</b> <c>motionMode auto</c> used to answer "does this camera have an
/// event service" and treat yes as "this camera reports motion". On this fleet that is wrong for
/// four of fourteen: the Reolinks advertise
/// <c>RuleEngine/CellMotionDetector/Motion</c> and have never once been observed to fire it. The
/// result is the quietest possible failure - a camera streaming perfectly, subscribed
/// successfully, recording no clips at all, night after night, with nothing in any log to say
/// so. It had to be found by hand and pinned with <c>config set &lt;cam&gt; motionMode pixel</c>.</para>
///
/// <para><b>The instrument is pixel detection.</b> Counting zero events proves nothing on its own,
/// because a camera watching an empty corridor at 3am is supposed to report nothing. What
/// separates a broken detector from a still scene is a second, independent opinion about whether
/// anything moved - and we already have one, running on the substream the continuous recorder is
/// pulling anyway. So in <c>auto</c> mode the pixel detector runs as an <i>observer</i>: it does
/// not trigger clips, it only witnesses. If it repeatedly sees motion the camera never mentioned,
/// the camera's detector is decorative and we can say so with evidence rather than suspicion.</para>
///
/// <para>This is the same rule that already governs the codec, the dimensions and the keyframe
/// interval on this fleet, applied one layer further out: <b>ONVIF is a statement of intent, and
/// something measured is the only thing that settles it.</b></para>
///
/// <para><b>And then it acts.</b> On a verdict of <see cref="TriggerVerdict.OnvifSilent"/> the
/// observer is promoted to a trigger for the rest of the run. Recording nothing is a worse
/// outcome than recording more than expected, and the promotion is justified by measurement, not
/// by what the camera claims - which is the entire point. It is deliberately not written back to
/// <c>opentrueview.json</c>: that is a standing decision about the site and belongs to whoever runs
/// it, so the run says loudly what to pin and leaves the pinning to them.</para>
/// </summary>
public sealed class TriggerAudit(DateTimeOffset started)
{
    /// <summary>
    /// How long to give the camera's own detector before concluding anything against it. Covers
    /// subscription set-up, the backoff after a refused subscription, and a camera that reports
    /// on a slow timer rather than promptly.
    ///
    /// <para><b>Raised from 10 minutes to 30 after the first soak, which caught this being
    /// wrong.</b> `.22` was condemned at 16:32 and its own detector fired at **16:35** - two and a
    /// half minutes later - going on to fire 48 times overnight. `.21` was condemned at 16:21 and
    /// fired at 16:35, five times in twelve hours. Both were real detectors that simply report
    /// *sparsely*, and a sparse detector looks identical to a dead one inside any short window
    /// where the observer sees three bursts. Ten minutes was calibrated on a fleet where a working
    /// detector fires promptly; this one has two that do not.</para>
    ///
    /// <para>The cost of a longer grace is bounded and small: the observer witnesses throughout,
    /// so the only thing deferred is cutting clips from what it sees, on a camera that may be
    /// broken. The cost of the old value was telling an operator to permanently pin a camera whose
    /// detector works.</para>
    /// </summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Separate occasions of movement the observer must witness, unreported, before the verdict
    /// goes against the camera. Occasions, not frames: the detector fires several times a second
    /// while something is moving, so one person crossing the view is one piece of evidence and
    /// not twelve.
    /// </summary>
    public int BurstsNeeded { get; init; } = 3;

    /// <summary>Motion resuming within this of the last frame is the same occasion, not a new one.</summary>
    public TimeSpan BurstGap { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// After this long with nothing moving at all, say so. It is not a fault - but a camera that
    /// has reported nothing and seen nothing for half a day is one whose detector has still never
    /// been tested, and that is worth knowing before someone needs its footage.
    /// </summary>
    public TimeSpan QuietWindow { get; init; } = TimeSpan.FromHours(6);

    private DateTimeOffset? _lastPixel;
    private TriggerVerdict _reported = TriggerVerdict.Watching;

    public int OnvifTriggers { get; private set; }
    public int PixelBursts { get; private set; }

    /// <summary>
    /// Whether a verdict against this camera was later withdrawn because its detector fired.
    /// The run summary has to know: without it, a camera condemned at 16:21 and firing from 16:35
    /// is reported at the end as simply "working", which is true and hides that pixel detection
    /// was cutting its clips all night.
    /// </summary>
    public bool Recanted { get; private set; }

    /// <summary>
    /// Whether the observer's findings should now cut clips. False while the camera's own
    /// detector is still credible.
    /// </summary>
    public bool PixelTriggersClips { get; private set; }

    /// <summary>Whether the observer is still worth running.</summary>
    public bool StillObserving => _reported != TriggerVerdict.OnvifWorks;

    /// <summary>A recordable event from the camera's own detector - not an ignored topic.</summary>
    public void RecordOnvif() => OnvifTriggers++;

    /// <summary>
    /// Whether the camera's event service has ever actually answered - one completed long-poll is
    /// enough. This is the difference between the two ways of reporting nothing, and without it
    /// the audit accuses the wrong component.
    /// </summary>
    public bool EventServiceAnswered { get; private set; }

    /// <summary>
    /// Called on a successful pull. Deliberately *not* on a successful subscribe: on `.17` the
    /// subscribe succeeds and the pull is what fails, which is the whole reason the event pump's
    /// backoff is keyed on pulls too. A subscription that is never pulled from has told us
    /// nothing about whether the camera can report anything.
    /// </summary>
    public void RecordEventServiceAnswered() => EventServiceAnswered = true;

    /// <summary>One motion frame from the observer. Bursting happens here.</summary>
    public void RecordPixel(DateTimeOffset now)
    {
        if (_lastPixel is not { } last || now - last > BurstGap) PixelBursts++;
        _lastPixel = now;
    }

    /// <summary>
    /// Returns a finding the first time one is reached, and null every other time. Called on a
    /// timer, so it must be cheap and must not repeat itself - a verdict restated every minute
    /// for eight hours is indistinguishable from noise.
    /// </summary>
    public TriggerFinding? Assess(DateTimeOffset now)
    {
        // A verdict against a camera is revisable, and this is the only revision that matters: the
        // camera answered. Said once, and it withdraws the advice rather than the promotion -
        // pixel detection stays on for the rest of the run because recording more than expected is
        // the safe failure, but nobody should be told to pin a camera whose detector plainly works.
        if (_reported is TriggerVerdict.OnvifSilent or TriggerVerdict.OnvifUnreachable
            && OnvifTriggers > 0)
        {
            _reported = TriggerVerdict.OnvifLate;
            Recanted = true;

            return new TriggerFinding(TriggerVerdict.OnvifLate,
                $"its own detector has now fired {OnvifTriggers}x after all, so the earlier verdict " +
                "against it was premature - it reports rarely rather than never. Pixel detection " +
                "stays on for the rest of this run, but do not pin it");
        }

        if (_reported is TriggerVerdict.OnvifWorks or TriggerVerdict.OnvifSilent
            or TriggerVerdict.OnvifUnreachable or TriggerVerdict.OnvifLate) return null;

        // One recordable event is enough. A detector that has fired is real, whatever else it
        // does or does not report, so stop paying for a second opinion about it.
        if (OnvifTriggers > 0)
        {
            _reported = TriggerVerdict.OnvifWorks;
            return new TriggerFinding(TriggerVerdict.OnvifWorks,
                "its own detector fired, so it is real - pixel observation stopped");
        }

        if (now - started < Grace) return null;

        if (PixelBursts >= BurstsNeeded)
        {
            // Both outcomes promote the observer, because recording nothing is the worse failure
            // either way. What differs is *what to do about it*, and that is not a detail: pin a
            // camera whose event service was merely unreachable and its detector is masked for
            // good, by a decision made on a night when the camera happened to be sulking. Found
            // during the first soak, where `.17` - whose event service answers
            // ter:BlockedThreadUpperLimit and never yields a single pull - was condemned in
            // exactly the same words as `.21` and `.22`, which subscribed cleanly and genuinely
            // reported nothing.
            PixelTriggersClips = true;

            if (!EventServiceAnswered)
            {
                _reported = TriggerVerdict.OnvifUnreachable;

                return new TriggerFinding(TriggerVerdict.OnvifUnreachable,
                    $"motion was seen on {PixelBursts} separate occasions and this camera reported " +
                    "none of it - but its event service never answered a single poll, so it was " +
                    "never able to. Pixel detection is now cutting clips, which is a stand-in and " +
                    "not a diagnosis: this is a camera to fix or power-cycle, and pinning " +
                    "'motionMode pixel' would only hide it");
            }

            _reported = TriggerVerdict.OnvifSilent;

            return new TriggerFinding(TriggerVerdict.OnvifSilent,
                $"motion was seen on {PixelBursts} separate occasions and this camera reported " +
                "none of it, though its event service answered throughout, so its detector is " +
                "advertisement without substance. Pixel detection is now cutting clips for the " +
                "rest of this run");
        }

        // Nothing from either source. Said once, and only once, because it is a note about an
        // untested detector rather than a fault.
        if (_reported == TriggerVerdict.Watching && now - started >= QuietWindow && PixelBursts == 0)
        {
            _reported = TriggerVerdict.NothingMoved;
            return new TriggerFinding(TriggerVerdict.NothingMoved,
                $"nothing has moved in front of it for {(now - started).TotalHours:0.#}h, by its own " +
                "reckoning or ours. Its detector has therefore still never been tested");
        }

        return null;
    }
}

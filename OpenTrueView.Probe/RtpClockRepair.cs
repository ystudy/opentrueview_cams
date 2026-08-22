namespace OpenTrueView.Probe;

/// <summary>
/// Notices a camera whose RTP clock has stopped, and gives the recorder a clock it can use.
///
/// <para><b>Why this is needed at all.</b> Sample durations come from RTP timestamps, on purpose
/// and everywhere: it is what stops network jitter being baked into a file as real timing, and it
/// is one of the oldest decisions in this recorder. It assumes the camera's clock advances. Three
/// of the four Reolinks on this fleet stopped advancing theirs on 2026-08-20 - measured with
/// <c>stream</c>: <b>0 ticks over 21.79 seconds</b>, every one of 86 frames carrying the same
/// timestamp, while frames arrived at a perfect 4.0 fps with a correct 4-second GOP.</para>
///
/// <para>What that produces is a file holding every frame and no timing at all: ffprobe reports no
/// duration and a decoder gets 16 frames out of 128. The footage is in there and nothing can play
/// it. Worse, <b>the recorder could not tell.</b> It logged <i>"wrote cont-...mp4 - 0.5m, 128
/// frames, 0.4 MB"</i> and meant it - the frame count and the byte count were right, and the only
/// wrong number was the one nothing checked.</para>
///
/// <para><b>The decision this embodies.</b> Falling back to arrival time deliberately breaks the
/// no-jitter rule. That rule is right when there is a real clock to prefer; when there is not, the
/// choice is between timing that is slightly wrong and a file that cannot be played at all. A few
/// milliseconds of jitter is a worse recording. No timing is not a recording. So: prefer the
/// camera's clock always, substitute only once the camera's clock is proved stopped, and say so
/// loudly rather than quietly papering over a broken camera.</para>
///
/// <para><b>It never switches back.</b> A camera whose clock resumes mid-stream would put a
/// discontinuity in the middle of a segment, and the two clocks have no common origin. Once
/// substituting, this connection substitutes until it is torn down; a reconnect starts fresh and
/// will use the camera's clock again if it has recovered.</para>
///
/// <para>It takes no clock of its own: every decision is made from the arrival times carried on
/// the frames it is handed, which makes it a pure function of the stream and lets the self-test
/// drive an hour of one through it without waiting.</para>
/// </summary>
public sealed class RtpClockRepair(int clockRate)
{
    /// <summary>
    /// How many consecutive frames may fail to advance the clock before it is called stopped.
    ///
    /// <para>Frames, not packets: every packet of one access unit legitimately shares a timestamp,
    /// which is the rule the depacketiser uses to find frame boundaries in the first place. Two
    /// assembled frames sharing one is already wrong, so this only needs to be large enough to
    /// rule out a glitch.</para>
    /// </summary>
    public const int StalledFrames = 12;

    /// <summary>
    /// And enough wall clock to be sure, so that a camera delivering a burst of frames after a
    /// hiccup is not condemned for it. At 4 fps - the slowest on this fleet - twelve frames is
    /// three seconds anyway.
    /// </summary>
    public static readonly TimeSpan StalledFor = TimeSpan.FromSeconds(2);

    private uint _lastCameraRtp;
    private uint _lastEmitted;

    /// <summary>What to add to the camera's timestamps to keep our timeline monotonic.</summary>
    private uint _offset;
    private DateTimeOffset _lastArrival;
    private bool _started;

    private DateTimeOffset? _stalledSince;
    private int _stalled;

    /// <summary>True once this connection has given up on the camera's clock for good.</summary>
    public bool Substituting { get; private set; }

    /// <summary>Frames whose timestamp this supplied rather than the camera.</summary>
    public long Substituted { get; private set; }

    /// <summary>Raised once, when the verdict is reached. The operator needs to hear this.</summary>
    public event Action<string>? Log;

    /// <summary>
    /// Returns the frame to record: the camera's own timestamp whenever it advanced, and one
    /// derived from arrival whenever it did not.
    ///
    /// <para><b>The rule is per frame, not per verdict.</b> RFC 3550 gives every packet of one
    /// access unit the same timestamp - that is how the depacketiser finds frame boundaries in the
    /// first place - so two <i>assembled</i> frames sharing one is already wrong, and the second
    /// one's timing is unusable whatever the camera does next. Nudging it is therefore correcting
    /// a real error rather than second-guessing a healthy camera.</para>
    ///
    /// <para>The first version only acted once the clock was proved stopped, and the dozen frames
    /// that went through while it was deciding kept the frozen timestamp. Those are the first
    /// frames of the file, so the first fragment came out with 2.8-second samples and a timeline
    /// that then jumped backwards - a file that decoded but did not play right. <b>Deciding late
    /// is fine; emitting a broken timestamp while deciding is not.</b></para>
    /// </summary>
    public EncodedFrame Correct(EncodedFrame frame)
    {
        if (!_started)
        {
            _started = true;
            _lastCameraRtp = frame.RtpTimestamp;
            _lastEmitted = frame.RtpTimestamp;
            _lastArrival = frame.Utc;
            return frame;
        }

        // Unsigned subtraction, so the 32-bit wrap every camera reaches after about thirteen hours
        // at 90 kHz reads as a small step forward rather than as an enormous jump backwards.
        // Anything in the top half of the range is the clock going backwards, which is as unusable
        // as it not moving.
        var advanced = unchecked(frame.RtpTimestamp - _lastCameraRtp);

        if (!Substituting && advanced > 0 && advanced < int.MaxValue)
        {
            _stalled = 0;
            _stalledSince = null;

            _lastCameraRtp = frame.RtpTimestamp;
            _lastArrival = frame.Utc;

            // Plus whatever this has already had to add. After even one nudged frame our clock
            // sits ahead of the camera's, so handing its raw values back would step backwards or
            // stand still - which is the fault, reintroduced by the repair. Carrying the offset
            // keeps the timeline monotonic while preserving the camera's own intervals exactly,
            // which is what makes a single glitch cost one frame rather than the whole stream.
            _lastEmitted = unchecked(frame.RtpTimestamp + _offset);

            return _offset == 0 ? frame : frame with { RtpTimestamp = _lastEmitted };
        }

        if (!Substituting)
        {
            _stalled++;
            _stalledSince ??= _lastArrival;

            if (_stalled >= StalledFrames && frame.Utc - _stalledSince >= StalledFor)
            {
                Substituting = true;

                Log?.Invoke(
                    $"rtp clock: this camera has sent {_stalled + 1} frames without advancing its " +
                    $"timestamp ({(frame.Utc - _stalledSince.Value).TotalSeconds:0.0}s of them). Its clock " +
                    "has stopped, so timing is being taken from arrival time instead - slightly jittery, " +
                    "against footage with no timing at all. The camera wants a power cycle.");
            }
        }

        return Derive(frame);
    }

    /// <summary>
    /// A timestamp from arrival time, continuing from the last one emitted so the timeline never
    /// goes backwards or stands still - including across the moment the camera's clock failed.
    /// </summary>
    private EncodedFrame Derive(EncodedFrame frame)
    {
        Substituted++;

        var since = (frame.Utc - _lastArrival).TotalSeconds;
        var step = (long)Math.Round(since * clockRate);

        // Two frames in the same instant still have to differ, or the sample duration is zero and
        // the problem this exists to fix is back.
        _lastEmitted = unchecked(_lastEmitted + (uint)Math.Max(1, step));

        // So that a camera which recovers picks up from here rather than colliding with it.
        _offset = unchecked(_lastEmitted - frame.RtpTimestamp);

        _lastArrival = frame.Utc;
        _lastCameraRtp = frame.RtpTimestamp;

        return frame with { RtpTimestamp = _lastEmitted };
    }

    /// <summary>What to put in a run summary. Null when there is nothing to say.</summary>
    public string? Summary() => Substituting
        ? $"its RTP clock stopped, so {Substituted:N0} frame(s) were timed from arrival instead - " +
          "power-cycle it"
        : null;
}

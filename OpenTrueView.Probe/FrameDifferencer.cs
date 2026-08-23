namespace OpenTrueView.Probe;

public sealed record DiffResult(double Score, bool IsMotion, bool Suppressed, string Reason)
{
    /// <summary>Only measured for changes far larger than a subject. <see cref="ChangeShape"/>.</summary>
    public ChangeShape Shape { get; init; } = ChangeShape.None;

    public static readonly DiffResult None = new(0, false, false, "no reference frame yet");
}

/// <summary>
/// What the changed pixels look like, as opposed to how many there are. Only measured for
/// changes far larger than a subject could be, because it exists to answer one question: did a
/// region of the picture change brightness, or did something move through it?
/// </summary>
/// <param name="ChangedPixels">How many pixels crossed the per-pixel threshold.</param>
/// <param name="SameSign">
/// The fraction of them that moved in the same direction, and the one number here that decides
/// anything. A light going off darkens everything it lit and brightens nothing; a subject
/// crossing a scene darkens what it covers and brightens what it uncovers, so it cannot be
/// one-signed for long. Measured on this fleet's own footage: lighting events score 100%,
/// people and vehicles score 50-58%.
/// </param>
/// <param name="Scale">
/// The proportion the region's brightness was multiplied by, from a least-squares fit of the
/// change against the starting brightness. Reported, never decisive - see the record's own
/// remarks for why the tidy theory it comes from did not survive the footage.
/// </param>
public sealed record ChangeShape(int ChangedPixels, double SameSign, double Scale)
{
    /// <summary>
    /// How straight that fit was, 0 to 1.
    ///
    /// This and <see cref="Scale"/> are diagnostics and nothing more, which is worth recording
    /// because they were meant to be the whole test. Illumination is multiplicative - dim a lamp
    /// and every pixel it lit keeps the same fraction of what it had - so a lighting event should
    /// be a straight line through the origin and a flat object crossing the view should be a
    /// straight line with a slope of -1. Measured against cam-23's parking-deck light it is not:
    /// the fit scores 0.13-0.21 and only 13-18% of the changed pixels land where the fitted scale
    /// says they should. The light does not scale the region uniformly, it lights part of it.
    ///
    /// The theory was elegant and the footage disagreed, so the footage won. They are kept
    /// because seeing them is what settled it, and because a camera whose light really does
    /// scale uniformly would show up here first.
    /// </summary>
    public double Straightness { get; init; }

    public static readonly ChangeShape None = new(0, 0, 1);
}

/// <summary>
/// The actual motion decision: compare one greyscale frame with the one before it, and say
/// what fraction of the picture changed.
///
/// Kept separate from <see cref="PixelMotionDetector"/>, which owns the FFmpeg subprocess and
/// the plumbing, so the part that decides whether something moved can be tested with a handful
/// of synthetic frames rather than a camera and a volunteer walking about.
/// </summary>
public sealed class FrameDifferencer
{
    /// <summary>
    /// The options and the mask rasterised from them, as one immutable pair.
    ///
    /// <para>They are swapped together and read together for exactly one reason: a threshold
    /// belongs to the zone it was measured against. Reading a new threshold against an old mask,
    /// or the reverse, for even a single frame would be a decision nothing in the config ever
    /// described.</para>
    /// </summary>
    private sealed record Tuning(PixelMotionOptions Options, Mask Mask);

    private readonly Func<PixelMotionOptions> _source;
    private volatile Tuning _tuning;

    private byte[]? _previous;
    private int _warmup;
    private DiffResult? _held;
    private double _before;

    /// <summary>
    /// A fixed set of options, which is what the self-test, <c>motion --file</c> and the zone map
    /// use - none of them wants a setting to move underneath it mid-analysis.
    /// </summary>
    public FrameDifferencer(PixelMotionOptions options) : this(() => options) { }

    /// <summary>
    /// Options read afresh each frame, which is how a running recorder picks up a new threshold
    /// or detection zone without being restarted.
    ///
    /// <para><b>The differencer is never rebuilt to do that, and that is the whole point.</b> It
    /// carries the reference frame, the warm-up count, a held one-signed candidate and the
    /// previous score between frames; a new instance would restart the warm-up, discard the
    /// reference frame and drop a half-made lighting decision - so tuning a threshold would
    /// blind the camera for a moment, at the exact moment somebody is watching to see whether
    /// the change worked.</para>
    /// </summary>
    public FrameDifferencer(Func<PixelMotionOptions> source)
    {
        _source = source;
        var initial = source();
        _tuning = new Tuning(initial, Mask.Build(initial.IgnoreRegions, initial.Width, initial.Height));
    }

    public Mask Mask => _tuning.Mask;

    /// <summary>
    /// Picks up a change, if there has been one, without disturbing anything carried between
    /// frames.
    ///
    /// <para>The common case is a pointer comparison: nothing has changed, the source hands back
    /// the same record instance, and this returns immediately. Rasterising a mask is the only
    /// expensive part, and only the region list decides it - so a threshold change on a camera
    /// with a zone does not rebuild the zone.</para>
    /// </summary>
    private Tuning Refresh()
    {
        var current = _tuning;
        var next = _source();
        if (ReferenceEquals(next, current.Options)) return current;

        var mask = SameRegions(next.IgnoreRegions, current.Options.IgnoreRegions)
                   && next.Width == current.Options.Width
                   && next.Height == current.Options.Height
            ? current.Mask
            : Mask.Build(next.IgnoreRegions, next.Width, next.Height);

        var tuning = new Tuning(next, mask);
        _tuning = tuning;
        return tuning;
    }

    private static bool SameRegions(IReadOnlyList<MotionRegion>? a, IReadOnlyList<MotionRegion>? b)
    {
        if ((a is null || a.Count == 0) && (b is null || b.Count == 0)) return true;
        if (a is null || b is null || a.Count != b.Count) return false;
        return !a.Where((r, i) => !r.Equals(b[i])).Any();
    }

    public double LastScore { get; private set; }

    /// <summary>Frames seen, including the reference frame and any discarded during warm-up.</summary>
    public int Seen { get; private set; }

    public DiffResult Push(ReadOnlySpan<byte> frame)
    {
        Seen++;

        // Taken once, at the top, and used for the whole of this frame. Everything below reads
        // `options` and `mask` from it, so a change arriving mid-frame lands on the next one
        // whole rather than on this one in pieces.
        var tuning = Refresh();
        var options = tuning.Options;
        var mask = tuning.Mask;

        if (_previous is null || _previous.Length != frame.Length)
        {
            _previous = frame.ToArray();
            return DiffResult.None;
        }

        // The first frames out of a decoder are not comparable: the camera's exposure and gain
        // are still settling, and on some firmware the first frame after an IDR is visibly
        // different from its neighbours. Comparing them produces a burst of motion at the exact
        // moment every recorder starts, which then looks like a real detection.
        if (_warmup < options.WarmupFrames)
        {
            _warmup++;
            frame.CopyTo(_previous);
            return new DiffResult(0, false, false, "warming up");
        }

        var threshold = options.PixelThreshold;
        var changed = 0;
        var masked = mask.Any && mask.Width * mask.Height == frame.Length;

        for (var i = 0; i < frame.Length; i++)
        {
            if (masked && !mask.Watch(i)) continue;

            var d = frame[i] - _previous[i];
            if (d < 0) d = -d;
            if (d > threshold) changed++;
        }

        // Two denominators, and the reasoning for each is on Mask.WatchedPixels and
        // Mask.TotalPixels. In one line: 'score' answers how big the moving thing was, which is
        // a fact about the picture, so it is measured against the whole of it; 'coverage'
        // answers whether everything visible changed at once, which is a fact about what is
        // being watched. With no zone configured the two are identical and nothing below
        // behaves any differently than it did before zones existed.
        var score = (double)changed / frame.Length;
        var watched = masked ? mask.WatchedPixels : frame.Length;
        var coverage = watched > 0 ? (double)changed / watched : 0;

        LastScore = score;

        // Measured before the reference frame is overwritten, and only for changes far larger
        // than a subject could be - see PartialLightingArea for why that floor is the whole
        // safety argument.
        var shape = score >= options.PartialLightingArea
            ? Measure(frame, _previous, threshold, masked ? mask : null)
            : ChangeShape.None;

        frame.CopyTo(_previous);

        // A change spread across nearly the whole frame is a lighting event, not a subject:
        // the IR cut filter switching at dusk, a security light, headlights raking a wall.
        // Left in, every camera on the site triggers twice a day at exactly the hours when
        // nobody is looking, and the archive fills with pictures of an empty car park.
        if (coverage >= options.GlobalChangeCeiling)
        {
            _held = null;
            return new DiffResult(score, false, true, "whole frame changed - lighting, not motion")
                { Shape = shape };
        }

        // A candidate from last frame is settled by this one, and settling it always wins over
        // holding a new one - otherwise a long one-signed event would be deferred frame after
        // frame and never trigger at all.
        var settled = false;

        if (_held is { } held)
        {
            _held = null;

            if (score <= options.AreaThreshold)
                return held with
                {
                    IsMotion = false,
                    Suppressed = true,
                    Reason = $"{held.Shape.ChangedPixels} pixels all changed one way and the scene was " +
                             "still again next frame - lighting, not motion"
                };

            settled = true;   // it moved, so it was real; this frame carries the trigger
        }

        // The partial case the whole-frame ceiling never catches: a light over part of the view.
        // On this fleet that is cam-23, dimming a parking deck every 231 seconds all night for
        // about 28 minutes of 4K an hour, and cam-29 and cam-30 at dusk over a quarter to a half
        // of the frame each - all of them well under the 70% ceiling.
        //
        // Held for one frame rather than judged on the spot, because a step change in the scene
        // is over by the next frame and a subject is not. Measured on this fleet: every lighting
        // event scored 0.00% on the frames either side of it, and every frame of real motion had
        // 1.2-3.7% either side. The trigger it costs is one frame - 250 ms against a ten-second
        // pre-roll - and only for changes that are one-signed and larger than any person.
        //
        // Stillness on both sides, not just after. A scene that was already moving and then
        // changes brightness is not a case worth suppressing: the clip is open regardless, so
        // there is nothing to save and a subject to risk.
        var cameFromStillness = _before <= options.AreaThreshold;
        _before = score;

        if (!settled && cameFromStillness
            && shape.ChangedPixels > 0 && shape.SameSign >= options.LightingSignAgreement)
        {
            _held = new DiffResult(score, false, false, "a large one-signed change - waiting one frame")
                { Shape = shape };

            return _held;
        }

        return score > options.AreaThreshold
            ? new DiffResult(score, true, false, "motion") { Shape = shape }
            : new DiffResult(score, false, false, "quiet") { Shape = shape };
    }

    /// <summary>
    /// Measures the changed pixels rather than counting them: how many moved the same way, and -
    /// for the record rather than for the decision - how well they fit being scaled by one
    /// factor. See <see cref="ChangeShape.Straightness"/> for what the footage said about that.
    /// </summary>
    private static ChangeShape Measure(ReadOnlySpan<byte> frame, byte[] previous, int threshold, Mask? mask)
    {
        long n = 0, positive = 0;
        double sx = 0, sy = 0, sxx = 0, syy = 0, sxy = 0;

        for (var i = 0; i < frame.Length; i++)
        {
            // An ignored region takes no part in deciding whether a change was a lighting
            // event either. A palm thrashing in one corner is not evidence about the sign of
            // whatever is happening in the rest of the picture.
            if (mask is not null && !mask.Watch(i)) continue;

            var d = frame[i] - previous[i];
            if (d > -threshold && d < threshold) continue;

            n++;
            if (d > 0) positive++;

            double x = previous[i];
            double y = d;

            sx += x; sy += y; sxx += x * x; syy += y * y; sxy += x * y;
        }

        if (n < 2) return ChangeShape.None;

        var varX = sxx - sx * sx / n;
        var varY = syy - sy * sy / n;
        var cov = sxy - sx * sy / n;

        var straight = varX > 1e-6 && varY > 1e-6 ? cov * cov / (varX * varY) : 0;
        var slope = varX > 1e-6 ? cov / varX : 0;

        var sameSign = Math.Max(positive, n - positive) / (double)n;
        return new ChangeShape((int)n, sameSign, 1 + slope) { Straightness = straight };
    }

    public void Reset()
    {
        _previous = null;
        _warmup = 0;
        _held = null;
        _before = 0;
        LastScore = 0;
    }
}

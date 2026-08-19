namespace CamWatch.Probe;

public sealed record DiffResult(double Score, bool IsMotion, bool Suppressed, string Reason)
{
    public static readonly DiffResult None = new(0, false, false, "no reference frame yet");
}

/// <summary>
/// The actual motion decision: compare one greyscale frame with the one before it, and say
/// what fraction of the picture changed.
///
/// Kept separate from <see cref="PixelMotionDetector"/>, which owns the FFmpeg subprocess and
/// the plumbing, so the part that decides whether something moved can be tested with a handful
/// of synthetic frames rather than a camera and a volunteer walking about.
/// </summary>
public sealed class FrameDifferencer(PixelMotionOptions options)
{
    private byte[]? _previous;
    private int _warmup;

    public double LastScore { get; private set; }

    /// <summary>Frames seen, including the reference frame and any discarded during warm-up.</summary>
    public int Seen { get; private set; }

    public DiffResult Push(ReadOnlySpan<byte> frame)
    {
        Seen++;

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

        for (var i = 0; i < frame.Length; i++)
        {
            var d = frame[i] - _previous[i];
            if (d < 0) d = -d;
            if (d > threshold) changed++;
        }

        var score = (double)changed / frame.Length;
        LastScore = score;
        frame.CopyTo(_previous);

        // A change spread across nearly the whole frame is a lighting event, not a subject:
        // the IR cut filter switching at dusk, a security light, headlights raking a wall.
        // Left in, every camera on the site triggers twice a day at exactly the hours when
        // nobody is looking, and the archive fills with pictures of an empty car park.
        if (score >= options.GlobalChangeCeiling)
            return new DiffResult(score, false, true, "whole frame changed - lighting, not motion");

        return score > options.AreaThreshold
            ? new DiffResult(score, true, false, "motion")
            : new DiffResult(score, false, false, "quiet");
    }

    public void Reset()
    {
        _previous = null;
        _warmup = 0;
        LastScore = 0;
    }
}

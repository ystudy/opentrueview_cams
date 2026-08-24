namespace OpenTrueView.Probe;

/// <summary>
/// The pieces the two frame detectors must agree on, written down once.
///
/// <para><see cref="PixelMotionDetector"/> and <see cref="ObjectDetector"/> deliberately share
/// their subprocess <i>shape</i> - FFmpeg fed over stdin, frames read back fixed-size - and that
/// duplication is documented and earned. What was not earned is the duplicated <b>measured
/// constants</b> inside it: the live-input flags that took a session to get right and the
/// decimation tolerance that fixed detection running at a sixth of its stated rate. A constant
/// that exists twice is one drift away from one detector quietly running the settings the other
/// was measured with.</para>
/// </summary>
public static class FfmpegFrames
{
    /// <summary>One spelling of "is this HEVC", for both detectors and anything else deciding.</summary>
    public static string NormalizeCodec(string codec) =>
        codec.Contains("265", StringComparison.OrdinalIgnoreCase)
        || codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase) ? "hevc" : "h264";

    /// <summary>
    /// The live-pipe input arguments, and every one of them is load-bearing. Two nearby-looking
    /// alternatives silently produce nothing:
    ///
    /// <code>
    ///  -probesize 32          FFmpeg otherwise buffers up to 5 MB before emitting a frame,
    ///  -analyzeduration 500k  and a 64 kbps substream needs ten minutes to produce that. It
    ///                         stops probing at whichever limit comes first, so on a slow
    ///                         stream the duration is the lever that matters.
    ///
    /// Measured against a captured Reolink substream, out of 14 decodable frames:
    ///   -flags low_delay                     -> 14 frames
    ///   -probesize 32 -analyzeduration 500k  -> 14 frames
    ///   -analyzeduration 0                   -> 0   (disables stream detection entirely)
    ///   -fflags nobuffer                     -> 0   (on a raw elementary-stream pipe)
    /// </code>
    ///
    /// Both failures look identical to a missing decoder from the outside, which is exactly how
    /// this was lost the first time. <b>Do not add -fflags nobuffer.</b>
    /// </summary>
    public static string LiveInputArgs(string normalizedCodec) =>
        $"-flags low_delay -probesize 32 -analyzeduration 500000 -f {normalizedCodec} -i pipe:0";
}

/// <summary>
/// Skips decoded frames to hold an analysis rate, from arrival time - for live input only.
///
/// <para>Live frames arrive at whatever rate the camera sends - 4 fps on the Reolinks, 20 on
/// cam-17 - and analysing all of cam-17's would cost five times what was budgeted. Arrival time
/// is the right clock here and the no-jitter rule does not apply: nothing a detector produces is
/// written to a file, and it does not care that a frame was 30 ms late.</para>
///
/// <para><b>The 0.9 tolerance is the measured part.</b> A camera sending exactly 4 fps into a
/// 250 ms gate has half its frames arrive a millisecond early and dropped, halving the rate
/// again - the same class of mistake as the fps filter this replaced, one layer down. Ninety
/// percent of the interval leaves room for ordinary jitter while still holding the rate on a
/// faster camera.</para>
/// </summary>
public sealed class ArrivalDecimator(int fps)
{
    private DateTimeOffset _last = DateTimeOffset.MinValue;

    /// <summary>Whether to skip the frame that just decoded.</summary>
    public bool Skip()
    {
        if (fps <= 0) return false;

        var now = DateTimeOffset.UtcNow;
        var gap = TimeSpan.FromSeconds(0.9 / fps);

        if (_last != DateTimeOffset.MinValue && now - _last < gap) return true;

        _last = now;
        return false;
    }
}

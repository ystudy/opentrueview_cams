using System.Diagnostics;
using System.Threading.Channels;

namespace OpenTrueView.Probe;

public sealed record PixelMotionOptions
{
    /// <summary>How often to look. Four times a second catches a walking person comfortably.</summary>
    public int Fps { get; init; } = 4;

    /// <summary>Analysis resolution. Deliberately tiny - motion is a large-scale event.</summary>
    public int Width { get; init; } = 160;
    public int Height { get; init; } = 90;

    /// <summary>How different one pixel's brightness must be, 0-255, to count as changed.</summary>
    public int PixelThreshold { get; init; } = 18;

    /// <summary>
    /// What fraction of the frame must change before this is called motion.
    ///
    /// A quarter of one percent sounds implausibly low until you work out what a person is
    /// worth in a wide scene. Most of this fleet is 4K, and scaled to 160x90 a person at
    /// moderate distance is roughly 4x12 pixels - about 0.33% of the picture. An "obviously
    /// safe" 1% threshold therefore ignores exactly the subject the camera exists to catch,
    /// and does it silently. Verified both ways in the self-test.
    /// </summary>
    public double AreaThreshold { get; init; } = 0.0025;

    /// <summary>
    /// Above this fraction the whole picture changed at once, which is a lighting event -
    /// the IR cut filter switching at dusk, a security light, headlights sweeping a wall -
    /// not something moving through the scene. Suppressed, because otherwise every camera
    /// triggers twice a day at exactly the times nobody is watching.
    /// </summary>
    public double GlobalChangeCeiling { get; init; } = 0.70;

    /// <summary>
    /// The floor above which a change is examined for being a lighting event rather than a
    /// subject - and this number, not the agreement thresholds, is the safety argument.
    ///
    /// Three percent of the frame is roughly nine times a person at moderate distance (0.33%)
    /// and two and a half times a person close to the camera (1.22%). Nothing that could be a
    /// subject is ever put to the lighting test at all, so the worst a mistuned test can do is
    /// fail to suppress. The suppression that already exists errs the same way: the whole-frame
    /// ceiling is 70%, not 40%.
    ///
    /// cam-23's parking-deck light lands at 6.4-7.6%, comfortably above the floor and equally
    /// comfortably beyond anything a person is worth in that view.
    /// </summary>
    public double PartialLightingArea { get; init; } = 0.03;

    /// <summary>
    /// How much of a large change has to move in one direction before it is treated as a
    /// possible lighting event and held for a frame.
    ///
    /// A light going off darkens everything it lit and brightens nothing. A subject cannot do
    /// that for long, because it uncovers whatever it was in front of. Measured on this fleet's
    /// own footage: five lighting events across three cameras all scored 100%, and fourteen
    /// consecutive frames of a real subject on cam-26 scored 50-58%. Ninety percent sits in a
    /// gap so wide that the exact value is not the interesting part.
    ///
    /// On its own this would still not be safe - a pale subject stepping into a dark scene is
    /// one-signed for a frame too - which is what the one-frame hold in FrameDifferencer is for.
    /// </summary>
    public double LightingSignAgreement { get; init; } = 0.90;

    /// <summary>Frames to discard while the decoder and the camera's exposure settle.</summary>
    public int WarmupFrames { get; init; } = 6;

    /// <summary>
    /// Parts of the picture to leave alone. Empty means watch all of it, which is the default
    /// and the behaviour everything here had before zones existed.
    ///
    /// This exists because on this fleet the largest triggers are not subjects and no threshold
    /// can separate them: cam-25 has a palm a few metres from the lens scoring 1.5-3.5% against
    /// a person's 0.33-1.22%, so the noise outscores the signal and the only thing that tells
    /// them apart is <i>where</i> they are. See <see cref="MotionRegion"/> and <see cref="Mask"/>.
    /// </summary>
    public IReadOnlyList<MotionRegion> IgnoreRegions { get; init; } = [];

    public int PixelCount => Width * Height;
}

public sealed record PixelMotion(DateTimeOffset Utc, double Score, bool Suppressed, string Reason)
{
    public ChangeShape Shape { get; init; } = ChangeShape.None;

    /// <summary>
    /// Whether this frame actually triggers. Not derivable from the score any more: a large
    /// one-signed change is held for a frame before it is judged, so a frame can carry a score
    /// well over the threshold and still not be motion - either because it is about to be ruled
    /// a lighting event, or because it already has been.
    /// </summary>
    public bool IsMotion { get; init; }
}

/// <summary>
/// Motion detection for cameras that do not report any of their own.
///
/// Four of the fourteen cameras here - the Reolinks - publish no usable motion topic over
/// ONVIF at all, so without this they contribute a continuous substream and never a single
/// clip. The camera-side detection on the rest of the fleet is inconsistent enough (one does
/// person/vehicle, five do face, four do nothing) that a uniform trigger has to come from
/// somewhere else regardless.
///
/// <b>How it decodes, and why it matters.</b> OpenTrueView's recording path never decodes anything -
/// that is what keeps CPU near zero and stays clear of codec licensing, and it is unchanged
/// here: nothing this class produces is ever written to disk. Detection does need pixels
/// though, so frames go to FFmpeg <i>as a subprocess</i> (permitted; linking is not) and come
/// back as 160x90 greyscale, about 14 KB a frame at 4 fps.
///
/// Two consequences of feeding FFmpeg over <b>stdin</b> rather than pointing it at the camera:
/// there is no second RTSP session - it consumes the substream the continuous recorder is
/// already pulling, via <see cref="ContinuousRecorder.FrameReceived"/> - and, more importantly,
/// no camera password ends up in a command line, which the rest of this project goes out of its
/// way to avoid because argv is readable by every process on the box.
///
/// Detection is best-effort by construction. If FFmpeg stalls, frames are dropped rather than
/// queued, because the recorder must never be held up by the thing watching it.
/// </summary>
public sealed class PixelMotionDetector : IDisposable
{
    private readonly string _codec;
    private readonly PixelMotionOptions _options;
    private readonly Channel<byte[]> _inbound;

    private Process? _ffmpeg;
    private readonly FrameDifferencer _differ;
    private volatile bool _running;

    /// <summary>
    /// FFmpeg started and this detector is actually looking at frames.
    ///
    /// <para>Read from the heartbeat loop, which is a different thread, hence the volatile field
    /// behind it. It is set only once <see cref="Process.Start(ProcessStartInfo)"/> has returned a
    /// process, and cleared when the read loop leaves - so the window in which it claims something
    /// untrue is the width of a start-up throw, which is exactly the failure it exists to
    /// report.</para>
    /// </summary>
    public bool Running => _running;

    public event Action<PixelMotion>? Motion;
    public event Action<string>? Log;

    /// <summary>Every analysed frame's score, motion or not. What the tuning view watches.</summary>
    public event Action<PixelMotion>? Analysed;

    public int FramesAnalysed { get; private set; }
    public int FramesDropped { get; private set; }
    public int MotionFrames { get; private set; }
    public int SuppressedFrames { get; private set; }
    public double LastScore { get; private set; }

    /// <param name="live">
    /// Where to read the decision settings from each frame, when they can change under a running
    /// recorder. Null pins them to <paramref name="options"/>, which is what <c>motion --file</c>,
    /// the zone map and the self-test want.
    ///
    /// <para>Only the threshold and the detection zone are read through it. The analysis size and
    /// rate stay as they were, because those are FFmpeg arguments for a decoder that is already
    /// running - changing them means restarting it, and quietly keeping the old ones is the safe
    /// half of that.</para>
    /// </param>
    public PixelMotionDetector(string codec, PixelMotionOptions? options = null, Func<PixelMotionOptions>? live = null)
    {
        _codec = codec.Contains("265", StringComparison.OrdinalIgnoreCase)
              || codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase) ? "hevc" : "h264";

        _options = options ?? new PixelMotionOptions();
        _differ = live is null ? new FrameDifferencer(_options) : new FrameDifferencer(live);

        // Bounded, dropping at the door: a backed-up decoder must cost detection latency, never
        // back-pressure onto the RTSP read loop that is also feeding the recorder.
        //
        // Wait mode rather than DropOldest, and both halves of that matter. Under DropOldest a
        // full channel's TryWrite evicts an *encoded* frame mid-queue and returns true - so the
        // eviction corrupted decode until the next IDR (see the fps-filter comment in RunAsync
        // for why a dropped encoded frame poisons its successors) and FramesDropped could never
        // count it, because the false return only ever happens after TryComplete. Under Wait,
        // TryWrite returns false when full - still without blocking - so Push counts the drop
        // and resynchronises at the next keyframe.
        _inbound = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(120)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true
        });
    }

    /// <summary>Whether a keyframe has arrived yet. Nothing before one is worth decoding.</summary>
    private bool _started;

    /// <summary>
    /// Set when the queue overflowed, so feeding resumes only at a keyframe. The depacketiser
    /// prepends parameter sets to every keyframe, so the decoder restarts cleanly there - a
    /// stall costs detection latency and one clean gap, never garbage frame differences.
    /// </summary>
    private bool _resync;

    /// <summary>
    /// Hands one encoded frame to the detector. Safe to call from the frame loop: it never
    /// blocks, and drops rather than waits.
    ///
    /// <para><b>Nothing is fed before the first keyframe.</b> A detector started mid-GOP hands
    /// FFmpeg delta frames that reference parameter sets and a picture it has never seen, and
    /// FFmpeg says so - loudly. The first soak opened with 277 lines of
    /// <c>non-existing PPS 0 referenced</c> and <c>PPS id out of range</c> across four cameras in
    /// its first second, which is precisely the moment an operator is watching the log to see
    /// whether the thing started properly. The frames were never going to decode; the only
    /// question was whether we asked for them.</para>
    /// </summary>
    public void Push(EncodedFrame frame)
    {
        if (!_started)
        {
            if (!frame.IsKeyframe) return;
            _started = true;
        }

        // After an overflow, everything up to the next keyframe would decode against a picture
        // the decoder never saw - so it is dropped deliberately rather than fed as garbage.
        if (_resync && !frame.IsKeyframe)
        {
            FramesDropped++;
            return;
        }

        if (_inbound.Writer.TryWrite(frame.Data)) _resync = false;
        else
        {
            FramesDropped++;
            _resync = true;
        }
    }

    /// <summary>
    /// Runs the detector over a recorded file instead of a live stream.
    ///
    /// Sensitivity cannot honestly be chosen at a desk, but it can be chosen against the clip
    /// of the thing that was missed. This is how a threshold gets set from evidence rather
    /// than from a guess - point it at footage of the event you care about and see what it
    /// scores. Any container FFmpeg reads will do.
    /// </summary>
    public async Task RunFromFileAsync(string path, CancellationToken ct = default)
    {
        if (!File.Exists(path)) throw new FileNotFoundException($"No such file: {path}", path);
        await RunAsync(ct, $"-i \"{path}\"");
    }

    public async Task RunAsync(CancellationToken ct = default, string? inputOverride = null)
    {
        // These flags are load-bearing, and two nearby-looking ones silently produce nothing.
        //
        //  -probesize 32          FFmpeg otherwise buffers up to 5 MB before emitting a frame,
        //  -analyzeduration 500k  and a 64 kbps substream needs ten minutes to produce that. It
        //                         stops probing at whichever limit comes first, so on a slow
        //                         stream the duration is the lever that matters. Elementary
        //                         stream input needs little probing anyway - the depacketiser
        //                         prepends parameter sets to every keyframe.
        //
        // Measured against a captured Reolink substream, out of 14 decodable frames:
        //   -flags low_delay                     -> 14 frames
        //   -probesize 32 -analyzeduration 500k  -> 14 frames
        //   -analyzeduration 0                   -> 0   (disables stream detection entirely)
        //   -fflags nobuffer                     -> 0   (on a raw elementary-stream pipe)
        //
        // Both failures look identical to a missing decoder from the outside, which is exactly
        // how this was lost the first time. Do not add -fflags nobuffer here.
        // A file input needs none of the live-stream coaxing above - it has an index and a
        // known duration, so let FFmpeg probe it normally.
        var input = inputOverride
                    ?? $"-flags low_delay -probesize 32 -analyzeduration 500000 -f {_codec} -i pipe:0";

        var live = inputOverride is null;
        _isFile = !live;

        // The fps filter is for file input only, and putting it on the live pipe was throwing
        // away five frames in six.
        //
        // A raw elementary stream carries no timestamps - that is what makes it elementary - so
        // FFmpeg stamps it at its own default of 25 fps. The cameras here send 4 to 20. Asking
        // fps=4 of a 4 fps stream that FFmpeg believes is 25 fps therefore does not pass every
        // frame, it keeps 4 of every 25: measured on cam-25's substream, 119 frames in and
        // *19* out. Detection was running at 0.64 fps while the log line said 4, so a subject
        // was sampled once every 1.6 seconds.
        //
        // It cannot be fixed by decimating before FFmpeg either, which is the obvious move:
        // every non-keyframe is a delta from its predecessor, so dropping encoded frames
        // corrupts everything after them until the next IDR. Decimation has to happen after
        // decoding, and after decoding we are the ones holding a clock - see Decimate.
        //
        // A file has real timestamps, so there the filter does exactly what it says.
        var rate = live ? "" : $"fps={_options.Fps},";

        var args =
            $"-hide_banner -loglevel error {input} -an " +
            $"-vf {rate}scale={_options.Width}:{_options.Height},format=gray " +
            $"-f rawvideo pipe:1";

        var psi = new ProcessStartInfo("ffmpeg", args)
        {
            RedirectStandardInput = live,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            _ffmpeg = Process.Start(psi);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not start ffmpeg for motion detection ({ex.Message}). It must be on PATH; " +
                "OpenTrueView uses it as a subprocess only.", ex);
        }

        if (_ffmpeg is null) throw new InvalidOperationException("ffmpeg did not start.");

        Log?.Invoke($"motion: analysing {_options.Width}x{_options.Height} grey at {_options.Fps} fps " +
                    $"({_codec}), trigger above {_options.AreaThreshold:P1} of the frame");

        var feeder = live ? FeedAsync(ct) : Task.CompletedTask;
        var stderr = DrainErrorsAsync(ct);

        _running = true;

        try
        {
            await ReadFramesAsync(_ffmpeg.StandardOutput.BaseStream, ct);
        }
        finally
        {
            _running = false;

            if (live) try { _ffmpeg.StandardInput.Close(); } catch { }
            try { if (!_ffmpeg.HasExited) _ffmpeg.Kill(entireProcessTree: true); } catch { }

            await Task.WhenAny(Task.WhenAll(feeder, stderr), Task.Delay(2000, CancellationToken.None));
        }
    }

    /// <summary>Pumps Annex-B into FFmpeg's stdin.</summary>
    private async Task FeedAsync(CancellationToken ct)
    {
        var stdin = _ffmpeg!.StandardInput.BaseStream;

        try
        {
            await foreach (var data in _inbound.Reader.ReadAllAsync(ct))
            {
                await stdin.WriteAsync(data, ct);
                await stdin.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { /* ffmpeg went away; the read side reports it */ }
    }

    private async Task DrainErrorsAsync(CancellationToken ct)
    {
        try
        {
            while (await _ffmpeg!.StandardError.ReadLineAsync(ct) is { } line)
                if (line.Length > 0) Log?.Invoke($"motion/ffmpeg: {line.Trim()}");
        }
        catch { /* closing down */ }
    }

    /// <summary>Reads fixed-size greyscale frames and compares each with the one before.</summary>
    private async Task ReadFramesAsync(Stream stdout, CancellationToken ct)
    {
        var size = _options.PixelCount;
        var frame = new byte[size];

        while (!ct.IsCancellationRequested)
        {
            var got = 0;

            while (got < size)
            {
                var n = await stdout.ReadAsync(frame.AsMemory(got, size - got), ct);
                if (n == 0) return;   // ffmpeg closed
                got += n;
            }

            if (Decimate()) continue;

            Compare(frame);
        }
    }

    private DateTimeOffset _lastAnalysed = DateTimeOffset.MinValue;

    /// <summary>
    /// Whether to skip this decoded frame to hold the analysis rate, for live input only.
    ///
    /// Live frames arrive at whatever rate the camera sends - 4 fps on the Reolinks, 20 on
    /// cam-17 - and analysing all of cam-17's would cost five times what was budgeted for it.
    /// Arrival time is the right clock here and the no-jitter rule does not apply: nothing this
    /// produces is written to a file, and a detector does not care that a frame was 30 ms late.
    ///
    /// The tolerance matters. A camera sending exactly 4 fps into a 250 ms gate will have half
    /// its frames arrive a millisecond early and be dropped, halving the rate again - the same
    /// class of mistake as the one above. Ninety percent of the interval leaves room for
    /// ordinary jitter while still holding the rate on a faster camera.
    /// </summary>
    private bool Decimate()
    {
        if (_isFile || _options.Fps <= 0) return false;

        var now = DateTimeOffset.UtcNow;
        var gap = TimeSpan.FromSeconds(0.9 / _options.Fps);

        if (_lastAnalysed != DateTimeOffset.MinValue && now - _lastAnalysed < gap) return true;

        _lastAnalysed = now;
        return false;
    }

    private bool _isFile;

    /// <summary>
    /// Every analysed frame, as decoded greyscale. Only <c>motion --map</c> subscribes.
    ///
    /// <b>The array is the decoder's own buffer and is overwritten by the next frame</b>, so a
    /// subscriber that keeps it must copy. Handing out the live buffer rather than a copy is
    /// deliberate: the recorder runs this loop for fourteen cameras at once, and it must not
    /// pay an allocation per frame for a diagnostic nobody has switched on.
    /// </summary>
    public event Action<byte[]>? Decoded;

    private void Compare(byte[] current)
    {
        FramesAnalysed++;

        Decoded?.Invoke(current);

        var result = _differ.Push(current);
        LastScore = result.Score;

        var evt = new PixelMotion(DateTimeOffset.UtcNow, result.Score, result.Suppressed, result.Reason)
            { Shape = result.Shape, IsMotion = result.IsMotion };
        Analysed?.Invoke(evt);

        if (result.Suppressed) { SuppressedFrames++; return; }
        if (!result.IsMotion) return;

        MotionFrames++;
        Motion?.Invoke(evt);
    }

    public void Dispose()
    {
        try { _inbound.Writer.TryComplete(); } catch { }
        try { if (_ffmpeg is { HasExited: false }) _ffmpeg.Kill(entireProcessTree: true); } catch { }
        _ffmpeg?.Dispose();
    }
}

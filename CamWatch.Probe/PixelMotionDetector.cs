using System.Diagnostics;
using System.Threading.Channels;

namespace CamWatch.Probe;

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

    /// <summary>Frames to discard while the decoder and the camera's exposure settle.</summary>
    public int WarmupFrames { get; init; } = 6;

    public int PixelCount => Width * Height;
}

public sealed record PixelMotion(DateTimeOffset Utc, double Score, bool Suppressed, string Reason);

/// <summary>
/// Motion detection for cameras that do not report any of their own.
///
/// Four of the fourteen cameras here - the Reolinks - publish no usable motion topic over
/// ONVIF at all, so without this they contribute a continuous substream and never a single
/// clip. The camera-side detection on the rest of the fleet is inconsistent enough (one does
/// person/vehicle, five do face, four do nothing) that a uniform trigger has to come from
/// somewhere else regardless.
///
/// <b>How it decodes, and why it matters.</b> CamWatch's recording path never decodes anything -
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

    public event Action<PixelMotion>? Motion;
    public event Action<string>? Log;

    /// <summary>Every analysed frame's score, motion or not. What the tuning view watches.</summary>
    public event Action<PixelMotion>? Analysed;

    public int FramesAnalysed { get; private set; }
    public int FramesDropped { get; private set; }
    public int MotionFrames { get; private set; }
    public int SuppressedFrames { get; private set; }
    public double LastScore { get; private set; }

    public PixelMotionDetector(string codec, PixelMotionOptions? options = null)
    {
        _codec = codec.Contains("265", StringComparison.OrdinalIgnoreCase)
              || codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase) ? "hevc" : "h264";

        _options = options ?? new PixelMotionOptions();
        _differ = new FrameDifferencer(_options);

        // Bounded and drop-oldest: a backed-up decoder must cost detection latency, never
        // back-pressure onto the RTSP read loop that is also feeding the recorder.
        _inbound = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(120)
        {
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });
    }

    /// <summary>Whether a keyframe has arrived yet. Nothing before one is worth decoding.</summary>
    private bool _started;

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

        if (!_inbound.Writer.TryWrite(frame.Data)) FramesDropped++;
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

        var args =
            $"-hide_banner -loglevel error {input} -an " +
            $"-vf fps={_options.Fps},scale={_options.Width}:{_options.Height},format=gray " +
            $"-f rawvideo pipe:1";

        var live = inputOverride is null;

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
                "CamWatch uses it as a subprocess only.", ex);
        }

        if (_ffmpeg is null) throw new InvalidOperationException("ffmpeg did not start.");

        Log?.Invoke($"motion: analysing {_options.Width}x{_options.Height} grey at {_options.Fps} fps " +
                    $"({_codec}), trigger above {_options.AreaThreshold:P1} of the frame");

        var feeder = live ? FeedAsync(ct) : Task.CompletedTask;
        var stderr = DrainErrorsAsync(ct);

        try
        {
            await ReadFramesAsync(_ffmpeg.StandardOutput.BaseStream, ct);
        }
        finally
        {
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

            Compare(frame);
        }
    }

    private void Compare(byte[] current)
    {
        FramesAnalysed++;

        var result = _differ.Push(current);
        LastScore = result.Score;

        var evt = new PixelMotion(DateTimeOffset.UtcNow, result.Score, result.Suppressed, result.Reason);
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

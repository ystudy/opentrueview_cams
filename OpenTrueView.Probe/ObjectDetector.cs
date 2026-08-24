using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;

namespace OpenTrueView.Probe;

/// <summary>
/// How to reach whatever classifier this site chose, and what it should be asked.
///
/// <para><b>Nothing here ships with OpenTrueView.</b> Neither the model nor the inference runtime is
/// bundled, and that is the site's own instruction rather than an omission - see "The object tier"
/// in CLAUDE.md. The consequence for this type is that every member has to survive being unset:
/// an absent <see cref="Command"/> means the whole tier is off, which is what a fresh install is
/// and what it stays until somebody puts a detector on the machine.</para>
/// </summary>
public sealed record AiOptions
{
    /// <summary>
    /// The program to run. Kept separate from <see cref="Arguments"/> so that a path containing
    /// spaces - which on Windows is the normal case, given Program Files - does not depend on the
    /// site getting quoting right in a settings field.
    /// </summary>
    public string? Command { get; init; }

    /// <summary>
    /// Everything after the program name, as one string the site writes. Passed through
    /// unchanged: what a detector wants on its command line is the detector's business, and a
    /// tool that tried to build it would be a tool that has to know about every model format.
    /// </summary>
    public string? Arguments { get; init; }

    /// <summary>
    /// Which labels count as a subject. Matched case-insensitively against whatever strings the
    /// detector emits, which are the model's and not ours.
    ///
    /// <para>Empty means <b>any</b> detection counts, which is the right reading of "the site has
    /// not said": a gate that suppressed everything because nobody filled in a list would be a
    /// gate that fails towards recording less, and this whole tier is built so that it cannot.</para>
    /// </summary>
    public string[] Classes { get; init; } = [];

    /// <summary>Below this the detection is dropped before anything sees it.</summary>
    public double Confidence { get; init; } = 0.4;

    /// <summary>
    /// The frame size handed to the detector. <b>The camera's shape, not the model's input.</b>
    ///
    /// <para>Frames are <b>stretched</b> to it rather than letterboxed, the same way the pixel
    /// differencer stretches to 160x90. That is what makes the contract simple enough to be
    /// correct: a box returned as a fraction of the frame it was given is the same fraction of the
    /// original picture, because an axis-aligned stretch preserves fractions in each axis.</para>
    ///
    /// <para><b>Which is exactly why this must not be set to a square model input</b>, and the
    /// default was 416x416 until it was measured. Point it at 416x416 and a 16:9 camera is
    /// stretched to 1:1 before anything has looked at it. Against four cameras here, letterboxing
    /// instead raised the best score on three - 0.121 to 0.241 on cam-25, 0.069 to 0.192 on
    /// cam-24 - and it helps most on the marginal scenes, which are the only ones where a
    /// classifier decides anything.</para>
    ///
    /// <para>So OpenTrueView sends the camera's own shape and the <i>detector</i> letterboxes into
    /// whatever its model wants, which is ordinary preprocessing and belongs on the side that
    /// knows the model. 640x360 is the substream shape on this fleet and a reasonable default
    /// anywhere; a site whose cameras are 4:3 should say so.</para>
    /// </summary>
    public int Width { get; init; } = 640;

    public int Height { get; init; } = 360;

    /// <summary>
    /// How often to classify. Two a second rather than the differencer's four, because a subject
    /// crossing a scene is worth classifying twice a second and inference is one to two orders of
    /// magnitude dearer per frame than a frame difference.
    /// </summary>
    public int Fps { get; init; } = 2;

    /// <summary>
    /// How long a sighting keeps the gate open for.
    ///
    /// <para>There is no frame identity between the differencer and the classifier - they are two
    /// decoders running at two rates on one stream - so the gate is a window rather than a
    /// lookup, and saying so is more honest than inventing a correspondence. Three seconds covers
    /// one classifier frame at 2 fps plus the jitter either side, and is short enough that
    /// somebody leaving the scene does not hold the gate open over the shadows behind them.</para>
    /// </summary>
    public double WindowSeconds { get; init; } = 3;

    /// <summary>
    /// How long the detector may go without answering before it is treated as not answering at
    /// all - at which point the gate opens rather than closes. Ten seconds is several frames'
    /// worth at any rate anybody would configure.
    /// </summary>
    public double StaleSeconds { get; init; } = 10;

    [JsonIgnore]
    public bool Configured => !string.IsNullOrWhiteSpace(Command);

    [JsonIgnore]
    public TimeSpan Window => TimeSpan.FromSeconds(Math.Max(0.1, WindowSeconds));

    [JsonIgnore]
    public TimeSpan Stale => TimeSpan.FromSeconds(Math.Max(1, StaleSeconds));

    /// <summary>Whether this label is one the site asked to be told about.</summary>
    public bool Wanted(string label) =>
        Classes.Length == 0 ||
        Classes.Any(c => string.Equals(c.Trim(), label, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Problems worth refusing over, in the same shape <see cref="OpenTrueViewConfig.Validate"/> uses:
    /// returned rather than thrown, so everything wrong is said at once.
    /// </summary>
    public List<string> Problems()
    {
        var bad = new List<string>();

        if (!Configured) return bad;

        if (Width is < 32 or > 4096 || Height is < 32 or > 4096)
            bad.Add($"ai input size {Width}x{Height} is not plausible for a model (32-4096 each way)");

        if (Confidence is < 0 or > 1)
            bad.Add($"ai confidence {Confidence} is not a probability");

        if (Fps is < 1 or > 30)
            bad.Add($"ai fps {Fps} is outside 1-30");

        return bad;
    }
}

/// <summary>One thing a detector says it found, as a fraction of the frame it was given.</summary>
public sealed record Detection(string Class, double Confidence, double X, double Y, double W, double H)
{
    /// <summary>
    /// <c>person 91%</c> - the one spelling, used by the live meter, the gate's reason and the
    /// string written into every clip's sidecar.
    ///
    /// <para>A percentage rather than a fraction because this is read by people and "0.91" invites
    /// the question "out of what". Written out by hand rather than with <c>:P0</c>, which under
    /// invariant globalization renders "91 %" with a space - fine in a console column and wrong in
    /// a badge on a thumbnail.</para>
    /// </summary>
    public override string ToString() => $"{Class} {Confidence * 100:0}%";
}

/// <summary>What a detector said about itself when it started. Absent means it never said.</summary>
public sealed record DetectorReady(string? Model, int? Classes, int? Width, int? Height)
{
    public string Describe()
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(Model)) parts.Add(Model!);
        if (Classes is { } n) parts.Add(n == 1 ? "1 class" : $"{n} classes");
        if (Width is { } w && Height is { } h) parts.Add($"{w}x{h}");

        return parts.Count > 0 ? string.Join(", ", parts) : "ready, but it did not say what it is";
    }
}

/// <summary>One analysed frame: when it was, and everything the detector reported in it.</summary>
public sealed record ObjectSighting(DateTimeOffset Utc, IReadOnlyList<Detection> Detections)
{
    /// <summary>The strongest detection, which is what a one-line summary shows.</summary>
    public Detection? Best =>
        Detections.Count == 0 ? null : Detections.MaxBy(d => d.Confidence);
}

/// <summary>What one line from a detector turned out to be.</summary>
public enum AnswerKind
{
    /// <summary>The opening handshake. <b>Not a frame's answer</b>, and must never be counted as one.</summary>
    Ready,

    /// <summary>One frame's detections, possibly none.</summary>
    Detections,

    /// <summary>Not something this protocol defines. Logged, skipped, and never fatal.</summary>
    Unrecognised
}

public sealed record DetectorAnswer(
    AnswerKind Kind,
    IReadOnlyList<Detection> Detections,
    DetectorReady? Ready,
    string? Complaint);

/// <summary>
/// The wire format between OpenTrueView and whatever classifier a site chose: raw RGB frames out,
/// one line of JSON back per frame.
///
/// <para><b>One line per frame, always, including empty ones</b> - that is the load-bearing part
/// of the protocol rather than a convention. Nothing on the wire carries a frame number, so the
/// only thing keeping the two sides in step is the count. A detector that answered only when it
/// found something would drift silently, and every box after the first miss would belong to a
/// different moment - a person's box drawn over the picture of an empty car park, with nothing
/// anywhere reporting a fault.</para>
///
/// <para>Kept as a pure function of a string for the same reason <see cref="TriggerAudit"/> is
/// pure: it is the piece most likely to be subtly wrong, and a parser that can only be exercised
/// by starting a Python process is a parser nobody exercises.</para>
/// </summary>
public static class DetectorProtocol
{
    private static readonly IReadOnlyList<Detection> None = [];

    public static DetectorAnswer Parse(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
            return new(AnswerKind.Unrecognised, None, null, "empty line");

        JsonDocument doc;

        try
        {
            doc = JsonDocument.Parse(line);
        }
        catch (JsonException)
        {
            return new(AnswerKind.Unrecognised, None, null,
                $"not JSON: {Trim(line)}");
        }

        using (doc)
        {
            var root = doc.RootElement;

            if (root.ValueKind != JsonValueKind.Object)
                return new(AnswerKind.Unrecognised, None, null, $"not a JSON object: {Trim(line)}");

            if (root.TryGetProperty("ready", out _))
                return new(AnswerKind.Ready, None, ReadHandshake(root), null);

            if (!root.TryGetProperty("d", out var list) || list.ValueKind != JsonValueKind.Array)
                return new(AnswerKind.Unrecognised, None, null, $"no 'd' array: {Trim(line)}");

            var found = new List<Detection>();

            foreach (var item in list.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;

                var label = item.TryGetProperty("c", out var c) && c.ValueKind == JsonValueKind.String
                    ? c.GetString() ?? ""
                    : "";

                // A box with no label is not a detection of anything. Dropping it rather than
                // inventing a name keeps "the model found something it could not name" out of a
                // class filter that would then have to guess what to do with it.
                if (label.Length == 0) continue;

                found.Add(new Detection(
                    label,
                    Number(item, "p"),
                    Number(item, "x"),
                    Number(item, "y"),
                    Number(item, "w"),
                    Number(item, "h")));
            }

            return new(AnswerKind.Detections, found, null, null);
        }
    }

    private static DetectorReady ReadHandshake(JsonElement root) => new(
        root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null,
        root.TryGetProperty("classes", out var n) && n.ValueKind == JsonValueKind.Number
            && n.TryGetInt32(out var count) ? count : null,
        Dimension(root, 0),
        Dimension(root, 1));

    private static int? Dimension(JsonElement root, int index)
    {
        if (!root.TryGetProperty("input", out var input) || input.ValueKind != JsonValueKind.Array) return null;
        if (input.GetArrayLength() <= index) return null;

        return input[index].ValueKind == JsonValueKind.Number && input[index].TryGetInt32(out var v) ? v : null;
    }

    private static double Number(JsonElement item, string name) =>
        item.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : 0;

    private static string Trim(string line) => line.Length <= 120 ? line : line[..120] + "...";
}

public enum GateVerdict
{
    /// <summary>A wanted class was seen recently. Record.</summary>
    Subject,

    /// <summary>The detector is answering and saw nothing wanted. Do not record.</summary>
    NothingWanted,

    /// <summary>The detector cannot be asked. Record anyway - see <see cref="SubjectWindow"/>.</summary>
    Unknown
}

public sealed record GateDecision(GateVerdict Verdict, string Reason)
{
    /// <summary>Whether a clip should be cut. Only one verdict says no.</summary>
    public bool Record => Verdict != GateVerdict.NothingWanted;
}

/// <summary>
/// What the object tier is doing on one camera, as of now - the live half of <c>aiMode</c>.
///
/// <para><b>Read per trigger and per lifecycle pass, never latched</b>, unlike the clip timings
/// and the segment length. Those decide when a file stops being written, so they are fixed when
/// it opens; this decides whether a trigger becomes a clip at all, and that judgement is over the
/// instant it is made. There is nothing whose rules could change underneath it, so latching would
/// be ceremony rather than safety - and would make a gate somebody had just switched off go on
/// suppressing clips for as long as the current one ran.</para>
///
/// <para>A record rather than a bare string so the two questions anything actually asks -
/// <see cref="Running"/> for the subprocess, <see cref="Gate"/> for the clip decision - are asked
/// by name rather than by comparing strings at four call sites.</para>
/// </summary>
public sealed record AiTier(string Mode)
{
    /// <summary>What every camera is until somebody says otherwise, and what a site with no
    /// detector always is.</summary>
    public static readonly AiTier Off = new(OpenTrueViewConfig.AiMode.Off);

    /// <summary>Whether a detector should be classifying this camera's frames at all.</summary>
    public bool Running => !Is(OpenTrueViewConfig.AiMode.Off);

    /// <summary>
    /// Whether a trigger with no subject behind it is dropped rather than merely noted - the one
    /// setting in OpenTrueView that can stop a clip being recorded.
    /// </summary>
    public bool Gate => Is(OpenTrueViewConfig.AiMode.Gate);

    private bool Is(string mode) => string.Equals(Mode, mode, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Whether a subject was seen near a given moment - the whole of the gate's judgement, kept apart
/// from the subprocess so it can be driven without one.
///
/// <para><b>It opens on doubt, and that is the important property rather than a nicety.</b> A
/// detector that has crashed, that has not answered yet, or that never produced a ready line does
/// not suppress anything. A gate that failed closed would turn a dead helper process into a site
/// that silently stopped recording - the same shape as the boot entry that looked identical to no
/// install at all, and the same shape as four cameras that streamed perfectly and recorded
/// nothing for weeks. Recording more than intended is visible in the archive and on the storage
/// figures. Recording nothing is visible only when somebody needs the footage.</para>
///
/// <para>Clock-injected, like <see cref="TriggerAudit"/> and <see cref="Retention"/>, so the
/// self-test can drive a stall and a recovery in a millisecond.</para>
/// </summary>
public sealed class SubjectWindow(AiOptions options)
{
    private DateTimeOffset? _lastSubject;
    private Detection? _lastDetection;
    private DateTimeOffset? _lastAnswer;

    /// <summary>Every frame the detector answered about, whether or not it found anything.</summary>
    public int Answers { get; private set; }

    /// <summary>Frames in which something wanted was seen.</summary>
    public int Subjects { get; private set; }

    /// <summary>What the detector said about itself, once it has.</summary>
    public DetectorReady? Ready { get; private set; }

    public void RecordReady(DetectorReady ready) => Ready = ready;

    /// <summary>
    /// One answered frame. Called for empty answers too - that is what separates "saw nothing"
    /// from "said nothing", and those two have opposite verdicts.
    /// </summary>
    public void Record(ObjectSighting sighting)
    {
        Answers++;
        _lastAnswer = sighting.Utc;

        var wanted = sighting.Detections
            .Where(d => d.Confidence >= options.Confidence && options.Wanted(d.Class))
            .MaxBy(d => d.Confidence);

        if (wanted is null) return;

        Subjects++;
        _lastSubject = sighting.Utc;
        _lastDetection = wanted;
    }

    public GateDecision Judge(DateTimeOffset now)
    {
        if (_lastAnswer is not { } answered)
            return new(GateVerdict.Unknown, "the detector has not answered yet");

        if (now - answered > options.Stale)
            return new(GateVerdict.Unknown,
                $"the detector stopped answering {(now - answered).TotalSeconds:0}s ago");

        if (_lastSubject is { } seen && now - seen <= options.Window)
            return new(GateVerdict.Subject, _lastDetection?.ToString() ?? "subject");

        return new(GateVerdict.NothingWanted, "nothing it was asked to look for");
    }
}

/// <summary>
/// The object tier: an outside classifier, run as a subprocess, told what is in each frame.
///
/// <para><b>Why a subprocess and not a library.</b> The obvious build links
/// <c>Microsoft.ML.OnnxRuntime</c> and ships a hundred megabytes of native inference binaries with
/// every copy of OpenTrueView, used or not - which would be this project's first NuGet dependency,
/// held at zero deliberately through authentication, HTTPS, the export path and the whole Linux
/// port, and would put AI machinery inside an install the site asked to keep it out of. FFmpeg is
/// already handled exactly this way, for exactly these reasons: licence separation, no linking,
/// and a crash that cannot take the recorder with it.</para>
///
/// <para><b>The shape is <see cref="PixelMotionDetector"/>'s, one process further out</b>, and
/// deliberately so - that arrangement has twelve hours of soak behind it. Encoded frames arrive
/// from the substream the continuous recorder is already pulling, so there is no second RTSP
/// session and no camera password in anybody's command line; they go to FFmpeg over stdin and come
/// back as raw RGB at the model's input size; those go to the detector over <i>its</i> stdin and
/// come back as one line of JSON per frame. Every queue is bounded and drop-oldest, because a
/// slow classifier must cost detection latency and must never back-pressure onto the loop that is
/// also feeding the recorder.</para>
///
/// <para>Nothing this produces is ever written as video, so the no-transcode rule is untouched -
/// the same argument that made pixel detection legitimate. What reaches disk is a label.</para>
/// </summary>
public sealed class ObjectDetector : IDisposable
{
    private readonly string _codec;
    private readonly AiOptions _options;
    private readonly Channel<byte[]> _inbound;

    private Process? _ffmpeg;
    private Process? _detector;
    private bool _isFile;

    public event Action<ObjectSighting>? Detected;
    public event Action<DetectorReady>? ReadyReceived;
    public event Action<string>? Log;

    public int FramesAnalysed { get; private set; }
    public int FramesDropped { get; private set; }
    public int SightingsWithSomething { get; private set; }

    /// <summary>Set when the detector could not be started or died. The gate opens on it.</summary>
    public string? Failure { get; private set; }

    public DetectorReady? Ready { get; private set; }

    public ObjectDetector(string codec, AiOptions options)
    {
        _codec = codec.Contains("265", StringComparison.OrdinalIgnoreCase)
              || codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase) ? "hevc" : "h264";

        _options = options;

        // Wait mode rather than DropOldest, for the same two reasons as the pixel detector's
        // queue: DropOldest evicts an *encoded* frame mid-queue - corrupting decode until the
        // next IDR - while returning true, so FramesDropped could never count it. Under Wait,
        // TryWrite returns false when full, still without blocking, and Push counts the drop
        // and resynchronises at the next keyframe.
        _inbound = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(60)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true
        });
    }

    /// <summary>What one picture, put through the configured detector, turned out to be.</summary>
    public sealed record TryResult(
        bool Started,
        DetectorReady? Ready,
        IReadOnlyList<Detection> Detections,
        double Milliseconds,
        string? Failure,
        IReadOnlyList<string> Said);

    /// <summary>
    /// Runs the configured detector against exactly one picture and reports what came back.
    ///
    /// <para>This is the install check, and it is a <b>real attempt</b> rather than an inspection
    /// of a path or a file extension - the same rule <c>StorageTarget</c> follows when it
    /// validates a footage root by actually writing a file, and the same rule that settled the
    /// codec, the picture size, the keyframe interval and whether a browser can decode HEVC. A
    /// model file that exists, loads, and detects nothing is the quiet failure of this whole tier,
    /// and only asking it about a real picture catches that.</para>
    ///
    /// <para>Everything it heard on stderr comes back too. When a detector fails it usually says
    /// why in one line - a missing Python package, a model file it could not open - and that line
    /// is far more use to whoever is stuck than the fact that no boxes arrived.</para>
    /// </summary>
    public static async Task<TryResult> TryAsync(AiOptions options, string imagePath, CancellationToken ct)
    {
        var said = new List<string>();

        if (!options.Configured)
            return new(false, null, [], 0, "no detector is configured", said);

        if (!File.Exists(imagePath))
            return new(false, null, [], 0, $"no such picture: {imagePath}", said);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));

        // One frame, stretched to the model's input, exactly as the live path would hand it over.
        var psi = new ProcessStartInfo("ffmpeg",
            $"-hide_banner -loglevel error -i \"{imagePath}\" -frames:v 1 " +
            $"-vf scale={options.Width}:{options.Height},format=rgb24 -f rawvideo pipe:1")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        byte[] frame;

        using (var ffmpeg = Process.Start(psi))
        {
            if (ffmpeg is null) return new(false, null, [], 0, "ffmpeg did not start", said);

            var buffer = new MemoryStream();
            var copy = ffmpeg.StandardOutput.BaseStream.CopyToAsync(buffer, timeout.Token);
            var errors = await ffmpeg.StandardError.ReadToEndAsync(timeout.Token);
            await copy;

            frame = buffer.ToArray();

            var expected = options.Width * options.Height * 3;

            if (frame.Length < expected)
                return new(false, null, [], 0,
                    $"could not decode {imagePath} to a {options.Width}x{options.Height} frame" +
                    (errors.Length > 0 ? $": {errors.Trim()}" : ""), said);

            if (frame.Length > expected) frame = frame[..expected];
        }

        var runner = new ProcessStartInfo(options.Command!)
        {
            Arguments = options.Arguments ?? "",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        Process? detector;

        try
        {
            detector = Process.Start(runner);
        }
        catch (Exception ex)
        {
            // The single likeliest thing to be wrong is the path, and it was typed into a settings
            // field rather than a shell that would have complained.
            return new(false, null, [], 0, $"could not start '{options.Command}': {ex.Message}", said);
        }

        if (detector is null)
            return new(false, null, [], 0, $"'{options.Command}' did not start", said);

        using (detector)
        {
            var listen = Task.Run(async () =>
            {
                try
                {
                    while (await detector.StandardError.ReadLineAsync(timeout.Token) is { } line)
                        if (line.Trim().Length > 0) lock (said) said.Add(line.Trim());
                }
                catch { }
            }, CancellationToken.None);

            var clock = Stopwatch.StartNew();
            DetectorReady? ready = null;

            IReadOnlyList<Detection> found = [];
            string? failure;

            try
            {
                await detector.StandardInput.BaseStream.WriteAsync(frame, timeout.Token);
                await detector.StandardInput.BaseStream.FlushAsync(timeout.Token);

                failure = "the detector ended without answering";

                while (await detector.StandardOutput.ReadLineAsync(timeout.Token) is { } line)
                {
                    var answer = DetectorProtocol.Parse(line);

                    if (answer.Kind == AnswerKind.Ready) { ready = answer.Ready; continue; }

                    if (answer.Kind == AnswerKind.Unrecognised)
                    {
                        lock (said) said.Add($"on stdout, which is for answers: {answer.Complaint}");
                        continue;
                    }

                    found = answer.Detections;
                    failure = null;
                    break;
                }
            }
            catch (OperationCanceledException)
            {
                failure = "the detector was given a frame and did not answer within 60s";
            }
            catch (IOException ex)
            {
                failure = $"the detector stopped before answering: {ex.Message}";
            }

            clock.Stop();

            // Drained *before* the lines are read off, not in a finally after the result was
            // built. A detector that dies says why on its way out - a missing Python package, a
            // model file it could not open - and that line arrives in the moment after the pipe
            // breaks. Snapshotting first threw away the single most useful thing on the screen,
            // in exactly the case where somebody most needs it.
            try { if (!detector.HasExited) detector.Kill(entireProcessTree: true); } catch { }
            await Task.WhenAny(listen, Task.Delay(1500, CancellationToken.None));

            List<string> heard;
            lock (said) heard = [.. said];

            return new TryResult(true, ready, found, clock.Elapsed.TotalMilliseconds, failure, heard);
        }
    }

    private bool _started;

    /// <summary>
    /// Set when the queue overflowed, so feeding resumes only at a keyframe - a stalled detector
    /// costs classification latency and one clean gap, never a decoder fed garbage.
    /// </summary>
    private bool _resync;

    /// <summary>
    /// Hands one encoded frame over. Never blocks, drops rather than waits, and - like the pixel
    /// detector - feeds nothing before the first keyframe: a decoder started mid-GOP is handed
    /// deltas referencing a picture it has never seen, and says so at length in the log at exactly
    /// the moment somebody is watching to see whether the recorder started properly.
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
    /// Runs the tier until cancelled. <paramref name="inputOverride"/> points FFmpeg at a file or
    /// an image instead of the live pipe, which is what <c>config ai --try</c> uses - the same
    /// escape hatch <see cref="PixelMotionDetector.RunFromFileAsync"/> has, and for the same
    /// reason: the honest way to find out whether a detector works is to give it a real picture.
    /// </summary>
    public async Task RunAsync(CancellationToken ct = default, string? inputOverride = null)
    {
        var live = inputOverride is null;
        _isFile = !live;

        if (!StartDetector()) return;

        // Same load-bearing flags as the differencer's live path, and the same warning applies:
        // -analyzeduration 0 and -fflags nobuffer both produce a decoder that emits nothing at
        // all, which is indistinguishable from a missing decoder. Do not add either.
        var input = inputOverride
                    ?? $"-flags low_delay -probesize 32 -analyzeduration 500000 -f {_codec} -i pipe:0";

        // The fps filter is for file input only. On a raw elementary-stream pipe FFmpeg stamps
        // frames at its own default 25 fps while the cameras send 4 to 20, so fps=N there keeps
        // N of every 25 rather than N per second - which is how pixel detection ran at a sixth of
        // its stated rate for its whole life. Live frames are decimated on arrival instead.
        var rate = live ? "" : $"fps={_options.Fps},";

        var args =
            $"-hide_banner -loglevel error {input} -an " +
            $"-vf {rate}scale={_options.Width}:{_options.Height},format=rgb24 " +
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
            Failure = $"could not start ffmpeg for the object tier: {ex.Message}";
            Log?.Invoke($"ai: {Failure}");
            return;
        }

        if (_ffmpeg is null) { Failure = "ffmpeg did not start"; return; }

        Log?.Invoke($"ai: classifying {_options.Width}x{_options.Height} rgb at {_options.Fps} fps " +
                    $"via {_options.Command}" +
                    (_options.Classes.Length > 0 ? $", looking for {string.Join(", ", _options.Classes)}" : ""));

        var feeder = live ? FeedFfmpegAsync(ct) : Task.CompletedTask;
        var ffmpegErrors = DrainAsync(_ffmpeg.StandardError, "ai/ffmpeg", ct);
        var detectorErrors = DrainAsync(_detector!.StandardError, "ai", ct);
        var answers = ReadAnswersAsync(ct);

        try
        {
            await PumpFramesAsync(_ffmpeg.StandardOutput.BaseStream, ct);
        }
        finally
        {
            if (live) try { _ffmpeg.StandardInput.Close(); } catch { }
            try { _detector!.StandardInput.Close(); } catch { }

            await Task.WhenAny(
                Task.WhenAll(feeder, ffmpegErrors, detectorErrors, answers),
                Task.Delay(3000, CancellationToken.None));

            Stop();
        }
    }

    private bool StartDetector()
    {
        if (!_options.Configured)
        {
            Failure = "no detector is configured";
            return false;
        }

        var psi = new ProcessStartInfo(_options.Command!)
        {
            Arguments = _options.Arguments ?? "",
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        try
        {
            _detector = Process.Start(psi);
        }
        catch (Exception ex)
        {
            // Named in full, because the single likeliest thing to be wrong here is a path, and
            // the site typed it into a settings field rather than a shell that would have said so.
            Failure = $"could not start '{_options.Command}': {ex.Message}";
            Log?.Invoke($"ai: {Failure}");
            return false;
        }

        if (_detector is null)
        {
            Failure = $"'{_options.Command}' did not start";
            return false;
        }

        return true;
    }

    /// <summary>Pumps Annex-B into FFmpeg's stdin.</summary>
    private async Task FeedFfmpegAsync(CancellationToken ct)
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

    /// <summary>
    /// Reads whole decoded frames out of FFmpeg and writes them to the detector.
    ///
    /// <para>Forwarded rather than joined at the OS level on purpose: this is the only place that
    /// can count frames, and the count is the only thing keeping the request and answer streams in
    /// step - the protocol carries no frame numbers.</para>
    /// </summary>
    private async Task PumpFramesAsync(Stream stdout, CancellationToken ct)
    {
        var size = _options.Width * _options.Height * 3;
        var frame = new byte[size];
        var sink = _detector!.StandardInput.BaseStream;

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

            try
            {
                await sink.WriteAsync(frame, ct);
                await sink.FlushAsync(ct);
            }
            catch (IOException)
            {
                Failure = "the detector stopped reading frames";
                Log?.Invoke($"ai: {Failure}");
                return;
            }

            FramesAnalysed++;
        }
    }

    private DateTimeOffset _lastSent = DateTimeOffset.MinValue;

    /// <summary>
    /// Whether to skip this decoded frame, for live input only - arrival time is the right clock
    /// here because nothing this produces is written to a file. Ninety percent of the interval
    /// rather than all of it, or a camera sending exactly the target rate has half its frames
    /// arrive a millisecond early and dropped, halving the rate again.
    /// </summary>
    private bool Decimate()
    {
        if (_isFile || _options.Fps <= 0) return false;

        var now = DateTimeOffset.UtcNow;
        var gap = TimeSpan.FromSeconds(0.9 / _options.Fps);

        if (_lastSent != DateTimeOffset.MinValue && now - _lastSent < gap) return true;

        _lastSent = now;
        return false;
    }

    /// <summary>Reads the detector's answers, one line per frame.</summary>
    private async Task ReadAnswersAsync(CancellationToken ct)
    {
        try
        {
            while (await _detector!.StandardOutput.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;

                var answer = DetectorProtocol.Parse(line);

                // A handshake and a complaint are both *not* a frame's answer, so neither may be
                // counted as one - the counts are the only sync this protocol has.
                if (answer.Kind == AnswerKind.Ready)
                {
                    Ready = answer.Ready;
                    if (Ready is not null)
                    {
                        ReadyReceived?.Invoke(Ready);
                        Log?.Invoke($"ai: detector ready - {Ready.Describe()}");
                    }
                    continue;
                }

                if (answer.Kind == AnswerKind.Unrecognised)
                {
                    // Logged every time rather than once. A detector writing rubbish to stdout is
                    // silently out of step with the frames it is being sent, and the only visible
                    // symptom is these lines.
                    Log?.Invoke($"ai: detector said something unexpected - {answer.Complaint}");
                    continue;
                }

                var sighting = new ObjectSighting(DateTimeOffset.UtcNow, answer.Detections);

                if (sighting.Detections.Count > 0) SightingsWithSomething++;
                Detected?.Invoke(sighting);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }

        if (Failure is null && !ct.IsCancellationRequested)
        {
            Failure = "the detector stopped answering";
            Log?.Invoke($"ai: {Failure}");
        }
    }


    private async Task DrainAsync(StreamReader reader, string prefix, CancellationToken ct)
    {
        try
        {
            while (await reader.ReadLineAsync(ct) is { } line)
                if (line.Length > 0) Log?.Invoke($"{prefix}: {line.Trim()}");
        }
        catch { /* closing down */ }
    }

    private void Stop()
    {
        try { if (_ffmpeg is { HasExited: false }) _ffmpeg.Kill(entireProcessTree: true); } catch { }
        try { if (_detector is { HasExited: false }) _detector.Kill(entireProcessTree: true); } catch { }
    }

    public void Dispose()
    {
        try { _inbound.Writer.TryComplete(); } catch { }
        Stop();
        _ffmpeg?.Dispose();
        _detector?.Dispose();
    }
}

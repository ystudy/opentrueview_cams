using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>
/// One way of getting pixels out of a recorded file: the FFmpeg flags for it and the filter chain
/// that goes with them.
///
/// <para>The filter chain is part of the method and not a detail. A hardware decoder hands back
/// frames in its own surface format, which the ordinary software <c>scale</c> filter cannot read -
/// so a pipeline that names a hardware decoder and then scales in software does not fall back, it
/// <b>fails</b>. That is how three of the five methods on this host came to look like the fastest
/// ones: see <see cref="DecodeBench"/>.</para>
/// </summary>
/// <param name="Name">Short, stable, and what gets written into the verdict file.</param>
/// <param name="Input">Flags that go before <c>-i</c>.</param>
/// <param name="Filters">
/// The chain, with <c>{fps}</c> and <c>{w}</c> substituted. A hardware method has to bring the
/// frames back to system memory itself, because the JPEG encoding happens on the CPU - and it has
/// to derive its own height, because a hardware scaler given a fixed one distorts anything that is
/// not 16:9, and five cameras here are 4:3.
/// </param>
public sealed record DecodeMethod(string Name, string Input, string Filters)
{
    public bool IsSoftware => Name == Software.Name;

    /// <summary>The one that always works. Everything else is measured against it.</summary>
    public static readonly DecodeMethod Software =
        new("software", "", "fps={fps},scale={w}:-2");

    /// <summary>
    /// What is worth trying. Deliberately a short list of the methods FFmpeg reports on Windows
    /// hosts, each written the way it has to be written to actually produce a picture - which is
    /// most of the work here and none of it is guesswork any more.
    /// </summary>
    /// <summary>
    /// The chain for a method nothing special is known about: the same filters software uses.
    /// Correct for every hardware method that hands frames back to system memory by itself, which
    /// is most of them - <c>qsv</c> is the exception and has its own entry below.
    /// </summary>
    public const string PlainChain = "fps={fps},scale={w}:-2";

    /// <summary>
    /// Methods that need writing a particular way to produce a picture at all. Anything FFmpeg
    /// reports that is not in here is still tried, with <see cref="PlainChain"/>.
    /// </summary>
    private static readonly IReadOnlyList<DecodeMethod> Known =
    [
        Software,

        // Intel Quick Sync. Frames stay on the GPU through the scale (vpp_qsv) and are brought
        // back once, which is the only arrangement that works: -hwaccel qsv with a software
        // scale filter fails outright with "impossible to convert between the formats".
        new("qsv",
            "-hwaccel qsv -hwaccel_output_format qsv",
            "fps={fps},vpp_qsv=w={w}:h=-1,hwdownload,format=nv12")
    ];

    /// <summary>
    /// The method called <paramref name="name"/>, written the way it has to be written - or, for
    /// one nothing is known about, a plain <c>-hwaccel</c> with the software filter chain.
    /// </summary>
    public static DecodeMethod For(string? name) =>
        name is not { Length: > 0 } || name.Equals(Software.Name, StringComparison.OrdinalIgnoreCase)
            ? Software
            : Known.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
              ?? new DecodeMethod(name, $"-hwaccel {name}", PlainChain);

    public string ChainFor(double fps, int width) =>
        Filters
            .Replace("{fps}", fps.ToString("0.###", CultureInfo.InvariantCulture))
            .Replace("{w}", width.ToString(CultureInfo.InvariantCulture));
}

/// <summary>How one method did against one file.</summary>
public sealed record DecodeTiming
{
    public string Method { get; init; } = "";

    /// <summary>Best of several runs, in milliseconds. Best rather than mean: this box is also
    /// recording, and the fastest run is the one least contaminated by that.</summary>
    public int Ms { get; init; }

    /// <summary>How many JPEGs came out. The whole point - see <see cref="DecodeBench"/>.</summary>
    public int Frames { get; init; }

    public int Wanted { get; init; }

    /// <summary>Why it is not a candidate, or null if it is.</summary>
    public string? Disqualified { get; init; }

    /// <summary>
    /// Derived from <see cref="Disqualified"/>, and deliberately not written into the file: a
    /// computed field stored beside the thing it is computed from is two sources of truth waiting
    /// to disagree.
    /// </summary>
    [JsonIgnore]
    public bool Usable => Disqualified is null;
}

/// <summary>What was measured, and what to do about it.</summary>
public sealed record DecodeVerdict
{
    public DateTimeOffset At { get; init; }

    /// <summary>What was decoded: the file's codec and picture size, so a verdict from a
    /// 352x240 substream is never read as a verdict about a 4K clip.</summary>
    public string Codec { get; init; } = "";
    public int Width { get; init; }
    public int Height { get; init; }

    /// <summary>The run length it was measured at, because the answer depends on it.</summary>
    public int Frames { get; init; }

    /// <summary>The method to use. "software" is a real answer and on this host it is the answer.</summary>
    public string Use { get; init; } = DecodeMethod.Software.Name;

    public List<DecodeTiming> Timings { get; init; } = [];

    [JsonIgnore]
    public DecodeTiming? Best => Timings.FirstOrDefault(t => t.Method == Use);

    [JsonIgnore]
    public DecodeTiming? Baseline => Timings.FirstOrDefault(t => t.Method == DecodeMethod.Software.Name);

    /// <summary>How much the chosen method saves, as a fraction. Zero when software won.</summary>
    [JsonIgnore]
    public double Saving =>
        Baseline is { Ms: > 0 } b && Best is { } best && best.Ms < b.Ms
            ? 1 - (double)best.Ms / b.Ms
            : 0;
}

/// <summary>
/// Measures how this particular host is best off decoding this particular site's footage, and
/// pins the answer.
///
/// <para><b>Why measuring is the feature.</b> The backlog asked for hardware accelerated decoding
/// on the strength of one number - <c>FrameServer</c> at 377 ms for a single 4K frame. Measured
/// properly that number is about 44 ms of demux, ~230 ms of decoder start-up and about 5 ms of
/// decoding, and hardware acceleration addresses the 5 ms. On this host every working hardware
/// path is <i>slower</i> than software at the run length the review page actually asks for, and
/// enabling one blindly would have made the substream tier - the one people scrub most - five
/// times slower. A different site with a weaker CPU and a newer GPU will get a different answer,
/// which is exactly why the answer is measured rather than named.</para>
///
/// <para><b>Three of five methods reported success by producing nothing</b>, and a benchmark that
/// timed them without counting frames called them the fastest on the machine. <c>cuda</c> cannot
/// load its runtime here and fails in 119 ms; <c>qsv</c> written the obvious way fails on the
/// filter graph and returns in 313 ms; both beat software's honest 373 ms. It is the same shape
/// this project keeps meeting - a number nothing checked - and it is why <see cref="RunAsync"/>
/// counts JPEGs and disqualifies anything that did not produce the run it was asked for.</para>
///
/// <para><b>Nothing is used unless it is clearly better.</b> A method has to beat software by
/// <see cref="WorthIt"/> before it is chosen: a few per cent is inside the noise of a box that is
/// also recording, and buying it costs a decode path that can fail on a machine whose graphics
/// driver changed. Software is not a fallback here, it is the default, and the verdict has to
/// argue its way past it.</para>
/// </summary>
public static class DecodeBench
{
    /// <summary>
    /// The margin a hardware method must beat software by. 15% rather than 1%, because the
    /// alternative to a marginal win is a second decode path that can stop working when a driver
    /// is updated, on a machine nobody is watching.
    /// </summary>
    public const double WorthIt = 0.15;

    /// <summary>How many times each method is run. Best-of-three, and the first is discarded as
    /// warm-up because the file will still be coming off the disk.</summary>
    public const int Rounds = 3;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = true
    };

    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_DECODE") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath());
        return Path.Combine(beside ?? ".", "decode.json");
    }

    /// <summary>
    /// The pinned verdict, or null if this host has never been measured.
    ///
    /// <para>Null means software, and that is deliberate: an unmeasured host must get the method
    /// that cannot be five times slower, never a guess.</para>
    /// </summary>
    public static DecodeVerdict? Pinned(string? path = null)
    {
        path ??= ResolvePath();

        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize<DecodeVerdict>(File.ReadAllText(path), Json)
                : null;
        }
        catch
        {
            // A verdict that will not parse is no verdict, which means software. Never an error:
            // review must not stop working because a benchmark file was hand-edited.
            return null;
        }
    }

    /// <summary>The method to decode with, resolved from the pinned verdict.</summary>
    public static DecodeMethod Chosen(string? path = null)
    {
        // Resolved from the name rather than looked up in a list, so a verdict pinned by a build
        // that knew about a method this one does not still yields the right command line.
        return DecodeMethod.For(Pinned(path)?.Use);
    }

    /// <summary>
    /// Every method this FFmpeg build reports, in the shape each needs.
    ///
    /// <para><b>Not a list somebody chose.</b> It was one, of five, and that was wrong: this build
    /// reports <b>nine</b>, and the four being skipped included <c>vaapi</c> - the Linux video
    /// acceleration API, which has no driver to connect to on Windows and says so by failing in
    /// <b>44 ms</b>. That is the fastest number in the whole survey, faster than the CUDA failure,
    /// and a hard-coded list would never have had to explain it. A method the next FFmpeg build
    /// adds is now tried rather than silently absent.</para>
    ///
    /// <para>Trying one that cannot work costs a few tens of milliseconds and a line saying why,
    /// which is worth having: <i>"there is no VA-API driver on this operating system"</i> and
    /// <i>"we asked for it wrongly"</i> are different findings with different remedies, and only
    /// the first is a fact about the host. The same distinction the trigger audit draws between a
    /// camera that reported nothing and one that was never able to.</para>
    /// </summary>
    public static async Task<List<DecodeMethod>> CandidatesAsync(CancellationToken ct = default)
    {
        var reported = await AvailableAsync(ct);

        return
        [
            DecodeMethod.Software,
            .. reported
                .Where(n => !n.Equals(DecodeMethod.Software.Name, StringComparison.OrdinalIgnoreCase))
                .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
                .Select(DecodeMethod.For)
        ];
    }

    /// <summary>
    /// What FFmpeg reports it was built with. Not proof of anything - all nine on this host are
    /// listed and only three of them produce a picture - but it is what stops the benchmark
    /// inventing methods this build has never heard of.
    /// </summary>
    public static async Task<HashSet<string>> AvailableAsync(CancellationToken ct = default)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DecodeMethod.Software.Name };

        try
        {
            var psi = new ProcessStartInfo("ffmpeg", "-hide_banner -hwaccels")
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return names;

            var text = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!line.EndsWith(':')) names.Add(line);
        }
        catch
        {
            // No FFmpeg is a bigger problem than this, and everything else here already reports it.
        }

        return names;
    }

    /// <summary>
    /// Times every available method against one real file and returns the verdict.
    /// </summary>
    /// <param name="file">A file from this site's own archive. Not a synthetic clip: what matters
    /// is the codec, the picture size and the keyframe interval these cameras actually produce.</param>
    /// <param name="frames">The run length. The answer depends on it, so it is recorded with it.</param>
    /// <param name="say">Progress, because this takes tens of seconds and says nothing otherwise.</param>
    public static async Task<DecodeVerdict> MeasureAsync(
        string file, int frames = 12, double fps = 6, int width = 960,
        Action<string>? say = null, CancellationToken ct = default)
    {
        var (codec, w, h) = await DescribeAsync(file, ct);
        var candidates = await CandidatesAsync(ct);

        var timings = new List<DecodeTiming>();

        foreach (var method in candidates)
        {
            var timing = await TimeAsync(method, file, frames, fps, width, ct);
            timings.Add(timing);

            say?.Invoke(timing.Usable
                ? $"  {method.Name,-10} {timing.Ms,6} ms   {timing.Frames} frames"
                : $"  {method.Name,-10} {timing.Ms,6} ms   {timing.Disqualified}");
        }

        var baseline = timings.FirstOrDefault(t => t.Method == DecodeMethod.Software.Name);

        // Software is the thing to beat, and if it could not be measured nothing can be compared
        // to it - in which case software is also the answer.
        var winner = baseline is { Usable: true, Ms: > 0 }
            ? timings
                .Where(t => t.Usable && !t.Method.Equals(DecodeMethod.Software.Name, StringComparison.Ordinal))
                .Where(t => 1 - (double)t.Ms / baseline.Ms >= WorthIt)
                .MinBy(t => t.Ms)
            : null;

        return new DecodeVerdict
        {
            At = DateTimeOffset.Now,
            Codec = codec,
            Width = w,
            Height = h,
            Frames = frames,
            Use = winner?.Method ?? DecodeMethod.Software.Name,
            Timings = timings
        };
    }

    public static bool Save(DecodeVerdict verdict, string? path = null)
    {
        path ??= ResolvePath();

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, JsonSerializer.Serialize(verdict, Json));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<DecodeTiming> TimeAsync(
        DecodeMethod method, string file, int frames, double fps, int width, CancellationToken ct)
    {
        var inv = CultureInfo.InvariantCulture;
        var best = int.MaxValue;
        var produced = 0;
        string? failure = null;

        for (var round = 0; round < Rounds; round++)
        {
            var arguments =
                $"-hide_banner -loglevel error {method.Input} -ss 20 -i \"{file}\" " +
                $"-vf \"{method.ChainFor(fps, width)}\" -frames:v {frames.ToString(inv)} " +
                "-q:v 6 -f mjpeg pipe:1";

            var psi = new ProcessStartInfo("ffmpeg", arguments)
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };

            var clock = Stopwatch.StartNew();
            byte[] output;
            string errors;

            try
            {
                using var p = Process.Start(psi);
                if (p is null) return new DecodeTiming { Method = method.Name, Wanted = frames, Disqualified = "could not start ffmpeg" };

                using var buffer = new MemoryStream();
                var copy = p.StandardOutput.BaseStream.CopyToAsync(buffer, ct);
                var stderr = p.StandardError.ReadToEndAsync(ct);

                await copy;
                await p.WaitForExitAsync(ct);

                output = buffer.ToArray();
                errors = (await stderr).Trim();
            }
            catch (Exception ex)
            {
                return new DecodeTiming { Method = method.Name, Wanted = frames, Disqualified = ex.Message };
            }

            clock.Stop();

            // Discard the first round: the file is coming off a spinning disk and the first read
            // of it is measuring the disk rather than the decoder.
            if (round > 0) best = Math.Min(best, (int)clock.ElapsedMilliseconds);

            produced = CountJpegs(output);
            if (produced != frames && failure is null)
                failure = errors.Length > 0 ? FirstLine(errors) : "produced nothing";
        }

        if (best == int.MaxValue) best = 0;

        return new DecodeTiming
        {
            Method = method.Name,
            Ms = best,
            Frames = produced,
            Wanted = frames,
            // The disqualification, and this is the check the whole class exists for: a method
            // that returned fast without producing the run it was asked for has been timed doing
            // nothing, and it is the fastest thing on any machine.
            Disqualified = produced == frames
                ? null
                : $"produced {produced} of {frames} frames - {failure ?? "no reason given"}"
        };
    }

    /// <summary>
    /// Counts JPEG start-of-image markers, byte aligned.
    ///
    /// <para>Byte aligned matters. A nibble-unaligned search over the hex of the same buffer finds
    /// <c>ffd8ff</c> inside ordinary picture data and over-counts - which is how a shell version of
    /// this check reported 50 frames from a 48-frame run. Inside entropy-coded data every
    /// <c>0xFF</c> is followed by <c>0x00</c>, so a byte-aligned <c>FF D8 FF</c> is always a real
    /// marker; the client splits runs on exactly this and for exactly this reason.</para>
    /// </summary>
    public static int CountJpegs(ReadOnlySpan<byte> data)
    {
        var found = 0;

        for (var i = 0; i + 2 < data.Length; i++)
            if (data[i] == 0xFF && data[i + 1] == 0xD8 && data[i + 2] == 0xFF)
                found++;

        return found;
    }

    private static string FirstLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault() ?? text;

    private static async Task<(string Codec, int Width, int Height)> DescribeAsync(
        string file, CancellationToken ct)
    {
        try
        {
            var psi = new ProcessStartInfo("ffprobe",
                "-v error -select_streams v:0 -show_entries stream=codec_name,width,height " +
                $"-of default=nw=1:nk=1 \"{file}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true,
                UseShellExecute = false, CreateNoWindow = true
            };

            using var p = Process.Start(psi);
            if (p is null) return ("?", 0, 0);

            var text = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);

            var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

            return lines.Length >= 3
                ? (lines[0], int.TryParse(lines[1], out var w) ? w : 0, int.TryParse(lines[2], out var h) ? h : 0)
                : ("?", 0, 0);
        }
        catch
        {
            return ("?", 0, 0);
        }
    }

    /// <summary>
    /// The largest main-stream clip this site has, which is the file worth measuring against: the
    /// substream tier is cheap enough that nothing about it is a decision, and the 4K clips are
    /// where every millisecond of review is spent.
    /// </summary>
    public static string? HeaviestClip(OpenTrueViewConfig config)
    {
        try
        {
            var root = config.Storage.Root;
            if (!Directory.Exists(root)) return null;

            string? biggest = null;
            long size = 0;

            foreach (var camera in config.Cameras.Where(c => c.Enabled))
            {
                var folder = Path.Combine(root, camera.Id);
                if (!Directory.Exists(folder)) continue;

                foreach (var day in Directory.EnumerateDirectories(folder))
                    foreach (var clip in Directory.EnumerateFiles(day, "*.mp4"))
                    {
                        var length = new FileInfo(clip).Length;
                        if (length <= size) continue;

                        size = length;
                        biggest = clip;
                    }
            }

            return biggest;
        }
        catch
        {
            return null;
        }
    }
}

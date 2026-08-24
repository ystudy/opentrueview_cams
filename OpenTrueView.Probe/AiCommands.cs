namespace OpenTrueView.Probe;

/// <summary>
/// <c>config ai</c> - pointing OpenTrueView at whatever classifier this site chose, and finding out
/// whether it works.
///
/// <para>Most of this command is not configuration at all. OpenTrueView ships no model and no
/// inference runtime, deliberately, so the hard part for whoever installs it is not filling in a
/// field - it is knowing what to fetch, which licences are allowed, and whether the thing they
/// fetched is doing anything. So the bare command explains, <c>--check</c> starts the detector and
/// waits for it to say what it is, and <c>--try</c> puts a real picture from a real camera through
/// it and prints what came back.</para>
/// </summary>
public static class AiCommands
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var flags = new AiFlags(args);

        if (flags.Has("stub")) return await StubAsync(flags, ct);
        if (flags.Has("models")) return Models();
        if (flags.Has("off")) return Off();
        if (flags.Value("try") is { } target) return await TryAsync(target, ct);
        if (flags.Has("check")) return await CheckAsync(ct);

        return flags.AnySetting ? Apply(flags) : Report();
    }

    // ------------------------------------------------------------------ reporting

    private static int Report()
    {
        var config = OpenTrueViewConfig.Load();
        var ai = config.Ai;

        Console.WriteLine();

        if (ai is not { Configured: true })
        {
            Console.WriteLine("The object tier is OFF, and nothing on this site is affected by it.\n");
            Console.WriteLine(Wrap(AiModels.Summary, "  "));
            Console.WriteLine($"\n  Set one up:  config ai --detector <command> [--args \"<arguments>\"]");
            Console.WriteLine($"  What to get: config ai --models");
            Console.WriteLine($"  A worked example is in deploy/onnx/README.md\n");
            return 0;
        }

        Console.WriteLine($"  detector    {ai.Command}");
        if (!string.IsNullOrWhiteSpace(ai.Arguments)) Console.WriteLine($"  arguments   {ai.Arguments}");

        Console.WriteLine($"  classes     {(ai.Classes.Length == 0 ? "anything it reports" : string.Join(", ", ai.Classes))}");
        Console.WriteLine($"  confidence  {ai.Confidence:0.00} and above");
        Console.WriteLine($"  frames      {ai.Width}x{ai.Height} rgb at {ai.Fps} fps, stretched to fit");
        Console.WriteLine($"  window      a sighting counts for {ai.WindowSeconds:0.#}s afterwards");

        var on = config.AiCameras().ToList();

        Console.WriteLine();

        if (on.Count == 0)
            Console.WriteLine("  No camera is using it. Switch one on with:\n" +
                              "    config set <camera> aiMode observe     runs, and changes no decision\n" +
                              "    config set <camera> aiMode gate        only records what it recognises");
        else
        {
            var width = Math.Max(8, on.Max(c => c.Id.Length));

            foreach (var cam in on)
            {
                var mode = config.AiModeFor(cam);
                var what = mode == OpenTrueViewConfig.AiMode.Gate
                    ? "only clips where it saw something wanted"
                    : "watching; every clip records what it saw";

                Console.WriteLine($"  {cam.Id.PadRight(width)}  {mode,-8}  {what}");
            }
        }

        foreach (var problem in config.AiProblems()) Console.WriteLine($"\n  ! {problem}");

        Console.WriteLine("\n  Does it work?  config ai --check          start it and see what it says");
        Console.WriteLine("                 config ai --try <camera>   put a real picture through it");
        Console.WriteLine("                 detect <camera> [secs]     watch what it sees, live\n");

        return 0;
    }

    private static int Models()
    {
        Console.WriteLine();
        Console.WriteLine(Wrap(AiModels.Summary, "  "));
        Console.WriteLine($"\n  The runtime: {AiModels.RuntimeName} ({AiModels.RuntimeLicence}) - {AiModels.RuntimeUrl}");
        Console.WriteLine("\n  Licence, which is the part that matters here:\n");
        Console.WriteLine(Wrap(AiModels.LicenceRule, "    "));

        foreach (var model in AiModels.Permitted)
        {
            Console.WriteLine($"\n  {model.Name}   [{model.Licence}]");
            Console.WriteLine($"    {model.Url}");
            Console.WriteLine(Wrap(model.What, "    "));
        }

        foreach (var model in AiModels.Banned)
        {
            Console.WriteLine($"\n  ! {model.Name}   [{model.Licence}]  - NOT ALLOWED HERE");
            Console.WriteLine($"    {model.Url}");
            Console.WriteLine(Wrap(model.What, "    "));
        }

        Console.WriteLine("\n  Exact release file names change between versions, so they are deliberately not");
        Console.WriteLine("  listed here - a wrong filename beside a download link is worse than none.");
        Console.WriteLine("  deploy/onnx/README.md is the worked example.\n");

        return 0;
    }

    // ------------------------------------------------------------------ changing it

    private static int Apply(AiFlags flags)
    {
        // Held for the whole verb, so the load and the save cannot be split by the object
        // detector panel saving between them. See ConfigWriter.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();
        var ai = config.Ai ?? new AiOptions();

        if (flags.Value("detector") is { } command) ai = ai with { Command = command };
        if (flags.Value("args") is { } arguments) ai = ai with { Arguments = arguments };

        if (flags.Value("classes") is { } classes)
            ai = ai with
            {
                Classes = classes.Equals("any", StringComparison.OrdinalIgnoreCase)
                    ? []
                    : classes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            };

        if (flags.Value("confidence") is { } confidence) ai = ai with { Confidence = Dbl(confidence) };
        if (flags.Value("fps") is { } fps) ai = ai with { Fps = (int)Dbl(fps) };
        if (flags.Value("window") is { } window) ai = ai with { WindowSeconds = Dbl(window) };

        if (flags.Value("size") is { } size)
        {
            var parts = size.Split(['x', 'X', ','], StringSplitOptions.TrimEntries);

            if (parts.Length != 2 || !int.TryParse(parts[0], out var w) || !int.TryParse(parts[1], out var h))
            {
                Console.Error.WriteLine($"'{size}' is not a frame size. Write it as 416x416.");
                return 2;
            }

            ai = ai with { Width = w, Height = h };
        }

        var updated = config with { Ai = ai };

        // Reported and not refused, the same way everything else about this tier is: a size or a
        // confidence that makes no sense is worth saying loudly and is not worth blocking an edit
        // that might be half-finished.
        foreach (var problem in updated.AiProblems()) Console.WriteLine($"  ! {problem}");

        updated.Save();

        // The settings page has recorded this since the panel existed and this command never has -
        // one of five slugs found in that state on 2026-08-23. See SiteEvents.
        SiteEvents.AiChanged(Actor.AtTheConsole(), config.Ai, ai);

        Console.WriteLine($"\n  detector    {ai.Command}");
        if (!string.IsNullOrWhiteSpace(ai.Arguments)) Console.WriteLine($"  arguments   {ai.Arguments}");
        Console.WriteLine($"  classes     {(ai.Classes.Length == 0 ? "anything it reports" : string.Join(", ", ai.Classes))}");
        Console.WriteLine($"  frames      {ai.Width}x{ai.Height} at {ai.Fps} fps");

        Console.WriteLine("\n  Saved. Nothing uses it until a camera is switched on:");
        Console.WriteLine("    config set <camera> aiMode observe");
        Console.WriteLine("\n  And nothing has checked that it works. That is 'config ai --check', or");
        Console.WriteLine("  'config ai --try <camera>' for a real picture.\n");

        // Every key in this block is captured when the run builds its plans, so all of them need
        // a restart - but say WHICH moved rather than "something did". The no-key form was always
        // correct and it is vague, and this is the panel where vagueness costs most: the
        // per-camera aiMode beside it is live, so somebody who has just been told a mode was
        // picked up without a restart needs to hear which of these was not.
        //
        // One diff, shared with the settings page, so the console and the browser cannot come to
        // describe one save two ways.
        ConfigCommands.NoteIfRecording(SettingChanges.BetweenAi(config.Ai, ai));
        return 0;
    }

    private static int Off()
    {
        // Held for the whole verb, so the load and the save cannot be split by the object
        // detector panel saving between them. See ConfigWriter.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();

        if (config.Ai is null)
        {
            Console.WriteLine("There was no detector configured.");
            return 0;
        }

        // The per-camera modes are deliberately left alone. AiModeFor already resolves every
        // camera to off while there is no detector, so nothing is running - and a site that puts
        // a detector back should not have to remember which fourteen cameras were using it.
        var still = config.Cameras.Count(c => c.Tuning?.AiMode is { Length: > 0 } m
                                              && !m.Equals(OpenTrueViewConfig.AiMode.Off, StringComparison.OrdinalIgnoreCase));

        (config with { Ai = null }).Save();

        // Switching it off is as much a change to this site as configuring it, and is the harder
        // one to reconstruct afterwards: what is left in the file is an absence.
        SiteEvents.AiChanged(Actor.AtTheConsole(), config.Ai, null);

        Console.WriteLine("The object tier is off. Nothing on this site is affected by it now.");

        if (still > 0)
            Console.WriteLine($"\n  {still} camera(s) still say observe or gate. That is harmless - with no detector\n" +
                              "  they resolve to off - and it means putting one back does not mean setting them\n" +
                              "  all again. 'config ai' lists them.");

        // Switching the tier off is the same question as changing it: the running recorder still
        // has its detectors up and its SubjectWindow built, and will go on classifying until it
        // is restarted. Saying "nothing on this site is affected by it now" and stopping there
        // would be the most confident version of exactly the wrong answer.
        ConfigCommands.NoteIfRecording(SettingChanges.BetweenAi(config.Ai, null));
        return 0;
    }

    // ------------------------------------------------------------------ does it work

    private static async Task<int> CheckAsync(CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        if (config.Ai is not { Configured: true } ai)
        {
            Console.Error.WriteLine("No detector is configured. See 'config ai'.");
            return 2;
        }

        // A blank frame is enough to answer "does this start and does it speak the protocol",
        // which is what --check is for. Whether it recognises anything is --try's question, and it
        // needs a real picture to be worth asking.
        var blank = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            $"opentrueview-ai-check-{Environment.ProcessId}.png");

        try
        {
            if (!await BlankAsync(blank, ai, ct))
            {
                Console.Error.WriteLine("Could not make a test frame with ffmpeg.");
                return 1;
            }

            Console.WriteLine($"\n  starting   {ai.Command} {ai.Arguments}\n");

            var result = await ObjectDetector.TryAsync(ai, blank, ct);
            return PrintResult(result, ai, "a blank frame");
        }
        finally
        {
            try { File.Delete(blank); } catch { }
        }
    }

    private static async Task<int> TryAsync(string target, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        if (config.Ai is not { Configured: true } ai)
        {
            Console.Error.WriteLine("No detector is configured. See 'config ai'.");
            return 2;
        }

        string picture;
        var temporary = false;

        if (File.Exists(target))
            picture = target;
        else
        {
            var cam = config.Find(target);

            if (cam is null)
            {
                Console.Error.WriteLine($"'{target}' is neither a configured camera nor a file that exists.");
                return 2;
            }

            Console.WriteLine($"\n  pulling a frame from {cam.Display} ...");

            var grabbed = await SubstreamFrame.GrabAsync(cam, w => Console.WriteLine($"  ! {w}"), ct);

            if (grabbed is not { } frame)
            {
                Console.Error.WriteLine($"Could not get a picture from {cam.Id}.");
                return 1;
            }

            // Rendered at the substream's own working size rather than the model's, so that what
            // is judged here is the same picture the recorder's detectors are looking at.
            var jpeg = await SubstreamFrame.RenderAsync(frame.AnnexB, frame.Hevc, 640, 360, ct);

            if (jpeg is null)
            {
                Console.Error.WriteLine($"Could not decode {cam.Id}'s frame.");
                return 1;
            }

            picture = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                $"opentrueview-ai-{cam.Id}-{Environment.ProcessId}.jpg");

            await File.WriteAllBytesAsync(picture, jpeg, ct);
            temporary = true;

            Console.WriteLine($"  got one, 640x360, {jpeg.Length / 1024} KB");
        }

        try
        {
            Console.WriteLine($"\n  asking     {ai.Command} {ai.Arguments}\n");

            var result = await ObjectDetector.TryAsync(ai, picture, ct);
            return PrintResult(result, ai, temporary ? target : picture);
        }
        finally
        {
            if (temporary) try { File.Delete(picture); } catch { }
        }
    }

    private static int PrintResult(ObjectDetector.TryResult result, AiOptions ai, string what)
    {
        foreach (var line in result.Said) Console.WriteLine($"  it said    {line}");

        if (result.Said.Count > 0) Console.WriteLine();

        if (result.Failure is not null)
        {
            Console.Error.WriteLine($"  FAILED     {result.Failure}\n");

            if (!result.Started)
                Console.Error.WriteLine("  Nothing started. The command is what OpenTrueView runs - check it is spelled\n" +
                                        "  the way this machine would run it, with any path in --args quoted.\n");

            return 1;
        }

        var found = result.Detections.Count switch
        {
            0 => "nothing",
            1 => "one thing",
            var n => $"{n} things"
        };

        Console.WriteLine($"  ready      {result.Ready?.Describe() ?? "it never said what it is"}");
        Console.WriteLine($"  answered   in {result.Milliseconds:0} ms - {found} in {what}");

        if (result.Detections.Count == 0)
        {
            Console.WriteLine("\n  It works and it recognised nothing in that picture.");
            Console.WriteLine("  That is the right answer for a blank frame and a suspicious one for a real");
            Console.WriteLine("  scene with a person or a car in it - try again with something in view.\n");
            return 0;
        }

        Console.WriteLine();

        foreach (var d in result.Detections.OrderByDescending(d => d.Confidence))
        {
            var kept = d.Confidence >= ai.Confidence && ai.Wanted(d.Class);

            var why = d.Confidence < ai.Confidence
                ? $"under the {ai.Confidence:0.00} confidence floor"
                : ai.Wanted(d.Class) ? "" : "not a class this site asked for";

            Console.WriteLine($"    {(kept ? "*" : " ")} {d.Class,-14} {d.Confidence:0.00}   " +
                              $"at {d.X:0.00},{d.Y:0.00} {d.W:0.00}x{d.H:0.00}   {why}".TrimEnd());
        }

        // The failure this catches is a class list that names something the model has never heard
        // of - 'person' against a model whose label is 'people'. It looks configured and it gates
        // out everything, silently.
        var unknown = ai.Classes
            .Where(c => !result.Detections.Any(d => string.Equals(d.Class, c.Trim(), StringComparison.OrdinalIgnoreCase)))
            .ToList();

        if (ai.Classes.Length > 0 && unknown.Count == ai.Classes.Length)
            Console.WriteLine($"\n  ! Not one of the classes this site asked for ({string.Join(", ", ai.Classes)})\n" +
                              "    appears above. If this model spells them differently, a gate built on that\n" +
                              "    list would record nothing at all. The names above are the model's own.");

        Console.WriteLine("\n  * is what would count as a subject here.\n");
        return 0;
    }

    /// <summary>A frame of flat grey, made by ffmpeg, for asking a detector whether it starts.</summary>
    private static async Task<bool> BlankAsync(string path, AiOptions ai, CancellationToken ct)
    {
        var psi = new System.Diagnostics.ProcessStartInfo("ffmpeg",
            $"-hide_banner -loglevel error -y -f lavfi -i color=c=gray:s={ai.Width}x{ai.Height} " +
            $"-frames:v 1 \"{path}\"")
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var ffmpeg = System.Diagnostics.Process.Start(psi);
        if (ffmpeg is null) return false;

        await ffmpeg.WaitForExitAsync(ct);
        return File.Exists(path);
    }

    // ------------------------------------------------------------------ watching it work

    /// <summary>
    /// A live meter for the object tier: what the classifier is seeing on one camera, frame by
    /// frame, with a tally at the end.
    ///
    /// <para>The direct analogue of <c>motion &lt;camera&gt;</c>, and it exists for the same
    /// reason. Sensitivity cannot honestly be chosen at a desk, and neither can trust: <c>--try</c>
    /// answers "does this work" about one frame, and the question somebody actually has is "what
    /// does it see out there, and how sure is it". A confidence floor is a number nobody can pick
    /// until they have watched the scores it is filtering.</para>
    ///
    /// <para>It reads the substream directly rather than going through the recorder, so it can be
    /// run against a camera whose <c>aiMode</c> is off - which is the normal case, because the
    /// point of watching is to decide whether to switch it on.</para>
    /// </summary>
    public static async Task<int> WatchAsync(string target, int seconds, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        if (config.Ai is not { Configured: true } ai)
        {
            Console.Error.WriteLine("No detector is configured. See 'config ai'.");
            return 2;
        }

        var cam = config.Find(target);

        if (cam is null)
        {
            Console.Error.WriteLine($"No camera '{target}'. Try 'config list'.");
            return 2;
        }

        if (cam.View?.Uri is not { Length: > 0 } uri)
        {
            Console.Error.WriteLine($"{cam.Id} has no substream, which is what the detector reads.");
            return 2;
        }

        if (cam.Password.Reveal(w => Console.WriteLine($"  ! {w}")) is not { } pass)
        {
            Console.Error.WriteLine($"Could not read {cam.Id}'s password.");
            return 2;
        }

        Console.WriteLine($"\n  {cam.Display}   {seconds}s, {ai.Fps} fps, {ai.Width}x{ai.Height}");
        Console.WriteLine($"  looking for {(ai.Classes.Length == 0 ? "anything" : string.Join(", ", ai.Classes))} " +
                          $"at {ai.Confidence * 100:0}% or better");

        var mode = config.AiModeFor(cam);
        Console.WriteLine(mode == OpenTrueViewConfig.AiMode.Off
            ? "  this camera is set to off, so nothing here is affecting what gets recorded\n"
            : $"  this camera is set to {mode}\n");

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(seconds));

        using var client = new RtspClient(new Uri(uri), cam.Username, pass);
        await client.ConnectAsync(cts.Token);

        var video = (await client.DescribeAsync(cts.Token)).FirstOrDefault(m => m.IsVideo);
        if (video is null) { Console.Error.WriteLine("No video in the substream."); return 1; }

        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" or "AVC" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            _ => null!
        };

        if (depack is null)
        {
            Console.Error.WriteLine($"Substream codec '{video.Codec}' is not one this can decode.");
            return 1;
        }

        depack.SeedParameterSets(video.ParameterSets);
        await client.SetupAsync(video, cts.Token);
        await client.PlayAsync(cts.Token);

        using var detector = new ObjectDetector(video.Codec!, ai);
        detector.Log += m => Console.WriteLine($"  {m}");

        // Per class: how many frames it appeared in at all, and the best it ever scored. Kept
        // over every detection rather than only the ones that pass, because the whole use of this
        // is deciding where the floor should be - and a floor cannot be chosen from the scores
        // that already clear it.
        var seenIn = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var best = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var frames = 0;
        var withSubject = 0;

        detector.Detected += s =>
        {
            frames++;

            foreach (var group in s.Detections.GroupBy(d => d.Class, StringComparer.OrdinalIgnoreCase))
            {
                seenIn[group.Key] = seenIn.GetValueOrDefault(group.Key) + 1;
                var top = group.Max(d => d.Confidence);
                if (top > best.GetValueOrDefault(group.Key)) best[group.Key] = top;
            }

            var subject = s.Detections
                .Where(d => d.Confidence >= ai.Confidence && ai.Wanted(d.Class))
                .OrderByDescending(d => d.Confidence)
                .ToList();

            if (subject.Count > 0) withSubject++;

            // Strongest first, and everything is shown - including what will be filtered out -
            // with the filtered ones dimmed by parentheses. A meter that only showed what passed
            // would be useless for the one decision it is meant to inform.
            var shown = s.Detections
                .OrderByDescending(d => d.Confidence)
                .Take(4)
                .Select(d => d.Confidence >= ai.Confidence && ai.Wanted(d.Class)
                    ? d.ToString()
                    : $"({d})");

            var line = string.Join("  ", shown);

            Console.WriteLine($"  {DateTime.Now:HH:mm:ss}  {(subject.Count > 0 ? "*" : " ")} " +
                              (line.Length == 0 ? "-" : line));
        };

        var analysis = detector.RunAsync(cts.Token);

        try
        {
            await foreach (var packet in client.ReadPacketsAsync(cts.Token))
                if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                    is { } frame)
                    detector.Push(frame);
        }
        catch (OperationCanceledException) { }
        finally
        {
            await client.TeardownAsync(CancellationToken.None);
            detector.Dispose();
            try { await analysis; } catch { }
        }

        Console.WriteLine($"\n  {frames} frame(s) classified, {Share(withSubject, frames)} with something " +
                          "this site counts as a subject\n");

        if (frames == 0)
        {
            Console.WriteLine("  Nothing was classified at all. 'config ai --check' says whether the " +
                              "detector starts.\n");
            return 1;
        }

        if (seenIn.Count == 0)
        {
            Console.WriteLine("  It recognised nothing in any frame. On an empty scene that is correct; " +
                              "on a busy one\n  it is worth a look at 'config ai --try " + cam.Id + "'.\n");
            return 0;
        }

        Console.WriteLine($"  {"what it saw",-18} {"frames",6} {"of the time",12} {"best",8}   counts here");

        foreach (var (label, count) in seenIn.OrderByDescending(p => p.Value))
        {
            var top = best[label];

            var verdict = !ai.Wanted(label)
                ? "no - not a class this site asked for"
                : top < ai.Confidence
                    ? $"no - never reached the {ai.Confidence * 100:0}% floor"
                    : "yes";

            Console.WriteLine($"  {label,-18} {count,6} {Share(count, frames),12} {$"{top * 100:0}%",8}   {verdict}");
        }

        Console.WriteLine("\n  * marks a frame that would count. Everything in (brackets) was seen and " +
                          "filtered out,\n    either by the confidence floor or by the class list - which is " +
                          "what to look at\n    before changing either.\n");

        return 0;
    }

    private static string Share(int part, int whole) =>
        whole == 0 ? "0%" : $"{(double)part / whole * 100:0}%";

    // ------------------------------------------------------------------ the test harness

    /// <summary>
    /// A detector that detects nothing, for exercising the protocol without a model.
    ///
    /// <para>It exists because the property worth pinning is not "can this parse a line" - the
    /// self-test does that without a process - but <b>N frames in, N answers out over a real
    /// pipe</b>, which is the only thing keeping the two sides in step. There is no Python on this
    /// host and there deliberately never has to be, so the honest way to test that end to end is
    /// to be the other end.</para>
    ///
    /// <para>Not in the usage text. It is a test harness rather than a feature, and somebody
    /// finding it in the help would reasonably think OpenTrueView came with a detector.</para>
    /// </summary>
    private static async Task<int> StubAsync(AiFlags flags, CancellationToken ct)
    {
        var width = 416;
        var height = 416;

        if (flags.Value("size") is { } size)
        {
            var parts = size.Split(['x', 'X'], StringSplitOptions.TrimEntries);
            if (parts.Length == 2 && int.TryParse(parts[0], out var w) && int.TryParse(parts[1], out var h))
                (width, height) = (w, h);
        }

        var label = flags.Value("say");

        Console.WriteLine($$"""{"ready":true,"model":"stub","classes":1,"input":[{{width}},{{height}}]}""");
        Console.Out.Flush();

        var stdin = Console.OpenStandardInput();
        var frame = new byte[width * height * 3];

        while (!ct.IsCancellationRequested)
        {
            var got = 0;

            while (got < frame.Length)
            {
                var n = await stdin.ReadAsync(frame.AsMemory(got, frame.Length - got), ct);
                if (n == 0) return 0;
                got += n;
            }

            Console.WriteLine(label is null
                ? """{"d":[]}"""
                : $$"""{"d":[{"c":"{{label}}","p":0.9,"x":0.25,"y":0.25,"w":0.5,"h":0.5}]}""");

            Console.Out.Flush();
        }

        return 0;
    }

    // ------------------------------------------------------------------ odds and ends

    private static double Dbl(string value) =>
        double.TryParse(value, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var d)
            ? d
            : throw new ArgumentException($"'{value}' is not a number");

    /// <summary>Wraps prose to something a terminal can read, with a fixed indent.</summary>
    private static string Wrap(string text, string indent, int width = 88)
    {
        var lines = new List<string>();
        var line = indent;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > indent.Length && line.Length + 1 + word.Length > width)
            {
                lines.Add(line);
                line = indent;
            }

            line += line.Length > indent.Length ? " " + word : word;
        }

        if (line.Length > indent.Length) lines.Add(line);
        return string.Join("\n", lines);
    }

    public static void Usage() => Console.WriteLine("""
          config ai                             is an object classifier configured, and does it work
          config ai --models                    what to install, and the one licence not to use
          config ai --detector <command>        the program that classifies frames
                    [--args "<arguments>"] [--classes person,car] [--confidence 0.4]
                    [--size 416x416] [--fps 2] [--window 3]
          config ai --check                     start it and see whether it answers
          config ai --try <camera|picture>      put a real picture through it and show what it found
          config ai --off                       forget it. OpenTrueView does not need one
          detect <camera> [secs]                watch what it sees on one camera, live, with the
                                                scores it is filtering out as well as the ones it
                                                keeps - which is the only way to pick a floor
        """);

    /// <summary>
    /// A flag parser of its own, because this command's values are prose - a command line in
    /// <c>--args</c> genuinely can begin with a dash, and the shared one would eat it as a flag.
    /// </summary>
    private sealed class AiFlags
    {
        private static readonly string[] Settings =
            ["detector", "args", "classes", "confidence", "size", "fps", "window"];

        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public AiFlags(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--")) continue;

                var name = args[i][2..];

                // The value is whatever comes next, dash or no dash. "--args --model x.onnx" is
                // exactly what somebody will write and it has to survive.
                _values[name] = i + 1 < args.Length && !IsKnownFlag(args[i + 1])
                    ? args[++i]
                    : "";
            }
        }

        private static bool IsKnownFlag(string word) =>
            word.StartsWith("--") &&
            (Settings.Contains(word[2..], StringComparer.OrdinalIgnoreCase)
             || word[2..] is "check" or "try" or "off" or "models" or "stub" or "say");

        public bool Has(string name) => _values.ContainsKey(name);

        public string? Value(string name) =>
            _values.TryGetValue(name, out var v) && v.Length > 0 ? v : null;

        public bool AnySetting => Settings.Any(Has);
    }
}

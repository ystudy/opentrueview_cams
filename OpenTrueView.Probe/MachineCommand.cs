namespace OpenTrueView.Probe;

/// <summary>
/// The <c>machine</c> verb: what this host is doing and what OpenTrueView is costing it.
///
/// <para>On the command line as well as on a page because the interesting case is a host nobody
/// is sitting at. <c>--watch</c> is the soak's sampler, promoted: the whole of what that
/// twelve-hour CSV established - that nothing leaks, that memory settles below where it starts,
/// that the connection count does not move - is only visible over time, and a single reading
/// cannot show any of it.</para>
/// </summary>
public static class MachineCommand
{
    public static void Usage()
    {
        Console.WriteLine("""
          machine [--watch] [--every secs]     what this host is doing, and what OpenTrueView costs it
          machine --decode [--measure]         how this host is best off decoding footage for review
                                               --measure times every method against real footage
          machine --internet [listen-url]      what the internet sees this site as, and what a port
                            [--api]            --api prices an API-only binding (--api-urls),
                                               which exposes and is tested differently
                                               forward would expose - pass the web app's binding
                                               (e.g. https://0.0.0.0:5443) for the reachability half
        """);
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Exists() ? OpenTrueViewConfig.Load() : null;

        if (args.Contains("--decode")) return await DecodeAsync(config, args.Contains("--measure"), ct);

        if (args.Contains("--internet"))
            return await InternetAsync(args.Skip(1).FirstOrDefault(a => !a.StartsWith("--")),
                args.Contains("--api"), ct);

        var sampler = new MachineSampler();

        var every = TimeSpan.FromSeconds(
            Value(args, "--every") is { } s && double.TryParse(s, out var secs) && secs >= 1 ? secs : 5);

        if (!args.Contains("--watch"))
        {
            // Two samples a moment apart, because CPU is a rate and the first sample has nothing
            // to be a rate against. Cheaper than explaining a blank column.
            sampler.Sample(config);
            await Task.Delay(TimeSpan.FromMilliseconds(600), ct);

            Report(sampler.Sample(config));
            return 0;
        }

        Console.WriteLine($"\nSampling every {every.TotalSeconds:0.#}s. Ctrl+C to stop.");
        Console.WriteLine($"  cpu is share of this whole {Environment.ProcessorCount}-processor host, "
                          + "the same as Task Manager.\n");
        Console.WriteLine("  time      cpu%   host%   working   private  handles  threads  ffmpeg  conns  free GB");
        Console.WriteLine("  --------  -----  ------  --------  -------  -------  -------  ------  -----  -------");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var sample = sampler.Sample(config);

                // Summed across both processes, because the question at this altitude is what
                // OpenTrueView costs and not which half of it. `machine` on its own breaks it down.
                Console.WriteLine(
                    $"  {sample.At.LocalDateTime:HH:mm:ss}  " +
                    $"{(sample.CpuPercent is { } cpu ? $"{cpu / sample.Processors,4:0.0}%" : "    -")}  " +
                    $"{(sample.HostCpuPercent is { } hostCpu ? $"{hostCpu,5:0.0}%" : "     -")}  " +
                    $"{Mb(sample.Processes.Sum(p => p.WorkingSetBytes)),8}  " +
                    $"{Mb(sample.Processes.Sum(p => p.PrivateBytes)),7}  " +
                    $"{sample.Processes.Sum(p => p.Handles),7}  " +
                    $"{sample.Processes.Sum(p => p.Threads),7}  " +
                    $"{sample.FfmpegCount,6}  " +
                    $"{sample.Connections.Established,5}  " +
                    $"{FreeGb(sample),7:0}");

                await Task.Delay(every, ct);
            }
        }
        catch (OperationCanceledException)
        {
            Console.WriteLine("\nStopped.");
        }

        return 0;
    }

    private static void Report(MachineSample s)
    {
        Console.WriteLine($"\n{s.HostName}   {s.Os}");
        Console.WriteLine($"  {s.Processors} processors, up {Span(s.HostUptime)}");

        if (s.Memory.TotalBytes > 0)
            Console.WriteLine($"  memory        {Gb(s.Memory.UsedBytes)} of {Gb(s.Memory.TotalBytes)} used " +
                              $"({s.Memory.UsedPercent:0}%), {Gb(s.Memory.AvailableBytes)} available");

        Console.WriteLine("\n== OpenTrueView ==\n");

        // Which build this is, and whether it is the one recording. Printed above the process
        // table rather than as a column in it, because it is one fact about two things and the
        // interesting case is precisely when they disagree - a column would put the answer in a
        // row somebody is scanning past.
        Console.WriteLine($"  this build    {Build.Current.Describe()}");

        var against = Build.CompareTo(RecorderHeartbeat.Read());
        if (against.WorthSaying)
        {
            Console.WriteLine();
            foreach (var line in Wrap(against.Note, 72)) Console.WriteLine($"  !  {line}");
            Console.WriteLine();
        }

        if (s.Processes.Count == 0)
        {
            Console.WriteLine("  Nothing is running. Neither the recorder nor the web app is up.");
        }
        else
        {
            Console.WriteLine("  process         pid     cpu   working   private  handles  threads  up");
            Console.WriteLine("  --------------  ------  ----  --------  -------  -------  -------  --");

            foreach (var p in s.Processes)
                Console.WriteLine(
                    $"  {p.Name,-14}  {p.Pid,6}  " +
                    $"{(p.CpuPercent is { } c ? $"{c / s.Processors,3:0.0}%" : "   -")}  " +
                    $"{Mb(p.WorkingSetBytes),8}  {Mb(p.PrivateBytes),7}  " +
                    $"{p.Handles,7}  {p.Threads,7}  {(p.Uptime is { } u ? Span(u) : "?")}" +
                    (p.Self ? "   <- this command" : ""));

            // One column, and it is the share of the whole host - what Task Manager means by CPU.
            //
            // It has been three things. Share of one core, which is the honest engineering unit
            // and reads five times worse than the truth beside Task Manager; then both columns
            // with a footnote, which still led with the alarming one; and now the plain answer to
            // the plain question, with the per-core figure kept for the places that need to
            // compare between machines rather than put on screen beside a number it contradicts.
            // The host figure goes directly under the OpenTrueView one, because a percentage is only
            // large or small next to something. "OpenTrueView 4.4%" invites "of what, and is that a
            // lot"; "and the machine is at 9%" answers both without a sentence.
            if (s.HostCpuPercent is { } host)
                Console.WriteLine($"\n  whole machine   {host,4:0.0}%"
                                  + (s.OpenTrueViewShareOfHost is { } share
                                      ? $"   of which OpenTrueView is {(s.UnpricedProcesses > 0 ? "at least " : "")}{share:0}%"
                                      : ""));

            // WHAT IS NOT IN THAT NUMBER, SAID BESIDE IT RATHER THAN LEFT TO BE ASSUMED. A process
            // owned by another account can be seen and cannot be priced, so on any site whose
            // recorder runs as SYSTEM - which is any site that took the boot entry - the sum above
            // is the CLI that asked and nothing else. It read 1% on this host while the recorder
            // it was not counting held 356 MB and 37 threads. The row is there with a dash in the
            // cpu column, which is honest on its own; the total underneath it was not, because a
            // total does not look like it has anything missing.
            if (s.UnpricedProcesses > 0)
            {
                var them = s.UnpricedProcesses == 1 ? "one process" : $"{s.UnpricedProcesses} processes";
                Console.WriteLine(
                    $"\n  ! The cpu column is blank for {them} above, and they are not in that\n" +
                    "    total. They run as another account - SYSTEM, for anything started by the\n" +
                    "    boot entry - so this console can read their memory and is refused their\n" +
                    "    processor time. Try an elevated console, or read the machine page, which\n" +
                    "    runs as SYSTEM itself.");
            }

            // "Nothing is pinned to a core" was written as a fact and is one about this host only.
            // It is the answer to the question a surprising CPU figure prompts, so it is read off
            // the processes' own affinity now - and left unsaid where that could not be read,
            // rather than reassuring on no evidence.
            var pinned = s.Processes.Where(p => p.Cores is { } c && c < s.Processors).ToList();
            var affinity = pinned.Count == 0
                ? "\n  Nothing here is pinned: its threads run across all of them."
                : $"\n  ! {pinned[0].Name} ({pinned[0].Pid}) is allowed only {pinned[0].Cores} of them, "
                  + "which caps what it can do.";

            Console.WriteLine($"\n  cpu is the share of this whole {s.Processors}-processor host that OpenTrueView is "
                              + "using -\n  the same figure Task Manager shows, and not a share of one core."
                              + affinity);
        }

        // The only thing on this box that decodes anything, and much the most common answer to
        // "why is this machine busy".
        Console.WriteLine($"\n  ffmpeg        {(s.FfmpegCount == 0 ? "none running" : $"{s.FfmpegCount} running")}" +
                          (s.FfmpegCount > 0 ? $", {s.FfmpegCpuSeconds:0.0}s of CPU between them" : ""));
        Console.WriteLine("                thumbnails, the review page's frames and the pixel detectors. " +
                          "Nothing else here decodes.");

        Console.WriteLine($"\n== Connections ==   {s.Connections.Established} established\n");

        if (s.Connections.ByCamera.Count == 0)
        {
            Console.WriteLine("  None to any configured camera.");
        }
        else
        {
            Console.WriteLine("  camera      host              rtsp  other");
            Console.WriteLine("  ----------  ----------------  ----  -----");

            foreach (var c in s.Connections.ByCamera)
                Console.WriteLine($"  {c.Camera,-10}  {c.Host,-16}  {c.Rtsp,4}  {c.Http,5}");

            Console.WriteLine($"\n  {s.Connections.Other} to everything else on this machine.");
        }

        Console.WriteLine("""

              RTSP is the column a session leak shows up in, and the other one is split out
              because it is mostly noise: ONVIF and the snapshot path are HTTP, and another
              NVR sharing this machine usually holds an HTTP connection per camera too, so a
              raw count of three can be what a perfectly healthy camera looks like.

              OpenTrueView accounts for up to three RTSP per camera - two from `run`, one more
              while the wall is open - and anything else watching these cameras adds its own.
              Sustained above six is a leak, and a leak eventually costs recording frames
              rather than announcing itself.
            """);

        Console.WriteLine("\n== Volumes ==\n");

        // Two columns sized for "C:\" and "Vid1", which is what a Windows volume looks like. A
        // Linux mount point is the name *and* has no separate label, so the pair came out as
        // "/usr/lib/wsl/drivers /usr/lib/wsl/dr…" - the same path twice, the second copy
        // truncated. Found by running `machine` on Linux for the first time.
        var width = s.Volumes.Count == 0 ? 5 : Math.Clamp(s.Volumes.Max(v => v.Name.Length), 5, 28);

        foreach (var v in s.Volumes)
        {
            // A label earns its column only by saying something the name did not. On Linux
            // DriveInfo hands back the mount point for both.
            var label = string.Equals(v.Label, v.Name, StringComparison.OrdinalIgnoreCase)
                ? ""
                : Trim(v.Label, 16);

            Console.WriteLine(
                $"  {Trim(v.Name, width).PadRight(width)}  {label,-16}  {Gb(v.TotalBytes),9} total  " +
                $"{Gb(v.FreeBytes),9} free" +
                (string.Equals(v.Name, s.FootageVolume, StringComparison.OrdinalIgnoreCase) ? "   <- footage" : "") +
                (v.IsSystemDrive ? "   (system)" : ""));
        }

        if (s.Concerns is { Count: > 0 } concerns)
        {
            Console.WriteLine();
            foreach (var concern in concerns) Console.WriteLine($"  !  {concern}");
        }

        Console.WriteLine();
    }

    /// <summary>
    /// What the internet sees this site as, and what a raw port forward would expose. The console
    /// cannot know where the web app is listening - that is decided by <c>--urls</c> on the
    /// process - so the reachability half takes the binding as an argument or says whose question
    /// it is. The judgement and the wording live in <see cref="InternetExposure"/>, shared with
    /// the machine page, so the two surfaces cannot drift.
    /// </summary>
    private static async Task<int> InternetAsync(string? listenUrl, bool apiOnly, CancellationToken ct)
    {
        bool? exposed = null;
        bool? encrypted = null;
        int? port = null;

        if (listenUrl is not null)
        {
            if (!WebServerInfo.IsListenable(listenUrl))
            {
                Console.WriteLine($"\n'{listenUrl}' is not something the server can listen on, so there " +
                                  "is nothing to judge. It wants a scheme, a host and usually a port: " +
                                  "https://0.0.0.0:5443, https://+:5443.");
                return 1;
            }

            exposed = !WebExposure.IsLoopback(listenUrl);
            encrypted = listenUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
            port = WebServerInfo.PortOf(listenUrl);
        }

        Console.WriteLine("\n== From the internet ==\n");
        Console.WriteLine("  Asking a public STUN server what address this site shows the internet -");
        Console.WriteLine("  one small empty question; nothing about the site is in it.");

        var seen = await InternetExposure.DiscoverAsync(ct);
        var report = InternetExposure.Describe(exposed, encrypted, port, seen, apiOnly);

        Console.WriteLine(seen.Address is not null
            ? $"\n  public address   {seen.Address}   (as seen by {seen.Server})"
            : "");

        // A dynamic-DNS name outlives the address, so when the site has one it is the thing to
        // pair anything with - and whether it is right belongs beside the address it names.
        if (OpenTrueViewConfig.Exists() && OpenTrueViewConfig.Load().Ddns is { Configured: true } ddns)
        {
            var dnsSays = await DynamicDns.ResolveAsync(ddns.Hostname!, ct);

            Console.WriteLine($"  hostname         {ddns.Hostname} -> {dnsSays ?? "does not resolve"}" +
                (seen.Address is null ? "" :
                 dnsSays == seen.Address ? "   (right - use the name, it survives an IP change)"
                                         : "   (STALE - a running recorder corrects it within 10 minutes)"));
        }

        Console.WriteLine($"\n  {report.CanBeSaidFromHere}");

        if (report.TestUrl is not null)
            Console.WriteLine($"\n  the test, from a phone on mobile data:   {report.TestUrl}");

        Console.WriteLine("\n  What already stands:");
        foreach (var line in report.Standing) Console.WriteLine($"    - {line}");

        Console.WriteLine("\n  What a raw port forward would expose:");
        foreach (var line in report.Gaps) Console.WriteLine($"    ! {line}");

        Console.WriteLine($"\n  {report.Advice}");
        return 0;
    }

    /// <summary>
    /// What this host decodes review footage fastest with - and the measurement behind it, because
    /// the answer here is "software" and that only means anything with the numbers attached.
    /// </summary>
    private static async Task<int> DecodeAsync(OpenTrueViewConfig? config, bool measure, CancellationToken ct)
    {
        Console.WriteLine($"\nDecode verdict   {DecodeBench.ResolvePath()}");

        if (measure)
        {
            if (config is null)
            {
                Console.Error.WriteLine("\nNo config, so there is no archive to measure against. " +
                                        "Run 'config init' first.");
                return 1;
            }

            if (DecodeBench.HeaviestClip(config) is not { } clip)
            {
                Console.Error.WriteLine($"\nNothing recorded under {config.Storage.Root} yet. " +
                                        "This measures against real footage rather than a synthetic\n" +
                                        "file, because the codec and picture size these cameras produce are the whole question.");
                return 1;
            }

            Console.WriteLine($"\nMeasuring against {clip}");
            Console.WriteLine($"  {DecodeBench.Rounds} rounds each, first discarded as warm-up. " +
                              "A method that does not produce the run\n  it was asked for is timed doing nothing, " +
                              "so the frames are counted.\n");

            var measured = await DecodeBench.MeasureAsync(clip, say: Console.WriteLine, ct: ct);

            Console.WriteLine();
            DecodeBench.Save(measured);
            Print(measured);
            return 0;
        }

        if (DecodeBench.Pinned() is not { } verdict)
        {
            Console.WriteLine("""

                  Never measured on this host, so review decodes in software - which is the right
                  default rather than a fallback: it is the only method that cannot be several
                  times slower, and on the host this was written on it is also the fastest.

                  Measure it:  machine --decode --measure
                """);
            return 0;
        }

        Print(verdict);
        return 0;

        static void Print(DecodeVerdict v)
        {
            Console.WriteLine($"\n  measured      {v.At:yyyy-MM-dd HH:mm}  against {v.Codec} " +
                              $"{v.Width}x{v.Height}, runs of {v.Frames} frames\n");

            Console.WriteLine("  method      best     frames  ");
            Console.WriteLine("  ----------  -------  --------");

            foreach (var t in v.Timings.OrderBy(t => t.Usable ? t.Ms : int.MaxValue))
                Console.WriteLine($"  {t.Method,-10}  {t.Ms,5} ms  " +
                                  (t.Usable ? $"{t.Frames,6}" : $"  -   {t.Disqualified}"));

            Console.WriteLine();

            if (v.Use == DecodeMethod.Software.Name)
                Console.WriteLine("  Software. Nothing beat it by the " +
                                  $"{DecodeBench.WorthIt:P0} that would justify a second decode path\n" +
                                  "  which can stop working when a graphics driver changes.");
            else
                Console.WriteLine($"  Using {v.Use} - {v.Saving:P0} faster than software.");

            // Said only when it is true. A disqualified method that was also slower is just a
            // method that does not work here; the point worth making is the one that *won* the
            // timing by not doing the work, because that is what a benchmark without this check
            // would have recommended.
            var flattered = v.Timings.Where(t => !t.Usable)
                .Where(t => v.Baseline is { Ms: > 0 } b && t.Ms < b.Ms)
                .Select(t => t.Method)
                .ToList();

            if (flattered.Count > 0)
                Console.WriteLine($"\n  {string.Join(", ", flattered)} came back faster than software by not producing a\n" +
                                  "  picture at all. That is why the frames are counted rather than only the time.");

            Console.WriteLine();
        }
    }

    private static double FreeGb(MachineSample s) =>
        (s.Volumes.FirstOrDefault(v =>
             string.Equals(v.Name, s.FootageVolume, StringComparison.OrdinalIgnoreCase))
         ?? s.Volumes.FirstOrDefault())?.FreeBytes / 1024.0 / 1024 / 1024 ?? 0;

    private static string Mb(long bytes) => $"{bytes / 1024.0 / 1024:0} MB";
    /// <summary>
    /// Break a sentence across lines at word boundaries. Local rather than shared: the two other
    /// wraps in this codebase indent rather than fold, so folding them into one helper would mean
    /// a parameter deciding which of two behaviours a caller wanted, which is more to keep right
    /// than three small methods.
    /// </summary>
    private static IEnumerable<string> Wrap(string text, int width)
    {
        var line = new System.Text.StringBuilder();
        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > width)
            {
                yield return line.ToString();
                line.Clear();
            }
            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }
        if (line.Length > 0) yield return line.ToString();
    }

    private static string Gb(long bytes) => $"{bytes / 1024.0 / 1024 / 1024:0.0} GB";
    private static string Trim(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "…";

    private static string Span(TimeSpan t) =>
        t.TotalDays >= 1 ? $"{(int)t.TotalDays}d {t.Hours}h"
        : t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes}m"
        : $"{(int)t.TotalMinutes}m";

    private static string? Value(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        return at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith('-') ? args[at + 1] : null;
    }
}

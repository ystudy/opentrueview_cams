namespace CamWatch.Probe;

/// <summary>
/// The <c>machine</c> verb: what this host is doing and what CamWatch is costing it.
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
          machine [--watch] [--every secs]     what this host is doing, and what CamWatch costs it
        """);
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var config = CamWatchConfig.Exists() ? CamWatchConfig.Load() : null;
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

        Console.WriteLine($"\nSampling every {every.TotalSeconds:0.#}s. Ctrl+C to stop.\n");
        Console.WriteLine("  time      cpu%    working   private  handles  threads  ffmpeg  conns  free GB");
        Console.WriteLine("  --------  ------  --------  -------  -------  -------  ------  -----  -------");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var sample = sampler.Sample(config);

                // Summed across both processes, because the question at this altitude is what
                // CamWatch costs and not which half of it. `machine` on its own breaks it down.
                Console.WriteLine(
                    $"  {sample.At.LocalDateTime:HH:mm:ss}  " +
                    $"{(sample.CpuPercent is { } cpu ? $"{cpu,5:0.0}%" : "     -")}  " +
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

        Console.WriteLine("\n== CamWatch ==\n");

        if (s.Processes.Count == 0)
        {
            Console.WriteLine("  Nothing is running. Neither the recorder nor the web app is up.");
        }
        else
        {
            Console.WriteLine("  process         pid     cpu%   working   private  handles  threads  up");
            Console.WriteLine("  --------------  ------  -----  --------  -------  -------  -------  --");

            foreach (var p in s.Processes)
                Console.WriteLine(
                    $"  {p.Name,-14}  {p.Pid,6}  " +
                    $"{(p.CpuPercent is { } c ? $"{c,4:0.0}%" : "    -")}  " +
                    $"{Mb(p.WorkingSetBytes),8}  {Mb(p.PrivateBytes),7}  " +
                    $"{p.Handles,7}  {p.Threads,7}  {(p.Uptime is { } u ? Span(u) : "?")}" +
                    (p.Self ? "   <- this command" : ""));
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

              RTSP is the column a session leak shows up in, and it is split out because the
              other one is noise: Blue Iris holds two RTSP sessions per camera *and* an HTTP
              one, so a raw count of three is what a perfectly healthy camera looks like here.
              Expect up to five RTSP - two from Blue Iris, two from `run`, one while the wall
              is open. Sustained more than that is a leak, and a leak on this fleet eventually
              costs recording frames rather than announcing itself.
            """);

        Console.WriteLine("\n== Volumes ==\n");

        foreach (var v in s.Volumes)
            Console.WriteLine(
                $"  {v.Name,-5} {Trim(v.Label, 16),-16}  {Gb(v.TotalBytes),9} total  " +
                $"{Gb(v.FreeBytes),9} free" +
                (string.Equals(v.Name, s.FootageVolume, StringComparison.OrdinalIgnoreCase) ? "   <- footage" : "") +
                (v.IsSystemDrive ? "   (system)" : ""));

        if (s.Concerns is { Count: > 0 } concerns)
        {
            Console.WriteLine();
            foreach (var concern in concerns) Console.WriteLine($"  !  {concern}");
        }

        Console.WriteLine();
    }

    private static double FreeGb(MachineSample s) =>
        (s.Volumes.FirstOrDefault(v =>
             string.Equals(v.Name, s.FootageVolume, StringComparison.OrdinalIgnoreCase))
         ?? s.Volumes.FirstOrDefault())?.FreeBytes / 1024.0 / 1024 / 1024 ?? 0;

    private static string Mb(long bytes) => $"{bytes / 1024.0 / 1024:0} MB";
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

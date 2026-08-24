using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace OpenTrueView.Probe;

/// <summary>One OpenTrueView process, as the machine sees it.</summary>
public sealed record ProcessSample(
    string Name,
    int Pid,
    long WorkingSetBytes,
    long PrivateBytes,
    int Handles,
    int Threads,
    double? CpuSeconds,
    DateTimeOffset? Started)
{
    /// <summary>
    /// Share of one core since the previous sample, or null on the first one. Null rather than
    /// zero: "not measured yet" and "idle" are different, and a page that draws them the same way
    /// says a busy recorder is asleep for the first second after it opens.
    /// </summary>
    public double? CpuPercent { get; init; }

    /// <summary>
    /// Whether this is the process doing the sampling. Worth saying: `machine` on the command line
    /// is itself an OpenTrueView.Probe, so without this the reader sees a row claiming the recorder has
    /// been up for no time at all and is using 33 MB.
    /// </summary>
    public bool Self { get; init; }

    /// <summary>
    /// How many logical processors this process is actually allowed to run on, or null where the
    /// affinity could not be read. Measured rather than assumed: the machine page answers "are we
    /// only using one core" with it, and the honest answer is a number read off the process, not a
    /// sentence written on a 24-processor host that would be wrong on a four-core one.
    /// </summary>
    public int? Cores { get; init; }

    public TimeSpan? Uptime => Started is { } s ? DateTimeOffset.Now - s : null;
}

/// <summary>Established TCP connections, split the way an RTSP session leak would show up.</summary>
public sealed record ConnectionSample(int Established, List<CameraConnections> ByCamera, int Other);

/// <param name="Rtsp">Connections to 554 or 8554 - the ones that carry video, and the ones a leak is made of.</param>
/// <param name="Http">Everything else to that camera: ONVIF, the snapshot path, its own web UI.</param>
public sealed record CameraConnections(string Camera, string Host, int Rtsp, int Http)
{
    public int Count => Rtsp + Http;
}

public sealed record MemorySample(long TotalBytes, long AvailableBytes)
{
    public long UsedBytes => TotalBytes - AvailableBytes;
    public double UsedPercent => TotalBytes > 0 ? 100.0 * UsedBytes / TotalBytes : 0;
}

public sealed record MachineSample(
    DateTimeOffset At,
    string HostName,
    string Os,
    int Processors,
    TimeSpan HostUptime,
    MemorySample Memory,
    List<ProcessSample> Processes,
    int FfmpegCount,
    double FfmpegCpuSeconds,
    ConnectionSample Connections,
    List<VolumeInfo> Volumes,
    string? FootageVolume)
{
    /// <summary>
    /// What OpenTrueView is using, as a share of <b>one core</b> - the sum of its processes.
    ///
    /// Both surfaces divide this by <see cref="Processors"/> before showing it, because what a
    /// reader wants is the figure Task Manager shows. It is kept in per-core units here because
    /// that is what the processes report and what every soak measurement in CLAUDE.md is quoted
    /// in; converting at the point of display keeps one definition rather than two.
    /// </summary>
    public double? CpuPercent => Processes.Any(p => p.CpuPercent is not null)
        ? Processes.Sum(p => p.CpuPercent ?? 0)
        : null;

    /// <summary>
    /// OpenTrueView processes this account can see but may not price - another account's, so their
    /// CPU time is refused. Their memory, handles and threads are all readable; only the cost is
    /// not.
    ///
    /// <para><b>It exists because the sum above would otherwise be a smaller number under the same
    /// name.</b> On any site whose recorder runs as SYSTEM - which is any site that took the boot
    /// entry, and is the arrangement this whole project recommends - an ordinary console can see
    /// the recorder and cannot read its processor time. Summing what is left and labelling it
    /// "what OpenTrueView is using" is the shape this file has paid for more than any other: a
    /// figure correct about what it measured and silent about the question it is read for. So the
    /// count is published, and both surfaces say so beside the number rather than quietly
    /// understating it.</para>
    ///
    /// <para>Zero is the ordinary answer, and is what an elevated console sees.</para>
    /// </summary>
    public int UnpricedProcesses => Processes.Count(p => p.CpuSeconds is null);

    /// <summary>
    /// What the <b>whole machine</b> is doing, 0-100, already a share of every processor - so
    /// unlike <see cref="CpuPercent"/> it is not divided by anything before it is shown.
    ///
    /// Null until two samples have been taken, and on a host where neither <c>GetSystemTimes</c>
    /// nor <c>/proc/stat</c> answers. Null rather than zero, for the reason the process figure
    /// gives: an idle machine and an unmeasured one must not draw the same.
    /// </summary>
    public double? HostCpuPercent { get; init; }

    /// <summary>
    /// OpenTrueView's share of everything running, or null when either half is unknown. What somebody
    /// actually means by "is OpenTrueView heavy" - 1.9% of a host that is at 8% is a quarter of the
    /// work being done, and the same 1.9% on a host at 80% is a rounding error.
    /// </summary>
    public double? OpenTrueViewShareOfHost =>
        CpuPercent is { } ours && HostCpuPercent is { } host && host > 0.05 && Processors > 0
            ? Math.Clamp(100.0 * (ours / Processors) / host, 0, 100)
            : null;

    /// <summary>Things worth a person's attention. Empty is the normal state and says so.</summary>
    public List<string> Concerns
    {
        get
        {
            var concerns = new List<string>();

            if (Memory.TotalBytes > 0 && Memory.UsedPercent > 92)
                concerns.Add($"memory is {Memory.UsedPercent:0}% used - the recorder holds a pre-roll " +
                             "buffer per camera and is the first thing that will suffer");

            foreach (var volume in Volumes.Where(v => v.FreeBytes < 20L * 1024 * 1024 * 1024))
                concerns.Add($"{volume.Name} has {volume.FreeBytes / 1024.0 / 1024 / 1024:0.0} GB free");

            // The number this whole panel exists for, and it counts RTSP only.
            //
            // The first version counted every connection and would have been wrong on day one:
            // Blue Iris holds two RTSP sessions per camera *and* an HTTP one, so twelve of the
            // fourteen show three connections while sitting perfectly healthy. A panel that
            // shouted about that would have been turned off within a week. What a leak is made of
            // is RTSP: two from Blue Iris, up to two from `run`, one more while the wall is open.
            foreach (var camera in Connections.ByCamera.Where(c => c.Rtsp > 6))
                concerns.Add($"{camera.Camera} is carrying {camera.Rtsp} RTSP sessions from this host - " +
                             "more than the recorder, the wall and one other NVR together should need");

            return concerns;
        }
    }
}

/// <summary>
/// What this machine is doing, and what OpenTrueView is costing it.
///
/// <para><b>This is mostly a promotion rather than a new measurement.</b> The soak on
/// 2026-08-19 sampled working set, private bytes, handles, threads, established connections and
/// CPU once a minute for twelve hours, and everything it established about this system - that
/// nothing leaks, that memory ends below where it starts, that the connection count never moved
/// off 37 - came out of that one CSV. It was throwaway harness code, and the numbers it produced
/// are the numbers an operator wants on any ordinary day. <c>soak-2026-08-19/samples.csv</c> is
/// the shape this follows.</para>
///
/// <para><b>The connection count is the number worth watching</b>, and it is split per camera
/// here rather than left as a total. A total of 37 is meaningless without knowing that fourteen
/// cameras carry two or three each; the same total with nine on one camera is an RTSP session
/// leak, and a leak is the failure this fleet punishes - the Reolinks replay stale sessions onto
/// the newest connection, which the recorder now defends against but should never have to.</para>
///
/// <para><b>Both processes, because they are different questions.</b> The web app restarts
/// whenever somebody restarts it; the recorder runs for months and is the one whose handle count
/// means something. Sampling only ourselves would report the healthy half.</para>
/// </summary>
public sealed class MachineSampler
{
    /// <summary>The process names OpenTrueView runs under. Matched without extension, as Windows reports them.</summary>
    private static readonly string[] Ours = ["OpenTrueView.Probe", "OpenTrueView.Web"];

    private readonly Dictionary<int, (double CpuSeconds, DateTimeOffset At)> _previous = new();
    private readonly Lock _gate = new();

    /// <summary>Ticks from the last host-wide reading, for the same reason process CPU keeps one.</summary>
    private (ulong Busy, ulong Total)? _hostTicks;

    /// <summary>
    /// What the whole machine is doing, measured between calls the same way process CPU is.
    ///
    /// It exists so the OpenTrueView figure has something to be read against. On its own "OpenTrueView is
    /// using 1.9%" invites the question "of what, and is that a lot" - and the answer is next to
    /// it: the host is at 8%, so OpenTrueView is about a quarter of what is running. That comparison
    /// is the whole reason the number was confusing in the first place.
    /// </summary>
    private double? HostCpu()
    {
        var ticks = HostCpuTicks();
        if (ticks is not { } now) return null;

        double? percent = null;

        if (_hostTicks is { } last && now.Total > last.Total)
        {
            var total = now.Total - last.Total;
            var busy = now.Busy >= last.Busy ? now.Busy - last.Busy : 0;

            // Same guard as the per-process figure: too small an interval divides by nearly
            // nothing. Ticks rather than seconds here, and a hundred of them is a millisecond of
            // one core - far below any interval this is sampled at.
            if (total > 100) percent = Math.Clamp(100.0 * busy / total, 0, 100);
        }

        _hostTicks = now;
        return percent;
    }

    /// <summary>
    /// Take a sample. CPU percent is measured against the previous call, so the first sample of a
    /// session reports null rather than a number derived from process start - a recorder that has
    /// been up for a month would otherwise report its lifetime average as its current load.
    /// </summary>
    public MachineSample Sample(OpenTrueViewConfig? config = null)
    {
        var now = DateTimeOffset.Now;
        var processes = new List<ProcessSample>();
        var ffmpegCount = 0;
        var ffmpegCpu = 0.0;

        foreach (var process in Snapshot())
        {
            using (process)
            {
                try
                {
                    // FFmpeg is counted rather than listed. It is the only thing on this box that
                    // decodes anything - thumbnails, the review page's frame server, the pixel
                    // detectors - and they come and go by the second, so a list of them would be
                    // stale before it rendered. How many are running is the useful fact, and it is
                    // the answer to "why is this machine busy" more often than anything else here.
                    if (process.ProcessName.Equals("ffmpeg", StringComparison.OrdinalIgnoreCase))
                    {
                        ffmpegCount++;
                        try { ffmpegCpu += process.TotalProcessorTime.TotalSeconds; } catch { }
                        continue;
                    }

                    if (!Ours.Contains(process.ProcessName, StringComparer.OrdinalIgnoreCase)) continue;

                    processes.Add(Measure(process, now));
                }
                catch
                {
                    // A process that exits while it is being read throws on every property. It is
                    // gone; that is the answer, not an error.
                    //
                    // THAT DIAGNOSIS WAS WRONG FOR A YEAR AND IS WHY THE BUG ABOVE WENT UNSEEN.
                    // It is not the only reason a property throws: a process owned by another
                    // account refuses some of them permanently, and it was this catch - reading
                    // "access denied" as "already exited" - that made the recorder and the web app
                    // silently vanish from the panel rather than show up wrong. Everything inside
                    // Measure that can be refused is guarded individually now, so what reaches
                    // here really is a process that went away. Do not widen it back: a catch that
                    // swallows two unrelated failures reports the harmless one.
                }
            }
        }

        var volumes = StorageTarget.Volumes();

        return new MachineSample(
            now,
            Environment.MachineName,
            RuntimeInformation.OSDescription,
            Environment.ProcessorCount,
            TimeSpan.FromMilliseconds(Environment.TickCount64),
            PhysicalMemory(),
            processes.OrderBy(p => p.Name, StringComparer.OrdinalIgnoreCase).ToList(),
            ffmpegCount,
            ffmpegCpu,
            Connections(config),
            volumes,
            FootageVolume(config, volumes))
        {
            HostCpuPercent = HostCpu()
        };
    }

    private static IEnumerable<Process> Snapshot()
    {
        try { return Process.GetProcesses(); }
        catch { return []; }
    }

    private ProcessSample Measure(Process process, DateTimeOffset now)
    {
        // GUARDED, AND IT WAS NOT UNTIL 2026-08-23, WHICH COST THIS PANEL BOTH LIVE PROCESSES.
        // TotalProcessorTime needs PROCESS_QUERY_INFORMATION and is refused for a process owned by
        // another account, exactly as StartTime below it is - and since both live processes moved
        // to SYSTEM on 2026-08-22, that is the recorder and the web app. Unguarded and first in
        // this method, it threw before anything else could be read, and the caller's catch filed
        // the whole process under "it exited". So `machine` reported OpenTrueView at 1% of this
        // host while measuring nothing but the throwaway CLI that had asked, with a 411 MB
        // recorder and a web app invisible beside it. Three neighbours here were already guarded
        // for this precise reason; this one was not, and it was the one that ran first.
        double? cpuSeconds = null;
        try { cpuSeconds = process.TotalProcessorTime.TotalSeconds; }
        catch { /* another account's process. We can see it; we may not price it. */ }

        DateTimeOffset? started = null;
        try { started = process.StartTime; } catch { /* a process we may not query that far */ }

        double? percent = null;

        lock (_gate)
        {
            if (cpuSeconds is { } seconds)
            {
                if (_previous.TryGetValue(process.Id, out var last))
                {
                    var elapsed = (now - last.At).TotalSeconds;

                    // A sample taken immediately after another divides by very nearly nothing and
                    // reports a number in the thousands. Below a quarter second, say nothing.
                    if (elapsed >= 0.25)
                        percent = Math.Max(0, 100.0 * (seconds - last.CpuSeconds) / elapsed);
                }

                _previous[process.Id] = (seconds, now);
            }
        }

        return new ProcessSample(
            process.ProcessName,
            process.Id,
            process.WorkingSet64,
            process.PrivateMemorySize64,
            SafeHandles(process),
            process.Threads.Count,
            cpuSeconds,
            started)
        {
            CpuPercent = percent,
            Self = process.Id == Environment.ProcessId,
            Cores = AffinityCores(process)
        };
    }

    /// <summary>
    /// How many logical processors this process may be scheduled on, from its affinity mask.
    ///
    /// Best-effort in every direction: a process we are not allowed to query, and a platform with
    /// no such notion, both answer null rather than guessing. A wrong number here would answer
    /// exactly the question somebody asks when a CPU figure looks odd - "are we pinned to one
    /// core?" - and answer it confidently.
    /// </summary>
    private static int? AffinityCores(Process process)
    {
        // Guarded rather than merely caught. It is a real platform difference - macOS has no
        // per-process affinity to read at all - and the analyser is right to say so: an
        // unguarded call is a warning today and a wrong answer on the platform that grows one.
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux()) return null;

        try { return System.Numerics.BitOperations.PopCount((ulong)(long)process.ProcessorAffinity); }
        catch { return null; }
    }

    private static int SafeHandles(Process process)
    {
        try { return process.HandleCount; }
        catch { return 0; }
    }

    /// <summary>
    /// Established TCP connections, attributed to a camera where the far end is one.
    ///
    /// <para>Read from the machine's own table rather than counted in <see cref="RtspClient"/>,
    /// deliberately: a leak is by definition a session <i>we</i> have lost track of, so a counter
    /// kept by the code that opens them cannot see it. Blue Iris's connections are on this list
    /// too, and that is correct - the question an operator has is how much this fleet is carrying,
    /// not how much of it is ours.</para>
    /// </summary>
    private static ConnectionSample Connections(OpenTrueViewConfig? config)
    {
        IPEndPoint[] remote;

        try
        {
            remote = IPGlobalProperties.GetIPGlobalProperties()
                .GetActiveTcpConnections()
                .Where(c => c.State == TcpState.Established)
                .Select(c => c.RemoteEndPoint)
                .ToArray();
        }
        catch
        {
            return new ConnectionSample(0, [], 0);
        }

        var byCamera = new List<CameraConnections>();
        var attributed = 0;

        foreach (var camera in config?.Cameras ?? [])
        {
            if (!IPAddress.TryParse(camera.Host, out var address)) continue;

            var mine = remote.Where(e => e.Address.Equals(address)).ToList();
            if (mine.Count == 0) continue;

            attributed += mine.Count;

            var rtsp = mine.Count(e => e.Port is 554 or 8554);
            byCamera.Add(new CameraConnections(camera.Id, camera.Host, rtsp, mine.Count - rtsp));
        }

        return new ConnectionSample(
            remote.Length,
            byCamera.OrderByDescending(c => c.Rtsp).ThenByDescending(c => c.Count)
                .ThenBy(c => c.Camera, StringComparer.OrdinalIgnoreCase).ToList(),
            remote.Length - attributed);
    }

    /// <summary>
    /// Which of the volumes on this host the footage is actually being written to - the one the
    /// panel marks <c>&lt;- footage</c>.
    ///
    /// It was <see cref="Path.GetPathRoot"/>, which is the drive letter on Windows and <c>/</c>
    /// for everything on Linux - so on Linux the marker would sit against the root filesystem
    /// however the footage volume was mounted, which is exactly backwards on the one host shape
    /// where footage is certain to be on a mount of its own.
    ///
    /// The longest mount point that contains the path is the right answer on both, and it needs
    /// no drive-letter parsing: on Windows the candidates are drive roots, so it reduces to the
    /// same answer it always gave. Longest wins because <c>/</c> is a prefix of everything.
    /// </summary>
    internal static string? FootageVolume(OpenTrueViewConfig? config, List<VolumeInfo> volumes)
    {
        if (config is null) return null;

        try
        {
            var root = Path.GetFullPath(config.Storage.Root);

            // No match at all - a UNC share, or a volume DriveInfo declined to enumerate. Fall
            // back to what this used to answer rather than marking nothing.
            return MountFor(root, volumes.Select(v => v.Name)) ?? Path.GetPathRoot(root);
        }
        catch { return null; }
    }

    /// <summary>
    /// The longest of <paramref name="mountPoints"/> that contains <paramref name="fullPath"/>,
    /// or null. Split out from <see cref="FootageVolume"/> so it can be checked against
    /// Linux-shaped paths on a host that has none.
    /// </summary>
    internal static string? MountFor(string fullPath, IEnumerable<string> mountPoints) =>
        mountPoints
            .Where(m => Contains(m, fullPath))
            .OrderByDescending(m => m.Length)
            .FirstOrDefault();

    /// <summary>
    /// Whether a mount point contains a path. The boundary is checked rather than left to
    /// <c>StartsWith</c>, or <c>/var</c> would claim <c>/variable</c> - and both separators are
    /// accepted, so this answers the same way whichever platform's paths it is handed.
    /// </summary>
    private static bool Contains(string mount, string path)
    {
        if (mount.Length == 0) return false;

        var comparison = OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        // A mount point that already ends in a separator - every Windows drive root, and "/" -
        // is its own boundary.
        var last = mount[^1];
        if (last is '/' or '\\') return path.StartsWith(mount, comparison);

        return path.Equals(mount, comparison)
               || path.StartsWith(mount + '/', comparison)
               || path.StartsWith(mount + '\\', comparison);
    }

    // ------------------------------------------------------------------ physical memory

    /// <summary>
    /// How much RAM this machine has and how much of it is free.
    ///
    /// <para>By P/Invoke rather than by adding <c>System.Management</c>, for the same reason
    /// <see cref="Secret"/> reaches DPAPI that way: it is about twenty lines and it holds the
    /// zero-NuGet line. There is no managed API for available physical memory - the GC's own
    /// figures describe the heap and the process, not the box.</para>
    ///
    /// <para>Off Windows the same two numbers come out of <c>/proc/meminfo</c>, which needs no
    /// P/Invoke at all. <c>MemAvailable</c> rather than <c>MemFree</c>: free memory on a Linux
    /// box that has been up a while is close to zero because the page cache has taken the rest,
    /// and reporting that as "39 MB free" on a machine with 60 GB of reclaimable cache would be
    /// a panel that cries wolf on every healthy NVR.</para>
    /// </summary>
    private static MemorySample PhysicalMemory()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };

                if (GlobalMemoryStatusEx(ref status))
                    return new MemorySample((long)status.ullTotalPhys, (long)status.ullAvailPhys);
            }
            else if (File.Exists("/proc/meminfo"))
            {
                return ParseMemInfo(File.ReadAllLines("/proc/meminfo"));
            }
        }
        catch
        {
            // Reported as unknown below rather than thrown: a machine panel that will not
            // render because one row is unavailable is worse than one missing a row.
        }

        return new MemorySample(0, 0);
    }

    /// <summary>
    /// The two lines worth having out of <c>/proc/meminfo</c>. Separated from the file read so
    /// the self-test can hand it a real body on a host that has no such file.
    ///
    /// The unit is on every line and it is always <c>kB</c> in practice, but it is read rather
    /// than assumed - a value taken as kB when it was bytes would report a 64 GB machine as
    /// having 64 TB, and nothing downstream would object.
    /// </summary>
    internal static MemorySample ParseMemInfo(IEnumerable<string> lines)
    {
        long total = 0, available = 0;

        foreach (var line in lines)
        {
            var colon = line.IndexOf(':');
            if (colon < 0) continue;

            var key = line[..colon];
            if (key is not ("MemTotal" or "MemAvailable")) continue;

            var parts = line[(colon + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0 || !long.TryParse(parts[0], out var value)) continue;

            var scale = parts.Length > 1 ? parts[1].ToLowerInvariant() switch
            {
                "kb" => 1024L,
                "mb" => 1024L * 1024,
                "gb" => 1024L * 1024 * 1024,
                _ => 1L
            } : 1L;

            if (key == "MemTotal") total = value * scale;
            else available = value * scale;
        }

        // MemAvailable arrived in Linux 3.14. On anything older there is no honest answer to
        // "how much could a process actually get", so the row reads unknown rather than
        // substituting MemFree, which understates it by the whole page cache.
        return total > 0 && available > 0 ? new MemorySample(total, available) : new MemorySample(0, 0);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);

    // ------------------------------------------------------------------ whole-host CPU

    /// <summary>
    /// Busy and total processor ticks for the whole machine, or null where neither source is
    /// available. Two consecutive readings give the host's CPU usage.
    ///
    /// <para><b>Why not a PerformanceCounter.</b> <c>"Processor", "% Processor Time", "_Total"</c>
    /// is the obvious way to do this on Windows and it needs the
    /// <c>System.Diagnostics.PerformanceCounter</c> package, which would be this project's first
    /// NuGet dependency for a number two OS calls already hold. <c>GetSystemTimes</c> is in
    /// kernel32 and is reached the same way DPAPI and <c>GlobalMemoryStatusEx</c> are.</para>
    ///
    /// <para>Off Windows the same two numbers are the first line of <c>/proc/stat</c>, where idle
    /// is the fourth field and iowait the fifth. <b>iowait counts as idle</b>, because a core
    /// waiting on a disk is not doing work - and on an NVR writing several megabytes a second
    /// that is not a rounding error.</para>
    /// </summary>
    private static (ulong Busy, ulong Total)? HostCpuTicks()
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!GetSystemTimes(out var idle, out var kernel, out var user)) return null;

                // Windows counts idle inside kernel, so kernel+user is the total and the busy
                // part is that less idle. Adding all three would overstate the total and quietly
                // report a busy machine as calm.
                var idleTicks = idle.Value;
                var total = kernel.Value + user.Value;

                return total <= idleTicks ? (0, total) : (total - idleTicks, total);
            }

            if (File.Exists("/proc/stat"))
            {
                var first = File.ReadLines("/proc/stat").FirstOrDefault();
                if (first is null || !first.StartsWith("cpu ")) return null;

                var fields = first.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                ulong total = 0, idle = 0;

                for (var i = 1; i < fields.Length; i++)
                {
                    if (!ulong.TryParse(fields[i], out var v)) continue;
                    total += v;
                    if (i is 4 or 5) idle += v;   // idle, iowait
                }

                return total == 0 ? null : (total - idle, total);
            }
        }
        catch { /* a reading nobody can take is not an error, it is a blank tile */ }

        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;

        public ulong Value => ((ulong)High << 32) | Low;
    }

    [SupportedOSPlatform("windows")]
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FileTime idle, out FileTime kernel, out FileTime user);
}

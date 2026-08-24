using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>One point on the trend. Deliberately small - a page draws these, it does not read them.</summary>
public sealed record MachinePoint(
    DateTimeOffset At,
    double? CpuPercent,
    long WorkingSetBytes,
    int Handles,
    int Threads,
    int Ffmpeg,
    int Rtsp,
    int Established,
    long FreeBytes,

    /// <summary>The whole host, so the tile beside OpenTrueView has a trend line too.</summary>
    double? HostCpuPercent = null);

/// <summary>
/// Samples the host on a timer and keeps an hour of it.
///
/// <para><b>Why a background timer rather than sampling per request.</b> Everything the soak
/// established about this system - that nothing leaks, that memory ends below where it starts,
/// that the connection count never moves - is a statement about a <i>trend</i>, and none of it is
/// visible in a single reading. If the page sampled only while somebody was looking at it, the
/// answer to "was it doing that an hour ago" would always be "nobody knows". So it samples whether
/// or not anyone is watching, and the panel is populated the moment it opens.</para>
///
/// <para>An hour at ten seconds is 360 points of nine numbers, which is nothing. Longer belongs to
/// <c>machine --watch</c> on the command line, or to a real time-series store if this ever needs
/// one - and the honest position is that a fourteen-camera property does not.</para>
///
/// <para>Sampling is also what makes the CPU column mean anything: it is a rate between two
/// readings, so a panel with no history has no CPU figure to show on its first frame.</para>
/// </summary>
public sealed class MachineMonitor : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    public const int Keep = 360;

    private readonly MachineSampler _sampler = new();
    private readonly Queue<MachinePoint> _history = new();
    private readonly Lock _gate = new();
    private readonly Timer _timer;

    private MachineSample? _latest;

    public MachineMonitor()
    {
        _timer = new Timer(_ => Tick(), null, TimeSpan.Zero, Interval);
    }

    /// <summary>The most recent full sample, taking one now if the timer has not fired yet.</summary>
    public MachineSample Latest()
    {
        lock (_gate)
        {
            if (_latest is { } known) return known;
        }

        Tick();

        lock (_gate)
        {
            return _latest!;
        }
    }

    public List<MachinePoint> History()
    {
        lock (_gate) return _history.ToList();
    }

    private void Tick()
    {
        try
        {
            // Re-read each tick rather than captured once: the storage root and the camera list
            // can both change under a running server, and a monitor that kept reporting the
            // volume the footage used to be on would be worse than one that reported nothing.
            // The memo answers within a second of a change, which is well inside a 10s tick.
            var config = ConfigDirectory.Current;
            var sample = _sampler.Sample(config);

            var free = sample.Volumes
                .FirstOrDefault(v => string.Equals(v.Name, sample.FootageVolume, StringComparison.OrdinalIgnoreCase))
                ?.FreeBytes ?? 0;

            var point = new MachinePoint(
                sample.At,
                sample.CpuPercent,
                sample.Processes.Sum(p => p.WorkingSetBytes),
                sample.Processes.Sum(p => p.Handles),
                sample.Processes.Sum(p => p.Threads),
                sample.FfmpegCount,
                sample.Connections.ByCamera.Sum(c => c.Rtsp),
                sample.Connections.Established,
                free,
                sample.HostCpuPercent);

            lock (_gate)
            {
                _latest = sample;
                _history.Enqueue(point);
                while (_history.Count > Keep) _history.Dequeue();
            }
        }
        catch
        {
            // A monitoring thread that can bring the server down is a worse thing than a gap in a
            // graph. The next tick tries again.
        }
    }

    public void Dispose() => _timer.Dispose();
}

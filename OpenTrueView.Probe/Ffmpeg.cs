using System.Diagnostics;

namespace OpenTrueView.Probe;

/// <summary>Where FFmpeg is, and - separately - who can start it.</summary>
public sealed record FfmpegProbe
{
    /// <summary>The process that asked could start it. Measured by starting it, never by looking.</summary>
    public bool Resolvable { get; init; }

    /// <summary>What went wrong, when it did.</summary>
    public string? Failure { get; init; }

    /// <summary>The build, out of the first line of <c>ffmpeg -version</c>.</summary>
    public string? Version { get; init; }

    /// <summary>Where the search found it, for reporting only. Null when nothing was found.</summary>
    public string? Path { get; init; }

    /// <summary>
    /// The copy a service would start, which is not always the copy the caller would.
    ///
    /// <para>They differ whenever both a machine-wide install and one in a user profile exist -
    /// which is the ordinary state of a host somebody has just repaired, and this one. Reporting
    /// only <see cref="Path"/> would name a binary the recorder never runs, at a version it may
    /// not share, next to a verdict about the recorder. Two answers to two questions, both true,
    /// and one of them the wrong one to print.</para>
    /// </summary>
    public string? ServicePath { get; init; }

    /// <summary>Two installs, and a service uses the other one.</summary>
    public bool DifferentCopies =>
        ServicePath is { Length: > 0 } s && Path is { Length: > 0 } p
        && !string.Equals(s, p, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal);

    /// <summary>
    /// Whether an account that gets none of this user's environment - SYSTEM, which is what both
    /// start-up tasks run as - would find it.
    ///
    /// <para>Null off Windows, where there is no user/machine split to answer: a systemd unit is
    /// handed whatever <c>PATH</c> the unit and the manager give it, and guessing at that from
    /// inside a process the unit did not start would be a confident answer to a question this
    /// cannot see. The same restraint <see cref="HostFirewall"/> shows about never claiming a
    /// port is open.</para>
    /// </summary>
    public bool? ForAService { get; init; }

    /// <summary>
    /// The one state that reads as working and is not: this console can start FFmpeg and a
    /// service cannot. It is what happened here on 2026-08-22.
    /// </summary>
    public bool OnlyForMe => Resolvable && ForAService == false;

    /// <summary>Where a service would look, spelled for a person.</summary>
    public string ServiceLooksIn =>
        OperatingSystem.IsWindows()
            ? "the machine PATH, or the directory OpenTrueView itself is installed in"
            : "the PATH its unit gives it";
}

/// <summary>
/// The one binary OpenTrueView cannot work without, and the check that says whether it is there.
///
/// <para><b>Why this exists.</b> On 2026-08-22 six cameras recorded nothing for six hours and
/// nothing anywhere said so. FFmpeg had been installed by winget into a user profile and was on
/// the <b>user</b> <c>PATH</c> for one account; the recorder and the web app had moved to
/// start-up tasks running as <b>SYSTEM</b>, which gets none of that. So every pixel detector threw
/// on start-up, the six cameras whose only trigger is pixel detection stopped cutting clips, and
/// the heartbeat went on reporting <c>watching: 14</c> - which was true about arming and false
/// about detecting. OpenTrueView depended silently on something it could not work without.</para>
///
/// <para><b>The subtlety that makes a naive check useless, and it is the whole of this class.</b>
/// A check that simply started FFmpeg would have <i>passed on this very host</i>, every time,
/// while the site was dead - because whoever runs a check runs it at a console, as the account
/// whose <c>PATH</c> has FFmpeg on it. "Can I start it" and "can the account that actually
/// records the property start it" are different questions with different answers, and only the
/// second one matters. So this reports both, and <see cref="FfmpegProbe.OnlyForMe"/> is the state
/// that reads as healthy and is not.</para>
///
/// <para><b>Resolvable is decided by attempting.</b> Same rule as everything else here:
/// <c>StorageTarget</c> validates a footage root by writing a file, <c>config ai --check</c>
/// starts the detector and waits for it to speak, and a decode question is settled by decoding.
/// Searching <c>PATH</c> by hand would be a second implementation of the operating system's own
/// search order - which also takes in the application directory and the current directory, and on
/// Windows every extension in <c>PATHEXT</c> - and the day the two disagreed, the wrong one would
/// be the one printing the reassuring answer. The search here is for saying <i>where</i>, and
/// never for deciding <i>whether</i>.</para>
/// </summary>
public static class Ffmpeg
{
    /// <summary>Launched by name everywhere in this codebase, so that is what is tested.</summary>
    public const string Exe = "ffmpeg";

    private static string FileName => OperatingSystem.IsWindows() ? Exe + ".exe" : Exe;

    /// <summary>Long enough for a cold start off a slow disk, short enough not to hang a check.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static FfmpegProbe? _cached;

    /// <summary>
    /// Cached for the life of the process. It is asked at start-up and again from a summary, and
    /// it is a fact about an install rather than about a moment - starting a subprocess twice to
    /// answer the same question is a cost a recorder should not pay on a whim.
    /// </summary>
    public static FfmpegProbe Probe() => _cached ??= Measure();

    /// <summary>For the self-test, which drives this more than once inside one process.</summary>
    internal static void Forget() => _cached = null;

    private static FfmpegProbe Measure()
    {
        var found = Find(ProcessPath());
        var (service, servicePath) = ServiceWouldFind();

        try
        {
            var psi = new ProcessStartInfo(Exe, "-hide_banner -version")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var started = Process.Start(psi);
            if (started is null)
                return new FfmpegProbe { Failure = "ffmpeg did not start.", Path = found, ServicePath = servicePath, ForAService = service };

            var first = started.StandardOutput.ReadLine();

            if (!started.WaitForExit((int)Patience.TotalMilliseconds))
            {
                try { started.Kill(entireProcessTree: true); } catch { }

                return new FfmpegProbe
                {
                    Failure = $"ffmpeg started and did not answer within {Patience.TotalSeconds:0}s.",
                    Path = found,
                    ServicePath = servicePath,
                    ForAService = service
                };
            }

            return new FfmpegProbe
            {
                Resolvable = true,
                Version = Shorten(first),
                Path = found,
                ServicePath = servicePath,
                ForAService = service
            };
        }
        catch (Exception ex)
        {
            return new FfmpegProbe { Failure = ex.Message.Trim(), Path = found, ServicePath = servicePath, ForAService = service };
        }
    }

    /// <summary>"ffmpeg version 9.0-full_build Copyright ..." becomes "9.0-full_build".</summary>
    internal static string? Shorten(string? line)
    {
        if (line is not { Length: > 0 }) return null;

        var words = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var at = Array.FindIndex(words, w => w.Equals("version", StringComparison.OrdinalIgnoreCase));

        return at >= 0 && at + 1 < words.Length ? words[at + 1] : line.Trim();
    }

    /// <summary>
    /// Whether SYSTEM would find it: on the machine <c>PATH</c>, or beside the executable.
    ///
    /// <para>The second half is not a nicety. <c>CreateProcess</c> searches the calling process's
    /// own directory before it looks at <c>PATH</c> at all, so an install that ships FFmpeg beside
    /// <c>OpenTrueView.Probe.exe</c> works for every account whatever - and a check that read only the
    /// machine <c>PATH</c> would condemn it.</para>
    ///
    /// <para>Read through <see cref="Environment.ExpandEnvironmentVariables"/>, because the
    /// machine <c>PATH</c> is stored as <c>REG_EXPAND_SZ</c> and half its entries on a stock
    /// Windows are <c>%SystemRoot%</c> forms. Comparing those literally finds nothing at all in
    /// <c>system32</c>.</para>
    /// </summary>
    private static (bool? Would, string? Path) ServiceWouldFind()
    {
        if (!OperatingSystem.IsWindows()) return (null, null);

        try
        {
            var machine = Environment.GetEnvironmentVariable("Path", EnvironmentVariableTarget.Machine);
            var at = Find(Split(machine).Prepend(AppContext.BaseDirectory));

            return (at is not null, at);
        }
        catch
        {
            // Unreadable is not the same as absent. Saying nothing is the honest answer, and every
            // caller treats null as "cannot be said" rather than as a fault.
            return (null, null);
        }
    }

    private static IEnumerable<string> ProcessPath() =>
        Split(Environment.GetEnvironmentVariable("PATH")).Prepend(AppContext.BaseDirectory);

    internal static IEnumerable<string> Split(string? path) =>
        (path ?? "")
            .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => d.Trim().Trim('"'))
            .Where(d => d.Length > 0);

    private static string? Find(IEnumerable<string> directories)
    {
        foreach (var dir in directories)
        {
            string full;
            try { full = System.IO.Path.Combine(Environment.ExpandEnvironmentVariables(dir), FileName); }
            catch { continue; }

            try { if (File.Exists(full)) return full; }
            catch { }
        }

        return null;
    }

    /// <summary>
    /// What it is for, in one sentence, so no surface has to invent its own.
    ///
    /// <para>Prose rather than a number, but the reason for having one copy is the same one that
    /// put every built-in default in <c>RecordingDefaults</c>: the second copy is written by
    /// somebody who is not looking at the first.</para>
    /// </summary>
    public const string WhatItIsFor =
        "OpenTrueView runs FFmpeg as a subprocess - for pixel motion detection, for the archive's " +
        "thumbnails, for the review page's frames and for export. It is never linked.";

    /// <summary>
    /// The consequence for this fleet, named camera by camera, or an empty list when there is
    /// none. What makes it worth printing is that it is the half nobody can work out by looking.
    /// </summary>
    public static List<string> Consequences(OpenTrueViewConfig config)
    {
        var dark = CamerasThatWouldRecordNothing(config);
        if (dark.Count == 0) return [];

        return
        [
            $"{dark.Count} camera(s) have pixel detection as their only trigger, so without " +
            "FFmpeg they cut no clips at all and nothing else reports it:",
            "    " + string.Join(", ", dark)
        ];
    }

    /// <summary>
    /// The cameras that would record nothing at all if FFmpeg cannot be started - the ones whose
    /// only trigger is pixel detection.
    ///
    /// <para>A camera that also has a working event service is deliberately not on this list: it
    /// loses the second opinion the trigger audit is built on, which is worth saying, and it goes
    /// on cutting clips. These ones stop entirely, and that is the difference between a note and
    /// an outage.</para>
    /// </summary>
    public static List<string> CamerasThatWouldRecordNothing(OpenTrueViewConfig config) =>
        config.Cameras
            .Where(c => c.Enabled)
            .Where(c =>
            {
                var (onvif, pixel) = config.MotionSourcesFor(c);
                return pixel && !onvif;
            })
            .Select(c => c.Id)
            .ToList();
}

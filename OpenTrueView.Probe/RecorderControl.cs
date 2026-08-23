using System.Diagnostics;

namespace OpenTrueView.Probe;

/// <summary>
/// Starting and stopping the recorder from somewhere other than the console it runs on.
///
/// <para><b>Stopping is a request, not a kill.</b> The recorder holds open clips - up to ten
/// minutes of one, because motion merges - and it writes each clip's sidecar when it closes.
/// Terminating the process abandons those: the footage survives, because fragmented MP4 is
/// playable when truncated, but the index entry that says when the trigger fired and what raised
/// it never gets written, and the archive shows the clip as one whose recorder died. So a stop
/// puts a file down and the recorder shuts itself down the same way it does on Ctrl+C.</para>
///
/// <para><b>Starting is a detached process, deliberately not a child.</b> A recorder spawned as
/// a child of the web app would die whenever the web app restarted - and the web app is the
/// thing somebody restarts to change a port. The recording of a property should not depend on
/// the lifetime of its settings page.</para>
/// </summary>
public static class RecorderControl
{
    /// <summary>Beside the config, like the heartbeat it answers.</summary>
    public static string StopPath() =>
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath())!, "recorder.stop");

    public static bool StopRequested() { try { return File.Exists(StopPath()); } catch { return false; } }

    public static void RequestStop()
    {
        try
        {
            var path = StopPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, DateTimeOffset.Now.ToString("O"));
        }
        catch { }
    }

    /// <summary>
    /// Cleared when a recorder starts, so a stop left behind by a previous run cannot shut down
    /// the next one the moment it comes up - which would look exactly like a recorder that
    /// refuses to start.
    /// </summary>
    public static void ClearStop()
    {
        try { File.Delete(StopPath()); } catch { }
    }

    /// <summary>Beside the config too, and the same shape as the stop file.</summary>
    public static string ReloadPath() =>
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath())!, "recorder.reload");

    public static bool ReloadRequested() { try { return File.Exists(ReloadPath()); } catch { return false; } }

    /// <summary>
    /// Asks a running recorder to re-read the config and adopt the settings it is allowed to
    /// adopt - see <see cref="LiveTunable"/> for which those are.
    ///
    /// <para><b>A file rather than a watcher on the config, deliberately.</b> A
    /// <c>FileSystemWatcher</c> says "something in this file changed", which invites re-reading
    /// everything - and re-deriving a camera's record and view profile while a clip is open is
    /// precisely the thing this project has avoided by loading the config once. An explicit
    /// signal says something narrower and truer: somebody changed a setting and would like the
    /// live ones applied.</para>
    ///
    /// <para>Best-effort, like the stop file: a recorder that never sees it is a recorder still
    /// using the settings it started with, which is exactly where things stood before.</para>
    /// </summary>
    public static void RequestReload()
    {
        try
        {
            var path = ReloadPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, DateTimeOffset.Now.ToString("O"));
        }
        catch { }
    }

    public static void ClearReload()
    {
        try { File.Delete(ReloadPath()); } catch { }
    }

    /// <summary>
    /// The recorder executable, found beside whatever is asking. Published layouts put
    /// OpenTrueView.Probe and OpenTrueView.Web in the same directory, which is what deploy/systemd
    /// assumes too.
    /// </summary>
    public static string? ExecutablePath()
    {
        var beside = AppContext.BaseDirectory;
        var name = OperatingSystem.IsWindows() ? "OpenTrueView.Probe.exe" : "OpenTrueView.Probe";

        var candidate = Path.Combine(beside, name);
        return File.Exists(candidate) ? candidate : null;
    }

    /// <summary>
    /// Launches a recorder, or explains why it could not.
    ///
    /// <para>Refuses when one is already running rather than starting a second: two recorders on
    /// one fleet is two RTSP sessions per camera per tier, two sets of clips landing in the same
    /// directory, and two heartbeats overwriting each other. Nothing about the result would be
    /// obviously wrong, which is what makes it worth refusing.</para>
    /// </summary>
    public static (bool Started, string Message) Start()
    {
        if (RecorderHeartbeat.Read() is { } beat && beat.Age(DateTimeOffset.Now) <= RecorderHeartbeat.Stale)
            return (false, $"A recorder is already running (pid {beat.Pid}).");

        if (ExecutablePath() is not { } exe)
            return (false, "The recorder executable is not beside the web app, so it cannot be started from here.");

        ClearStop();

        try
        {
            var info = new ProcessStartInfo(exe, "run")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = false,
                RedirectStandardError = false,

                // The working directory a service manager hands over is not something to inherit:
                // a stray opentrueview.json in it would silently aim the recorder at another fleet.
                WorkingDirectory = Path.GetDirectoryName(exe)!
            };

            // Pinned rather than inherited, for the same reason.
            info.Environment["OPENTRUEVIEW_CONFIG"] = OpenTrueViewConfig.ResolvePath();

            var process = Process.Start(info);
            if (process is null) return (false, "The recorder did not start.");

            return (true, $"Recorder started (pid {process.Id}).");
        }
        catch (Exception ex)
        {
            return (false, $"The recorder did not start: {ex.Message}");
        }
    }

    public static (bool Stopping, string Message) Stop()
    {
        if (RecorderHeartbeat.Read() is not { } beat || beat.Age(DateTimeOffset.Now) > RecorderHeartbeat.Stale)
            return (false, "No recorder is running.");

        RequestStop();

        return (true, $"Asked the recorder (pid {beat.Pid}) to stop. It closes any open clips first, " +
                      "so this takes a moment.");
    }
}

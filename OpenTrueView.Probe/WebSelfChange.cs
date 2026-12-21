using System.Diagnostics;
using System.Runtime.Versioning;

namespace OpenTrueView.Probe;

/// <summary>
/// The web app changing where it listens, from its own Remote access tab: rewriting its start-up
/// entry and restarting itself.
///
/// <para>Until 2026-12-21 this was a command the page printed - "a running server cannot move
/// itself" - and the site asked why it had to use PowerShell. A running server cannot move
/// itself in place, but it can rewrite the entry it is started from and be restarted from outside
/// its own process: a one-off scheduled task, so ending the web app's task does not end the thing
/// that is meant to start it again. The bindings go through <see cref="Autostart.WebArguments"/>,
/// the same refusals as the console, so the page cannot arm what the console would refuse.</para>
/// </summary>
public static class WebSelfChange
{
    public const string RestartTask = "OpenTrueView web restart";

    /// <summary>
    /// The binding to add so one kind of port (the site, or the camera pages) also answers on
    /// <paramref name="lan"/> - or null when it already does, on that address or on all of them.
    /// Same scheme and port as the kind's existing reachable binding, so a router forward and a
    /// firewall rule made for one serve the other; a kind with only a loopback binding gets the
    /// usual HTTPS port, because plain HTTP off loopback is refused anyway.
    /// </summary>
    public static string? AddressToAdd(IReadOnlyList<string> urls, string lan, int defaultPort)
    {
        var parts = urls.Select(u => (Url: u, Parts: CameraPage.Parts(u))).Where(p => p.Parts is not null).ToList();
        if (parts.Any(p => string.Equals(p.Parts!.Value.Host, lan, StringComparison.OrdinalIgnoreCase)
                           || FirewallRules.IsWildcard(p.Parts!.Value.Host)))
            return null;

        var model = parts.FirstOrDefault(p => !WebExposure.IsLoopback(p.Url)
                                             && p.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
        var port = model.Url is null ? defaultPort : WebServerInfo.PortOf(model.Url) ?? defaultPort;
        return $"https://{lan}:{port}";
    }

    /// <summary>What the one-off task runs. <c>ping</c> rather than <c>timeout</c> for the pauses:
    /// <c>timeout</c> refuses to run without a console, and a scheduled task has none.</summary>
    public static string RestartScript(string webTask) =>
        "@echo off\r\n" +
        "ping -n 3 127.0.0.1 >nul\r\n" +
        $"schtasks /end /tn \"{webTask}\" >nul 2>&1\r\n" +
        "ping -n 4 127.0.0.1 >nul\r\n" +
        $"schtasks /run /tn \"{webTask}\" >nul 2>&1\r\n" +
        $"schtasks /delete /tn \"{RestartTask}\" /f >nul 2>&1\r\n";

    /// <summary>
    /// Restarts the web app a few seconds from now, from outside it. Refused unless this very
    /// process is the one its start-up entry runs - restarting that entry from a scratch copy or
    /// a console would start a second web app on ports this one holds.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static (bool Done, string Message) ScheduleRestart(AutostartReport entry, string folder)
    {
        var me = Environment.ProcessPath ?? "";
        if (!entry.Installed || entry.Command is not { } command
            || !command.Contains(me, StringComparison.OrdinalIgnoreCase) || me.Length == 0)
            return (false, "This web app was not started by its start-up entry, so it cannot restart itself into the new setting. Restart it the way it was started.");
        if (folder.Contains(' '))
            return (false, $"The restart helper cannot be placed in '{folder}' (it has a space). Restart the web app from the machine page or by restarting the computer.");

        var script = Path.Combine(folder, "web-restart.cmd");
        File.WriteAllText(script, RestartScript(Autostart.Role.Web.TaskName));

        var create = Run("schtasks", ["/create", "/tn", RestartTask, "/tr", script, "/sc", "once", "/st", "23:59", "/ru", "SYSTEM", "/f"]);
        if (create != 0) return (false, "Windows refused to schedule the restart. Restart the web app from the machine page.");
        var run = Run("schtasks", ["/run", "/tn", RestartTask]);
        return run == 0
            ? (true, "The web app restarts in a few seconds.")
            : (false, "Windows refused to run the restart. Restart the web app from the machine page.");
    }

    private static int Run(string file, string[] args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        p.StandardOutput.ReadToEnd(); p.StandardError.ReadToEnd();
        p.WaitForExit(15000);
        return p.HasExited ? p.ExitCode : -1;
    }
}

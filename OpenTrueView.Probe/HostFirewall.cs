using System.Diagnostics;

namespace OpenTrueView.Probe;

/// <summary>
/// Which firewall this host has, whether it is on, and the command to open a port to one subnet.
///
/// <para>Extracted from <see cref="WebServerInfo"/> on 2026-08-21, when the Linux port gave the
/// three dialects a second caller: <c>config time</c> tells an installer how to let the cameras
/// reach this host's NTP server, and it was handing out a <c>netsh</c> line on every platform.
/// What would have drifted between two copies is the <b>scoping</b> - this host has working
/// internet egress, so an unscoped inbound allow does not open a port to the property, it opens
/// one to everybody - and a copy that lost it would not announce itself.</para>
///
/// <para><b>It says what is here and hands over a command; it never claims a port is open.</b>
/// Working out whether one specific inbound rule applies means reading hundreds of rules and
/// reasoning about profiles, scopes and precedence, and getting that subtly wrong produces the
/// worst possible output - a page saying a port is open when it is shut, or shut when it is open.
/// Whether a firewall is running at all is cheap, certain, and the first thing anybody needs.</para>
/// </summary>
public static class HostFirewall
{
    /// <summary>
    /// The command to open one port to one subnet, in the dialect of whichever firewall this host
    /// has.
    ///
    /// <para><b>Scoped, always, in every dialect.</b> There is no branch here that omits the
    /// source. The NTP rule for the cameras learned this first - an unscoped UDP/123 allow on a
    /// host with egress is a public NTP reflector - and the web rule inherited it.</para>
    ///
    /// <para>Off Windows there is no single answer: ufw, firewalld and bare nftables are three
    /// tools with three syntaxes, which is exactly why the design is "say which one is here and
    /// hand over its command". A host with none of them recognised gets all three, on separate
    /// lines, rather than a guess.</para>
    /// </summary>
    /// <param name="protocol">tcp | udp - the web app needs one and the cameras' NTP the other.</param>
    public static string AllowCommand(
        int port, string protocol = "tcp", string subnet = "192.168.20.0/24",
        string? tool = null, string? name = null)
    {
        var proto = protocol.ToLowerInvariant();

        // The whole rule name, not a prefix: "NTP for cameras" reads as itself, where a port
        // appended to it would read as a rule about port 123 of something called NTP.
        var rule = name ?? $"OpenTrueView {port}";

        return (tool ?? Tool()) switch
        {
            "windows" =>
                $"netsh advfirewall firewall add rule name=\"{rule}\" dir=in action=allow " +
                $"protocol={proto.ToUpperInvariant()} localport={port} remoteip={subnet}",

            "ufw" =>
                $"sudo ufw allow from {subnet} to any port {port} proto {proto}",

            // Rich rules are the only firewalld form that carries a source, and --permanent
            // survives a reboot while the reload is what makes it live. Both, or the rule is
            // either temporary or not in force.
            "firewalld" =>
                $"sudo firewall-cmd --permanent --add-rich-rule='rule family=\"ipv4\" " +
                $"source address=\"{subnet}\" port port=\"{port}\" protocol=\"{proto}\" accept'\n" +
                "sudo firewall-cmd --reload",

            // Appended to whatever input chain is already there. Naming a table and chain that may
            // not exist is the alternative, and creating one on a host that has a ruleset is a
            // change nobody asked this code to make.
            "nftables" =>
                $"sudo nft add rule inet filter input ip saddr {subnet} {proto} dport {port} accept",

            _ =>
                $"ufw:        sudo ufw allow from {subnet} to any port {port} proto {proto}\n" +
                $"nftables:   sudo nft add rule inet filter input ip saddr {subnet} {proto} dport {port} accept\n" +
                $"firewalld:  sudo firewall-cmd --permanent --add-rich-rule='rule family=\"ipv4\" " +
                $"source address=\"{subnet}\" port port=\"{port}\" protocol=\"{proto}\" accept'"
        };
    }

    /// <summary>
    /// Which firewall is here and what it is doing - the two halves of the row, which fail
    /// separately. <see cref="FirewallReport.State"/> is null when it could not be read, which is
    /// reported as unknown and never as off.
    /// </summary>
    public static FirewallReport Report()
    {
        var tool = Tool();

        return new FirewallReport(tool, tool switch
        {
            "windows" => WindowsState(),
            "ufw" => UfwState(),
            "firewalld" => FirewalldState(),

            // nftables has no on/off to report - there is a ruleset or there is not, and reading
            // it needs root. Saying which tool is here is the half that decides the command, and
            // inventing a state for the other half would be the page's own guess.
            "nftables" => "nftables is installed - its ruleset needs root to read",
            _ => null
        });
    }

    /// <summary>
    /// Which firewall this host has, from the filesystem rather than by running anything.
    ///
    /// <para>Presence is checked rather than executed for a reason that only appears off Windows:
    /// <c>ufw</c> and <c>nft</c> live in <c>/usr/sbin</c>, which is not on a service user's PATH,
    /// and running either as a non-root user fails - so a check built on "does it run" would
    /// report "no firewall" on a host that has one, which is the reassuring direction and the one
    /// this page must never fail in.</para>
    ///
    /// <para>Order matters where two are installed: a host with ufw is a host managed through
    /// ufw, even though ufw is a front end for the nftables underneath it. Naming the layer
    /// somebody administers is the point - a correct <c>nft</c> command on a ufw box adds a rule
    /// that the next <c>ufw reload</c> silently discards.</para>
    /// </summary>
    public static string Tool()
    {
        if (OperatingSystem.IsWindows()) return "windows";

        if (Located("ufw") is not null) return "ufw";
        if (Located("firewall-cmd") is not null) return "firewalld";
        if (Located("nft") is not null) return "nftables";

        return "unknown";
    }

    /// <summary>
    /// Where an executable is, including the sbin directories a service user's PATH omits.
    ///
    /// <para>Public because <c>config time</c> needs the same answer about <c>chronyd</c> and
    /// <c>ntpd</c>, which live in the same place for the same reason.</para>
    /// </summary>
    public static string? Located(string name)
    {
        try
        {
            var dirs = (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Concat(["/usr/sbin", "/sbin", "/usr/local/sbin"]);

            foreach (var dir in dirs)
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) return candidate;
            }
        }
        catch
        {
            // A malformed PATH entry is not a reason to claim there is no firewall.
        }

        return null;
    }

    private static string? WindowsState()
    {
        if (Run("netsh", "advfirewall show allprofiles state") is not { } output) return null;

        var states = output
            .Split('\n')
            .Select(l => l.Trim())
            .Where(l => l.StartsWith("State", StringComparison.OrdinalIgnoreCase))
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).LastOrDefault())
            .Where(s => s is { Length: > 0 })
            .ToList();

        if (states.Count == 0) return null;

        return states.All(s => string.Equals(s, "ON", StringComparison.OrdinalIgnoreCase))
            ? "on for every profile"
            : states.All(s => string.Equals(s, "OFF", StringComparison.OrdinalIgnoreCase))
                ? "off for every profile"
                : $"mixed - {string.Join(", ", states)}";
    }

    private static string? UfwState()
    {
        // Almost always root-only, so the usual answer here is the second one. That is honest and
        // it still names the tool, which is what decides the command.
        if (Run("ufw", "status") is not { } output)
            return "ufw is installed - reading its state needs root";

        if (output.Contains("Status: active", StringComparison.OrdinalIgnoreCase)) return "ufw is active";
        if (output.Contains("Status: inactive", StringComparison.OrdinalIgnoreCase)) return "ufw is inactive";

        return "ufw is installed - reading its state needs root";
    }

    private static string? FirewalldState()
    {
        // firewall-cmd --state exits non-zero when not running, so the text is what is read
        // rather than the code - and an empty answer is unknown rather than "not running".
        var output = Run("firewall-cmd", "--state")?.Trim();

        if (output is null or "") return "firewalld is installed - its state could not be read";

        return output.StartsWith("running", StringComparison.OrdinalIgnoreCase)
            ? "firewalld is running"
            : output.Contains("not running", StringComparison.OrdinalIgnoreCase)
                ? "firewalld is not running"
                : $"firewalld says: {output}";
    }

    /// <summary>
    /// Runs something and returns what it said, or null. Bounded, because this is reached from a
    /// request: these commands are normally instant and a hung one must not hold a page open.
    /// </summary>
    private static string? Run(string exe, string args)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();

            if (!process.WaitForExit(4000)) { try { process.Kill(true); } catch { } return null; }

            return output;
        }
        catch
        {
            return null;
        }
    }
}

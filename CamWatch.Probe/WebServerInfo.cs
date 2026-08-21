using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace CamWatch.Probe;

/// <summary>One address this host answers on, and how far it reaches.</summary>
/// <param name="Scope">loopback | private | public</param>
public sealed record HostAddress(string Address, string Interface, string Scope)
{
    public bool Loopback => Scope == "loopback";

    /// <summary>
    /// Routable from the internet. On this host that is not hypothetical - it has working
    /// egress, which is why the NTP rule for the cameras had to be scoped to 192.168.20.0/24
    /// rather than left open: an unscoped inbound allow on a machine with a public path is a
    /// public service, whether or not anyone meant it to be one.
    /// </summary>
    public bool Public => Scope == "public";
}

/// <summary>
/// Which firewall this host has, and what it is doing.
///
/// <para>Two fields rather than one because they answer different questions and fail
/// separately: <b>which</b> tool is here decides the command handed over, and is knowable from
/// the filesystem alone; <b>whether it is on</b> usually needs to run it, and on Linux usually
/// needs root - so a service user gets a name and no state, which is still enough to be told the
/// right command.</para>
/// </summary>
/// <param name="Tool">windows | ufw | firewalld | nftables | unknown</param>
/// <param name="State">Null when it could not be read, which is reported as unknown, never as off.</param>
public sealed record FirewallReport(string Tool, string? State);

/// <summary>How the web app is reachable, and what would change if it were bound elsewhere.</summary>
public sealed record WebServerFacts(
    List<string> ListeningOn,
    List<HostAddress> Addresses,
    bool Encrypted,
    bool Exposed,
    bool AdministratorExists,
    FirewallReport Firewall,
    WebCertificate.Description? Certificate)
{
    /// <summary>What the panel shows on the firewall row. Unknown, never "off".</summary>
    public string? FirewallState => Firewall.State;
}

/// <summary>
/// What it would take to put this on the property network, and what is already true.
///
/// <para><b>This reports and does not change anything, and that is not a limitation to apologise
/// for - it is the shape of the thing.</b> Where the app listens is decided by <c>--urls</c> on
/// the command line that started it, so a running server cannot move itself; a page offering a
/// port field would be a page whose Save button either lies or restarts the server out from under
/// the person pressing it. What this can do is answer every question that stands between somebody
/// and that decision: which addresses this host has and how far each one reaches, whether the
/// traffic would be encrypted, whether an account exists to put in front of it, and what the
/// firewall is doing.</para>
///
/// <para>The three rules that gate exposure already exist in <see cref="WebExposure"/> and are not
/// restated here. <see cref="Preview"/> runs them against a hypothetical binding instead, so the
/// answer to "what happens if I do this" comes from the same code that will actually decide.</para>
/// </summary>
public static class WebServerInfo
{
    public static WebServerFacts Describe(IEnumerable<string> listeningOn, Users users)
    {
        var urls = listeningOn.ToList();
        var exposed = urls.Any(u => !WebExposure.IsLoopback(u));

        WebCertificate.Description? cert = null;

        if (WebCertificate.Load() is { } loaded)
        {
            using (loaded) cert = WebCertificate.Describe(loaded);
        }

        return new WebServerFacts(
            urls,
            Addresses(),
            Encrypted: urls.Count > 0 && urls.All(u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase)),
            exposed,
            users.Accounts.Any(a => a is { Role: UserRole.Admin, Disabled: false }),
            Firewall(),
            cert);
    }

    /// <summary>
    /// What would happen if the app were started listening here - from the same code that will
    /// actually decide when somebody tries it, rather than from a second description of the rules.
    ///
    /// <para><b>The shape of the URL is checked first, and it has to be.</b> Found by typing
    /// nonsense into the box: <see cref="WebExposure"/> quite correctly treats anything it cannot
    /// parse as <i>exposed</i> - failing towards the dangerous reading is the whole point of that
    /// method - but nothing after that objects to a string with no scheme, so the preview happily
    /// answered <c>"it would start"</c> for <c>not a url at all</c>. It would not: Kestrel refuses
    /// to bind it. A preview that is wrong in the reassuring direction is worse than no preview,
    /// so the parse is a refusal of its own and the exposure rules run on what is left.</para>
    /// </summary>
    public static (List<string> Refusals, List<string> Warnings) Preview(
        string url, Users users, bool insecureHttp = false)
    {
        if (!IsListenable(url))
            return ([$"'{url}' is not something the server can listen on. It wants a scheme, a host " +
                     "and usually a port: http://127.0.0.1:5087, https://0.0.0.0:5443, https://+:5443."], []);

        return (WebExposure.Refusals([url], users, insecureHttp),
                WebExposure.Warnings([url], users, insecureHttp));
    }

    /// <summary>
    /// Whether Kestrel could bind this.
    ///
    /// <para>Parsed by hand rather than through <see cref="Uri"/>, because the wildcard forms
    /// <c>http://+:5087</c> and <c>http://*:5087</c> are exactly how somebody puts this on the
    /// network and neither is a legal URI host. Rejecting them would make the preview refuse the
    /// case it exists to warn about.</para>
    /// </summary>
    public static bool IsListenable(string url)
    {
        var parts = (url ?? "").Split("://", 2);
        if (parts.Length != 2) return false;

        if (!parts[0].Equals("http", StringComparison.OrdinalIgnoreCase) &&
            !parts[0].Equals("https", StringComparison.OrdinalIgnoreCase))
            return false;

        var authority = parts[1].TrimEnd('/');
        if (authority.Length == 0 || authority.Contains('/')) return false;

        // An IPv6 literal keeps its brackets and its own colons; everything else splits on the
        // last colon, which is the port when there is one.
        string host;
        string? port = null;

        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close < 0) return false;

            host = authority[..(close + 1)];
            var rest = authority[(close + 1)..];

            if (rest.Length > 0)
            {
                if (rest[0] != ':') return false;
                port = rest[1..];
            }
        }
        else if (authority.LastIndexOf(':') is var colon && colon >= 0)
        {
            host = authority[..colon];
            port = authority[(colon + 1)..];
        }
        else
        {
            host = authority;
        }

        if (host.Length == 0 || host.Any(char.IsWhiteSpace)) return false;

        return port is null || (int.TryParse(port, out var n) && n is > 0 and <= 65535);
    }

    /// <summary>
    /// The command to open a port to the camera VLAN and nothing else, in the dialect of
    /// whichever firewall this host has.
    ///
    /// <para><b>Scoped, always, in every dialect.</b> This file already records why: the host has
    /// working internet egress, so an unscoped inbound allow does not open a port to the property
    /// - it opens one to everybody. The NTP rule for the cameras had to learn this and so does
    /// this one, and there is no branch here that omits the source.</para>
    ///
    /// <para>Off Windows there is no single answer - ufw, firewalld and bare nftables are three
    /// tools with three syntaxes - which is exactly why the design of this whole row is "say
    /// which one is here and hand over its command" rather than "reason about whether the port is
    /// open". A host with none of them recognised gets all three rather than a guess.</para>
    /// </summary>
    public static string FirewallCommand(int port, string? tool = null, string subnet = "192.168.20.0/24") =>
        (tool ?? DetectTool()) switch
        {
            "windows" =>
                $"netsh advfirewall firewall add rule name=\"CamWatch web {port}\" dir=in action=allow " +
                $"protocol=TCP localport={port} remoteip={subnet}",

            "ufw" =>
                $"sudo ufw allow from {subnet} to any port {port} proto tcp",

            // Rich rules are the only firewalld form that carries a source, and --permanent
            // survives a reboot while the reload is what makes it live. Both, or the rule is
            // either temporary or not in force.
            "firewalld" =>
                $"sudo firewall-cmd --permanent --add-rich-rule='rule family=\"ipv4\" " +
                $"source address=\"{subnet}\" port port=\"{port}\" protocol=\"tcp\" accept'\n" +
                "sudo firewall-cmd --reload",

            // Appended to whatever input chain is already there. Naming a table and chain that
            // may not exist is the alternative, and creating one on a host with a ruleset is a
            // change nobody asked this page to make.
            "nftables" =>
                $"sudo nft add rule inet filter input ip saddr {subnet} tcp dport {port} accept",

            _ =>
                $"ufw:        sudo ufw allow from {subnet} to any port {port} proto tcp\n" +
                $"nftables:   sudo nft add rule inet filter input ip saddr {subnet} tcp dport {port} accept\n" +
                $"firewalld:  sudo firewall-cmd --permanent --add-rich-rule='rule family=\"ipv4\" " +
                $"source address=\"{subnet}\" port port=\"{port}\" protocol=\"tcp\" accept'"
        };

    /// <summary>The port out of a listen URL, or null if it does not have one to read.</summary>
    public static int? PortOf(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Port > 0 ? uri.Port : null;

    // ------------------------------------------------------------------ addresses

    /// <summary>
    /// Every address this host answers on, each labelled with how far it reaches.
    ///
    /// <para>Classified by arithmetic rather than by asking anything: RFC 1918 and the link-local
    /// ranges are private, loopback is loopback, and everything else is routable. No packet is
    /// sent, which matters - a check that phoned somewhere to find out whether it was public would
    /// be doing the thing it is warning about.</para>
    /// </summary>
    public static List<HostAddress> Addresses()
    {
        var found = new List<HostAddress>();

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;

                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    var ip = address.Address;

                    if (ip.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                        continue;

                    if (ip.IsIPv6LinkLocal) continue;

                    found.Add(new HostAddress(ip.ToString(), nic.Name, Scope(ip)));
                }
            }
        }
        catch
        {
            // Enumerating interfaces is best-effort; an empty list reads as "unknown" on the page
            // rather than as "none", because those are different and only one of them is alarming.
        }

        return found
            .OrderBy(a => a.Scope switch { "loopback" => 2, "private" => 0, _ => 1 })
            .ThenBy(a => a.Address, StringComparer.Ordinal)
            .ToList();
    }

    public static string Scope(IPAddress ip)
    {
        if (IPAddress.IsLoopback(ip)) return "loopback";

        if (ip.AddressFamily == AddressFamily.InterNetworkV6)
            return ip.IsIPv6UniqueLocal || ip.IsIPv6SiteLocal ? "private" : "public";

        var b = ip.GetAddressBytes();

        return b[0] switch
        {
            10 => "private",
            127 => "loopback",
            169 when b[1] == 254 => "private",   // link-local: reaches the wire and nothing beyond
            172 when b[1] >= 16 && b[1] <= 31 => "private",
            192 when b[1] == 168 => "private",
            100 when b[1] >= 64 && b[1] <= 127 => "private", // carrier-grade NAT
            _ => "public"
        };
    }

    // ------------------------------------------------------------------ firewall

    /// <summary>
    /// Whether the Windows firewall is on, per profile.
    ///
    /// <para><b>Deliberately not a claim about this port.</b> Working out whether one specific
    /// inbound rule applies means reading hundreds of rules and reasoning about profiles, scopes
    /// and precedence, and getting that subtly wrong would produce the worst possible output: a
    /// page saying the port is open when it is not, or shut when it is. Whether the firewall is
    /// running at all is cheap, certain and the first thing anybody needs to know; the rest is a
    /// command this page hands over rather than a conclusion it draws.</para>
    ///
    /// <para>Null when it could not be read, which is reported as unknown rather than as off.</para>
    /// </summary>
    public static FirewallReport Firewall()
    {
        var tool = DetectTool();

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
    public static string DetectTool()
    {
        if (OperatingSystem.IsWindows()) return "windows";

        if (Which("ufw") is not null) return "ufw";
        if (Which("firewall-cmd") is not null) return "firewalld";
        if (Which("nft") is not null) return "nftables";

        return "unknown";
    }

    /// <summary>
    /// Where an executable is, including the sbin directories a service user's PATH omits.
    /// </summary>
    private static string? Which(string name)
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

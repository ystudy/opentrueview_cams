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

/// <summary>How the web app is reachable, and what would change if it were bound elsewhere.</summary>
public sealed record WebServerFacts(
    List<string> ListeningOn,
    List<HostAddress> Addresses,
    bool Encrypted,
    bool Exposed,
    bool AdministratorExists,
    string? FirewallState,
    WebCertificate.Description? Certificate);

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
    /// The command to open a port to the camera VLAN and nothing else.
    ///
    /// <para><b>Scoped, always.</b> This file already records why: the host has working internet
    /// egress, so an unscoped inbound allow does not open a port to the property - it opens one to
    /// everybody. The NTP rule for the cameras had to learn this and so does this one.</para>
    /// </summary>
    public static string FirewallCommand(int port, string subnet = "192.168.20.0/24") =>
        $"netsh advfirewall firewall add rule name=\"CamWatch web {port}\" dir=in action=allow " +
        $"protocol=TCP localport={port} remoteip={subnet}";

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
    public static string? Firewall()
    {
        if (!OperatingSystem.IsWindows()) return null;

        try
        {
            using var process = Process.Start(new ProcessStartInfo("netsh",
                "advfirewall show allprofiles state")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (process is null) return null;

            var output = process.StandardOutput.ReadToEnd();

            // Bounded, because this is called from a request: netsh is normally instant and a
            // hung one must not hold a page open.
            if (!process.WaitForExit(4000)) { try { process.Kill(true); } catch { } return null; }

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
        catch
        {
            return null;
        }
    }
}

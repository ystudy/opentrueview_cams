using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace OpenTrueView.Probe;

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

    /// <summary>
    /// The bindings reachable from off this machine, in the order they were given.
    /// </summary>
    public List<string> ExposedOn =>
        ListeningOn.Where(u => !WebExposure.IsLoopback(u)).ToList();

    /// <summary>
    /// The port a router forward would have to target, or null when nothing is exposed.
    ///
    /// <para><b>Not the first binding's port, and the difference is not academic.</b> Both
    /// surfaces used to take <c>PortOf(listeningOn[0])</c>, which was the same thing right up
    /// until a site could bind two kinds of port at once - after which a run of
    /// <c>--urls https://127.0.0.1:5443 --api-urls https://0.0.0.0:5444</c> reported itself
    /// exposed (true, because of the second) and named the port of the first (loopback, which
    /// can never be forwarded). Measured before it was fixed: the report told somebody to test
    /// a port bound to loopback, which cannot answer, so the honest test would have failed on a
    /// router that was working perfectly and sent them to re-do it. A check wrong in the
    /// alarming direction is the one thing this whole report exists not to be.</para>
    /// </summary>
    public int? ForwardPort =>
        ExposedOn.Select(WebServerInfo.PortOf).FirstOrDefault(p => p is not null);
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
            HostFirewall.Report(),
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
    /// The port out of a listen URL, or null if it does not have one to read. The fallback exists
    /// for the wildcard forms - <c>https://+:5443</c> is not a legal URI, and it is exactly the
    /// spelling somebody hands the internet-exposure check.
    /// </summary>
    public static int? PortOf(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Port > 0) return uri.Port;

        var colon = url.LastIndexOf(':');
        return colon > 0 && int.TryParse(url[(colon + 1)..].TrimEnd('/'), out var n) && n is > 0 and <= 65535
            ? n : null;
    }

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

}

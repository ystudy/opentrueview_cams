using System.Net;
using System.Runtime.Versioning;

namespace OpenTrueView.Probe;

/// <summary>One inbound/outbound rule as Windows Firewall holds it, in its own string forms.</summary>
/// <param name="Program">The one program the rule is for, or empty for every program.</param>
/// <param name="Service">The Windows service it is for, or empty / "*".</param>
/// <param name="Package">The Store app package it is for, or empty.</param>
/// <param name="Owner">The user an app-container rule belongs to, or empty. Windows hides the
/// package from a non-administrator reader but not this, and a rule with an owner is for that
/// user's Store apps only.</param>
public sealed record FirewallRule(
    string Name, bool Enabled, bool Inbound, bool Allow, int Protocol,
    string LocalPorts, string LocalAddresses, string RemoteAddresses, int Profiles,
    string Program = "", string Service = "", string Package = "", string Owner = "");

/// <summary>What the firewall does to one port on one address of this machine.</summary>
/// <param name="Open">Something lets it in (or the firewall is off for every current profile).</param>
/// <param name="FromAnywhere">It is let in from any address - which a router forward needs,
/// because forwarded visitors arrive with their own public addresses.</param>
/// <param name="From">Where it is let in from, when that is not anywhere.</param>
public sealed record PortVerdict(bool Open, bool FromAnywhere, string? From, string? BlockedBy, IReadOnlyList<string> Rules);

/// <summary>
/// Reading and adding Windows Firewall rules from the web app, so the Remote access tab can say
/// "allowed" or "not allowed" per port and offer a button - rather than printing a PowerShell
/// command under every port whether or not the rule already existed, which is what it did until
/// 2026-12-21 and what sent the site asking why it had to use PowerShell for things already done.
///
/// <para>Through the firewall's own COM interface (<c>HNetCfg.FwPolicy2</c>), not by parsing
/// <c>netsh</c> output, which is localised text. No package: COM by ProgID is in the runtime, the
/// same way DPAPI is reached by P/Invoke.</para>
///
/// <para>The judgement is <see cref="Judge"/>, a pure function over rule records, so the self-test
/// can drive it without touching this host's firewall.</para>
/// </summary>
public static class FirewallRules
{
    public const int Tcp = 6;
    public const int AllProfiles = 0x7FFFFFFF;

    /// <summary>
    /// What the rules do to <paramref name="port"/> on <paramref name="host"/>. A block that
    /// matches wins over any allow, as it does in Windows Firewall. A wildcard host
    /// (<c>0.0.0.0</c>, <c>+</c>, <c>*</c>) matches only rules that apply to every local address.
    /// </summary>
    /// <para>Only rules that apply to <paramref name="program"/> count. Most rules on a Windows
    /// machine are for one program (Store apps, AnyDesk, Blue Iris...) and many allow every port -
    /// read without that, every port looked open from anywhere, which is what the first version
    /// reported against this site's real firewall before it shipped.</para>
    public static PortVerdict Judge(IEnumerable<FirewallRule> rules, int port, string host, int currentProfiles,
        bool firewallOn = true, string? program = null)
    {
        var matching = rules.Where(r => r is { Enabled: true, Inbound: true }
                                        && AppliesTo(r, program)
                                        && (r.Protocol == Tcp || r.Protocol == 256)
                                        && (r.Profiles & currentProfiles) != 0
                                        && CoversPort(r.LocalPorts, port)
                                        && CoversLocal(r.LocalAddresses, host)).ToList();

        if (matching.FirstOrDefault(r => !r.Allow) is { } block)
            return new PortVerdict(false, false, null, block.Name, [block.Name]);

        if (!firewallOn) return new PortVerdict(true, true, null, null, []);

        var allows = matching.Where(r => r.Allow).ToList();
        if (allows.Count == 0) return new PortVerdict(false, false, null, null, []);

        var anywhere = allows.Any(r => IsAny(r.RemoteAddresses));
        return new PortVerdict(true, anywhere,
            anywhere ? null : string.Join(", ", allows.Select(r => r.RemoteAddresses).Distinct()),
            null, allows.Select(r => r.Name).ToList());
    }

    /// <summary>Whether a rule applies to this program: rules for another program, a service or a
    /// Store app do not let this one in, whatever ports they name.</summary>
    public static bool AppliesTo(FirewallRule r, string? program)
    {
        if (!string.IsNullOrWhiteSpace(r.Package) || !string.IsNullOrWhiteSpace(r.Owner)) return false;
        if (!string.IsNullOrWhiteSpace(r.Service) && r.Service.Trim() != "*") return false;
        if (string.IsNullOrWhiteSpace(r.Program)) return true;
        if (program is null) return false;
        return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(r.Program)),
            Path.GetFullPath(program), StringComparison.OrdinalIgnoreCase);
    }

    public static bool CoversPort(string localPorts, int port)
    {
        if (IsAny(localPorts)) return true;
        foreach (var part in localPorts.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var dash = part.IndexOf('-');
            if (dash > 0 && int.TryParse(part[..dash], out var lo) && int.TryParse(part[(dash + 1)..], out var hi))
            {
                if (port >= lo && port <= hi) return true;
            }
            else if (int.TryParse(part, out var p) && p == port) return true;
        }
        return false;
    }

    public static bool CoversLocal(string localAddresses, string host)
    {
        if (IsAny(localAddresses)) return true;
        if (IsWildcard(host) || !IPAddress.TryParse(host, out var ip)) return false;

        foreach (var part in localAddresses.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var slash = part.IndexOf('/');
            var addr = slash > 0 ? part[..slash] : part;
            var dash = addr.IndexOf('-');
            if (dash > 0)
            {
                if (IPAddress.TryParse(addr[..dash], out var lo) && IPAddress.TryParse(addr[(dash + 1)..], out var hi)
                    && Compare(ip, lo) >= 0 && Compare(ip, hi) <= 0) return true;
                continue;
            }
            if (!IPAddress.TryParse(addr, out var net)) continue;
            if (slash < 0) { if (net.Equals(ip)) return true; continue; }

            var maskText = part[(slash + 1)..];
            var mask = int.TryParse(maskText, out var bits) ? bits
                : IPAddress.TryParse(maskText, out var m) ? MaskBits(m) : -1;
            if (mask >= 0 && SameNetwork(ip, net, mask)) return true;
        }
        return false;
    }

    public static bool IsAny(string? value) => string.IsNullOrWhiteSpace(value) || value.Trim() == "*";

    public static bool IsWildcard(string host) => host is "0.0.0.0" or "+" or "*" or "::" or "[::]";

    private static int Compare(IPAddress a, IPAddress b)
    {
        var x = a.GetAddressBytes(); var y = b.GetAddressBytes();
        if (x.Length != y.Length) return x.Length - y.Length;
        for (var i = 0; i < x.Length; i++) if (x[i] != y[i]) return x[i] - y[i];
        return 0;
    }

    private static int MaskBits(IPAddress mask) =>
        mask.GetAddressBytes().Sum(b => System.Numerics.BitOperations.PopCount(b));

    private static bool SameNetwork(IPAddress a, IPAddress b, int bits)
    {
        var x = a.GetAddressBytes(); var y = b.GetAddressBytes();
        if (x.Length != y.Length) return false;
        for (var i = 0; i < x.Length && bits > 0; i++, bits -= 8)
        {
            var m = bits >= 8 ? 0xFF : (0xFF << (8 - bits)) & 0xFF;
            if ((x[i] & m) != (y[i] & m)) return false;
        }
        return true;
    }

    /// <summary>
    /// Every rule, the profiles in force now, and whether the firewall is on for any of them -
    /// null when the firewall cannot be read from here, which the page reports as unknown.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static (List<FirewallRule> Rules, int CurrentProfiles, bool On)? Read()
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
            int current = policy.CurrentProfileTypes;
            var on = false;
            foreach (var p in new[] { 1, 2, 4 })
                if ((current & p) != 0 && (bool)policy.FirewallEnabled[p]) on = true;

            var rules = new List<FirewallRule>();
            foreach (dynamic r in policy.Rules)
            {
                rules.Add(new FirewallRule(
                    (string)(r.Name ?? ""), (bool)r.Enabled, (int)r.Direction == 1, (int)r.Action == 1,
                    (int)r.Protocol, (string)(r.LocalPorts ?? "*"), (string)(r.LocalAddresses ?? "*"),
                    (string)(r.RemoteAddresses ?? "*"), (int)r.Profiles,
                    (string)(r.ApplicationName ?? ""), (string)(r.serviceName ?? ""), Package(r), Owner(r)));
            }
            return (rules, current, on);
        }
        catch
        {
            return null;
        }
    }

    // FwRule3 has the package; older rule objects do not, so a missing property means "none".
    private static string Package(dynamic r)
    {
        try { return (string)(r.LocalAppPackageId ?? ""); } catch { return ""; }
    }

    private static string Owner(dynamic r)
    {
        try { return (string)(r.LocalUserOwner ?? ""); } catch { return ""; }
    }

    /// <summary>
    /// Allows TCP <paramref name="port"/> on <paramref name="host"/> from anywhere, for every
    /// profile. Needs administrator rights - the web app runs as SYSTEM, so it has them; a scratch
    /// copy run as a person does not, and is told so.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static (bool Done, string Message) AllowInbound(string name, int port, string host)
    {
        try
        {
            dynamic policy = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FwPolicy2", true)!)!;
            dynamic rule = Activator.CreateInstance(Type.GetTypeFromProgID("HNetCfg.FWRule", true)!)!;
            rule.Name = name;
            rule.Description = "Added from Open True View's Remote access tab.";
            rule.Protocol = Tcp;
            rule.LocalPorts = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!IsWildcard(host)) rule.LocalAddresses = host;
            rule.RemoteAddresses = "*";
            rule.Direction = 1;
            rule.Action = 1;
            rule.Profiles = AllProfiles;
            rule.Enabled = true;
            policy.Rules.Add(rule);
            return (true, $"Windows Firewall now lets TCP {port} in to {host} from anywhere.");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException || ex.HResult == unchecked((int)0x80070005))
        {
            return (false, "Windows refused: changing the firewall needs administrator rights. The installed web app has them; this copy does not.");
        }
        catch (Exception ex)
        {
            return (false, $"Windows Firewall refused the rule: {ex.Message}");
        }
    }
}

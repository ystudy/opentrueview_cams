using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

public sealed record DiscoveredDevice(string Address, string[] XAddrs, string[] Scopes, string[] Types)
{
    public string? Name  => ScopeValue("name");
    public string? Model => ScopeValue("hardware");

    private string? ScopeValue(string key)
    {
        var prefix = $"onvif://www.onvif.org/{key}/";
        var hit = Scopes.FirstOrDefault(s => s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase));
        return hit is null ? null : Uri.UnescapeDataString(hit[prefix.Length..]).Replace('_', ' ');
    }
}

/// <summary>
/// WS-Discovery probe (the mechanism ONVIF cameras use to announce themselves).
/// Unauthenticated by design, so this works before you know any credentials.
/// </summary>
public static class Discovery
{
    private static readonly IPAddress MulticastGroup = IPAddress.Parse("239.255.255.250");
    private const int MulticastPort = 3702;

    public static async Task<IReadOnlyList<DiscoveredDevice>> ProbeAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        var found = new Dictionary<string, DiscoveredDevice>();
        var interfaces = LocalAddresses().ToList();

        if (interfaces.Count == 0)
            throw new InvalidOperationException("No usable IPv4 interfaces found.");

        Console.WriteLine($"Probing from {interfaces.Count} interface(s): {string.Join(", ", interfaces)}");

        var tasks = interfaces.Select(ip => ProbeFromAsync(ip, timeout, found, ct)).ToArray();
        await Task.WhenAll(tasks);

        return found.Values.OrderBy(d => d.Address).ToList();
    }

    private static async Task ProbeFromAsync(
        IPAddress local, TimeSpan timeout, Dictionary<string, DiscoveredDevice> found, CancellationToken ct)
    {
        using var udp = new UdpClient(new IPEndPoint(local, 0));
        udp.EnableBroadcast = true;
        try { udp.JoinMulticastGroup(MulticastGroup, local); } catch { /* some adapters refuse; unicast replies still arrive */ }

        var message = BuildProbe();
        var bytes = Encoding.UTF8.GetBytes(message);
        var target = new IPEndPoint(MulticastGroup, MulticastPort);

        // Cameras drop the occasional multicast packet, so probe three times.
        for (var i = 0; i < 3; i++)
        {
            await udp.SendAsync(bytes, bytes.Length, target);
            await Task.Delay(150, ct);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);

        try
        {
            while (!cts.IsCancellationRequested)
            {
                var result = await udp.ReceiveAsync(cts.Token);
                var device = Parse(result.Buffer, result.RemoteEndPoint.Address.ToString());
                if (device is null) continue;
                lock (found) found[device.Address] = device;
            }
        }
        catch (OperationCanceledException) { }
        catch (SocketException) { }
    }

    private static string BuildProbe()
    {
        XNamespace d = "http://schemas.xmlsoap.org/ws/2005/04/discovery";
        XNamespace dn = "http://www.onvif.org/ver10/network/wsdl";

        var env = new XElement(Soap.S + "Envelope",
            new XAttribute(XNamespace.Xmlns + "s", Soap.S.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "d", d.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "a", Soap.Wsa.NamespaceName),
            new XAttribute(XNamespace.Xmlns + "dn", dn.NamespaceName),
            new XElement(Soap.S + "Header",
                new XElement(Soap.Wsa + "MessageID", "urn:uuid:" + Guid.NewGuid()),
                new XElement(Soap.Wsa + "To", "urn:schemas-xmlsoap-org:ws:2005:04:discovery"),
                new XElement(Soap.Wsa + "Action", "http://schemas.xmlsoap.org/ws/2005/04/discovery/Probe")),
            new XElement(Soap.S + "Body",
                new XElement(d + "Probe",
                    new XElement(d + "Types", "dn:NetworkVideoTransmitter"))));

        return env.ToString(SaveOptions.DisableFormatting);
    }

    private static DiscoveredDevice? Parse(byte[] buffer, string from)
    {
        try
        {
            var doc = XDocument.Parse(Encoding.UTF8.GetString(buffer));
            XNamespace d = "http://schemas.xmlsoap.org/ws/2005/04/discovery";

            var match = doc.Descendants(d + "ProbeMatch").FirstOrDefault();
            if (match is null) return null;

            var xaddrs = Split(match.Element(d + "XAddrs")?.Value);
            var scopes = Split(match.Element(d + "Scopes")?.Value);
            var types  = Split(match.Element(d + "Types")?.Value);

            return new DiscoveredDevice(from, xaddrs, scopes, types);
        }
        catch { return null; }
    }

    private static string[] Split(string? s) =>
        string.IsNullOrWhiteSpace(s) ? [] : s.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static IEnumerable<IPAddress> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up
                     && n.NetworkInterfaceType != NetworkInterfaceType.Loopback
                     && n.SupportsMulticast)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork
                     && !IPAddress.IsLoopback(a.Address))
            .Select(a => a.Address)
            .Distinct();
}

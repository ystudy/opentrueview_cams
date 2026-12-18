using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

/// <summary>
/// One camera on the network, as every way of asking described it.
///
/// <para>Nothing here needs a password. Every protocol below is a question a camera answers to
/// anybody on its subnet, which is the point: a picker is used before anybody has typed a
/// credential, and the add flow that follows is what asks for one.</para>
/// </summary>
public sealed record FoundCamera
{
    public required string Address { get; init; }
    public string? Mac { get; init; }
    /// <summary>The family the answer came from, e.g. "Hikvision family". Never guessed from a port.</summary>
    public string? Vendor { get; init; }
    public string? Model { get; init; }
    /// <summary>The name the camera calls itself, where its protocol carries one.</summary>
    public string? Name { get; init; }
    public string? Serial { get; init; }
    public string? Firmware { get; init; }
    public string? OnvifUrl { get; init; }
    /// <summary>
    /// False is the one answer worth shouting: a Hikvision that has never been activated has no
    /// password at all, and anybody on the subnet can set one.
    /// </summary>
    public bool? Activated { get; init; }
    public bool? Dhcp { get; init; }
    public int[] OpenPorts { get; init; } = [];
    public List<string> FoundBy { get; init; } = [];
    /// <summary>The configured camera id this is, matched by MAC first and then by address.</summary>
    public string? ConfiguredAs { get; init; }
    public string? ConfiguredName { get; init; }
}

/// <summary>
/// "Find cameras": every discovery question this fleet answers to, asked at once, merged into one
/// list.
///
/// <para><b>No single method finds the fleet, measured 2026-12-18 on this site's fifteen cameras.</b>
/// ONVIF WS-Discovery is answered by the six Dahua-family units and nothing else. Hikvision's SADP
/// by three of the four Hikvision-family units. Dahua's own discovery by the same six as ONVIF,
/// with far more in each answer. Reolink's by the four Reolinks, which nothing else finds. SSDP by
/// the Dahua six again. And `.17` and `.22` answered no broadcast at all - only the TCP sweep finds
/// them. So the sweep runs alongside the broadcasts rather than as a fallback.</para>
///
/// <para><b>The sweep's vendor guess is not used.</b> It calls anything with port 8000 open a
/// Hikvision, which on this fleet is wrong about all four Reolinks and `.17`. A camera only the
/// sweep found is reported with its ports and an honest "vendor unknown"; the add flow's ONVIF probe
/// is what identifies it.</para>
/// </summary>
public static class CameraFinder
{
    public const string ByOnvif = "ONVIF";
    public const string BySadp = "Hikvision SADP";
    public const string ByDahua = "Dahua discovery";
    public const string ByReolink = "Reolink discovery";
    public const string BySsdp = "SSDP";
    public const string BySweep = "port sweep";

    private static readonly IPAddress SsdpGroup = IPAddress.Parse("239.255.255.250");
    private static readonly IPAddress DahuaGroup = IPAddress.Parse("239.255.255.251");

    public static async Task<IReadOnlyList<FoundCamera>> FindAsync(
        OpenTrueViewConfig? config, TimeSpan listen, CancellationToken ct = default)
    {
        var locals = LocalSubnets().ToList();
        if (locals.Count == 0)
            throw new InvalidOperationException("This machine has no private IPv4 address to search from.");

        var found = new List<FoundCamera>();
        void Add(FoundCamera f) { lock (found) found.Add(f); }

        var broadcasts = new List<Task>
        {
            Guarded(async () =>
            {
                foreach (var d in await Discovery.ProbeAsync(listen, ct))
                    Add(new FoundCamera
                    {
                        Address = d.Address,
                        Model = d.Model,
                        OnvifUrl = d.XAddrs.FirstOrDefault(),
                        FoundBy = [ByOnvif]
                    });
            }),
            Guarded(() => AskAsync(locals, 37020, SsdpGroup, 37020, null, SadpProbe(), SsdpGroup, listen,
                (b, from) => ParseSadp(Encoding.UTF8.GetString(b), from), Add, ct)),
            Guarded(() => AskAsync(locals, 37810, null, 37810, DahuaGroup, DahuaProbe(), DahuaGroup, listen,
                ParseDahua, Add, ct)),
            Guarded(() => AskAsync(locals, 3000, null, 2000, null, ReolinkProbe, null, listen,
                ParseReolink, Add, ct)),
            Guarded(() => AskAsync(locals, 0, SsdpGroup, 1900, null, SsdpProbe, null, listen,
                (b, from) => ParseSsdp(Encoding.ASCII.GetString(b), from), Add, ct)),
        };

        // The sweep is the slow half and is bounded by its own per-port timeout, so it runs
        // alongside the broadcasts rather than after them.
        var sweeps = locals.Select(l => Guarded(async () =>
        {
            foreach (var h in await Scanner.SweepAsync(l.Base, 1, 254, 400, ct))
                Add(new FoundCamera { Address = h.Address.ToString(), OpenPorts = h.OpenPorts, FoundBy = [BySweep] });
        }));

        await Task.WhenAll(broadcasts.Concat(sweeps));

        // This machine answers some of these itself (SSDP most of all) and is not a camera.
        var own = locals.Select(l => l.Address.ToString()).ToHashSet();
        return Merge(found.Where(f => !own.Contains(f.Address)), config);
    }

    /// <summary>
    /// One row per camera. Keyed on the address, because every answer carries one and only some
    /// carry a MAC; what each source said is folded in with the vendor protocols outranking ONVIF,
    /// and ONVIF outranking nothing.
    /// </summary>
    public static IReadOnlyList<FoundCamera> Merge(IEnumerable<FoundCamera> answers, OpenTrueViewConfig? config)
    {
        static int Rank(FoundCamera f) => f.FoundBy.FirstOrDefault() switch
        {
            BySadp or ByDahua or ByReolink => 0,
            ByOnvif => 1,
            BySsdp => 2,
            _ => 3
        };

        var merged = new List<FoundCamera>();

        foreach (var group in answers.GroupBy(a => a.Address))
        {
            var ordered = group.OrderBy(Rank).ToList();
            T? First<T>(Func<FoundCamera, T?> pick) where T : class => ordered.Select(pick).FirstOrDefault(v => v is not null);
            T? FirstV<T>(Func<FoundCamera, T?> pick) where T : struct => ordered.Select(pick).FirstOrDefault(v => v.HasValue);

            var mac = NormaliseMac(First(f => f.Mac));
            var row = new FoundCamera
            {
                Address = group.Key,
                Mac = mac,
                Vendor = First(f => f.Vendor),
                Model = First(f => string.IsNullOrWhiteSpace(f.Model) ? null : f.Model),
                Name = First(f => string.IsNullOrWhiteSpace(f.Name) ? null : f.Name),
                Serial = First(f => f.Serial),
                Firmware = First(f => f.Firmware),
                OnvifUrl = First(f => f.OnvifUrl),
                Activated = FirstV(f => f.Activated),
                Dhcp = FirstV(f => f.Dhcp),
                OpenPorts = [.. group.SelectMany(f => f.OpenPorts).Distinct().Order()],
                FoundBy = [.. group.SelectMany(f => f.FoundBy).Distinct().OrderBy(Order)],
            };

            var cam = config?.Cameras.FirstOrDefault(c => mac is not null && NormaliseMac(c.Mac) == mac)
                   ?? config?.Cameras.FirstOrDefault(c => HostOf(c.Host) == group.Key);

            merged.Add(cam is null ? row : row with { ConfiguredAs = cam.Id, ConfiguredName = cam.Name });
        }

        return merged.OrderBy(f => IPAddress.TryParse(f.Address, out var ip) ? ToUInt(ip) : uint.MaxValue).ToList();
    }

    private static int Order(string by) => by switch
    {
        BySadp => 0, ByDahua => 1, ByReolink => 2, ByOnvif => 3, BySsdp => 4, _ => 5
    };

    // ---------------------------------------------------------------------------------- probes

    private static byte[] SadpProbe() => Encoding.UTF8.GetBytes(
        "<?xml version=\"1.0\" encoding=\"utf-8\"?><Probe><Uuid>" + Guid.NewGuid().ToString().ToUpperInvariant() +
        "</Uuid><Types>inquiry</Types></Probe>");

    /// <summary>
    /// DHIP: a 32-byte header - 0x20, "DHIP", session, request id, and the JSON length twice -
    /// then the JSON. The length is written twice on purpose; that is the format.
    /// </summary>
    private static byte[] DahuaProbe()
    {
        var json = Encoding.ASCII.GetBytes("{\"method\":\"DHDiscover.search\",\"params\":{\"mac\":\"\",\"uni\":1}}\n");
        var h = new byte[32];
        h[0] = 0x20;
        Encoding.ASCII.GetBytes("DHIP").CopyTo(h, 4);
        BitConverter.GetBytes(json.Length).CopyTo(h, 16);
        BitConverter.GetBytes(json.Length).CopyTo(h, 24);
        return [.. h, .. json];
    }

    /// <summary>Reolink's client sends these four bytes to port 2000; the cameras answer on 3000.</summary>
    private static readonly byte[] ReolinkProbe = [0xAA, 0xAA, 0x00, 0x00];

    private static readonly byte[] SsdpProbe = Encoding.ASCII.GetBytes(
        "M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: ssdp:all\r\n\r\n");

    /// <summary>
    /// Send one question out of every local subnet and collect what comes back.
    ///
    /// <para>Bound to <paramref name="listenPort"/> on every address with the port shared, because
    /// SADP and Dahua answer to their own well-known port rather than to the sender's - so this
    /// has to sit where the answer lands, beside anything else (Blue Iris, the vendor's own tool)
    /// that is listening for the same thing. A port this machine will not let us bind is reported
    /// by the caller as that protocol finding nothing, never as an error that sinks the others.</para>
    /// </summary>
    private static async Task AskAsync(
        IReadOnlyList<LocalSubnet> locals, int listenPort,
        IPAddress? multicastTo, int destPort, IPAddress? alsoMulticast,
        byte[] payload, IPAddress? join, TimeSpan listen,
        Func<byte[], string, FoundCamera?> parse, Action<FoundCamera> add, CancellationToken ct)
    {
        using var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        s.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
        s.EnableBroadcast = true;
        s.Bind(new IPEndPoint(IPAddress.Any, listenPort));

        foreach (var l in locals)
        {
            if (join is not null)
                try { s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.AddMembership, new MulticastOption(join, l.Address)); }
                catch (SocketException) { /* the unicast and broadcast replies still arrive */ }
        }

        // Twice, because cameras drop the occasional broadcast - the same reason WS-Discovery
        // probes three times.
        for (var round = 0; round < 2; round++)
        {
            foreach (var l in locals)
            {
                try
                {
                    s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, l.Address.GetAddressBytes());
                    if (multicastTo is not null)
                        await s.SendToAsync(payload, new IPEndPoint(multicastTo, destPort), ct);
                    else
                        await s.SendToAsync(payload, new IPEndPoint(l.Broadcast, destPort), ct);
                    if (alsoMulticast is not null)
                        await s.SendToAsync(payload, new IPEndPoint(alsoMulticast, destPort), ct);
                }
                catch (SocketException) { /* one interface refusing to send is not the others' problem */ }
            }
            await Task.Delay(200, ct);
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(listen);
        var buf = new byte[65536];

        try
        {
            while (true)
            {
                var r = await s.ReceiveFromAsync(buf, new IPEndPoint(IPAddress.Any, 0), cts.Token);
                var from = ((IPEndPoint)r.RemoteEndPoint).Address.ToString();
                var hit = parse(buf.AsSpan(0, r.ReceivedBytes).ToArray(), from);
                if (hit is not null) add(hit);
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
    }

    private static async Task Guarded(Func<Task> work)
    {
        try { await work(); }
        catch (OperationCanceledException) { throw; }
        catch { /* one protocol failing - a port in use, an adapter refusing multicast - must not lose the rest */ }
    }

    // --------------------------------------------------------------------------------- parsers
    // Pure, so the self-test can feed them the answers this site's own cameras gave.

    /// <summary>Hikvision SADP: an XML ProbeMatch. Our own probe echoes back on the group too and is ignored.</summary>
    public static FoundCamera? ParseSadp(string xml, string from)
    {
        try
        {
            var root = XDocument.Parse(xml).Root;
            if (root is null || root.Name.LocalName != "ProbeMatch") return null;
            string? V(string n) => root.Element(n)?.Value is { Length: > 0 } v ? v.Trim() : null;
            bool? B(string n) => V(n) is { } v ? v.Equals("true", StringComparison.OrdinalIgnoreCase) : null;

            return new FoundCamera
            {
                Address = V("IPv4Address") ?? from,
                Mac = V("MAC"),
                Vendor = "Hikvision family",
                Model = V("DeviceDescription"),
                Serial = V("DeviceSN"),
                Firmware = V("SoftwareVersion"),
                Activated = B("Activated"),
                Dhcp = B("DHCP"),
                FoundBy = [BySadp]
            };
        }
        catch { return null; }
    }

    /// <summary>Dahua DHIP: a 32-byte header and a JSON <c>client.notifyDevInfo</c>.</summary>
    public static FoundCamera? ParseDahua(byte[] packet, string from)
    {
        try
        {
            if (packet.Length <= 32 || Encoding.ASCII.GetString(packet, 4, 4) != "DHIP") return null;
            var json = Encoding.UTF8.GetString(packet, 32, packet.Length - 32).TrimEnd('\0', '\n', '\r');
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (!root.TryGetProperty("params", out var p) || !p.TryGetProperty("deviceInfo", out var d)) return null;

            string? S(JsonElement e, string n) =>
                e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s ? s : null;

            string? ip = null; bool? dhcp = null;
            if (d.TryGetProperty("IPv4Address", out var v4))
            {
                ip = S(v4, "IPAddress");
                if (v4.TryGetProperty("DhcpEnable", out var de) && de.ValueKind is JsonValueKind.True or JsonValueKind.False)
                    dhcp = de.GetBoolean();
            }

            return new FoundCamera
            {
                Address = ip ?? from,
                Mac = S(root, "mac"),
                Vendor = "Dahua family",
                Model = S(d, "DeviceType"),
                Serial = S(d, "SerialNo"),
                Firmware = S(d, "Version"),
                Dhcp = dhcp,
                FoundBy = [ByDahua]
            };
        }
        catch { return null; }
    }

    /// <summary>
    /// Reolink: a fixed 388-byte record. Read by marker rather than by fixed offset where it can
    /// be: the MAC sits immediately before the AAAA0000 echo of our probe, the address string
    /// immediately after it, and the camera's own name 24 bytes after that.
    /// </summary>
    public static FoundCamera? ParseReolink(byte[] packet, string from)
    {
        if (packet.Length < 0x80) return null;
        var marker = packet.AsSpan().IndexOf(ReolinkProbe);
        if (marker < 0x30) return null;

        static string? Str(byte[] b, int at, int max)
        {
            if (at < 0 || at >= b.Length) return null;
            var end = Array.IndexOf(b, (byte)0, at, Math.Min(max, b.Length - at));
            var len = (end < 0 ? Math.Min(max, b.Length - at) : end) - at;
            if (len <= 0) return null;
            var s = Encoding.ASCII.GetString(b, at, len);
            return s.All(c => c >= 0x20 && c < 0x7F) ? s : null;
        }

        var ipAt = marker + 4;
        var ip = Str(packet, ipAt, 16);
        if (ip is null || !IPAddress.TryParse(ip, out _)) return null;

        // Every other field sits at a fixed distance from the marker, measured on all four of this
        // site's Reolinks: the model 0x2E before it, the MAC 0x18 before it, the camera's own name
        // 0x1C after it and its Reolink UID 0x7C after it.
        var macAt = marker - 0x18;
        var macBytes = packet.AsSpan(macAt, 6);
        var mac = macBytes.ContainsAnyExcept((byte)0) ? Convert.ToHexString(macBytes) : null;

        return new FoundCamera
        {
            Address = ip,
            Mac = mac,
            Vendor = "Reolink",
            Model = Str(packet, marker - 0x2E, 32),
            Name = Str(packet, marker + 0x1C, 64),
            Serial = Str(packet, marker + 0x7C, 32),
            FoundBy = [ByReolink]
        };
    }

    /// <summary>SSDP: an HTTP-shaped answer. Proves something is there and little else.</summary>
    public static FoundCamera? ParseSsdp(string text, string from) =>
        text.StartsWith("HTTP/1.1 200", StringComparison.OrdinalIgnoreCase)
            ? new FoundCamera { Address = from, FoundBy = [BySsdp] }
            : null;

    // ---------------------------------------------------------------------------------- helpers

    public static string? NormaliseMac(string? mac)
    {
        if (string.IsNullOrWhiteSpace(mac)) return null;
        var hex = new string(mac.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        return hex.Length == 12 ? string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2))) : null;
    }

    private static string HostOf(string host)
    {
        if (Uri.TryCreate(host, UriKind.Absolute, out var u)) return u.Host;
        return host.Split(':')[0];
    }

    private static uint ToUInt(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b.Length == 4 ? (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]) : uint.MaxValue;
    }

    public sealed record LocalSubnet(IPAddress Address, IPAddress Broadcast, string Base);

    /// <summary>
    /// The private /24s this machine sits on - which on an NVR is the camera network, and is what
    /// a sweep of 254 addresses can honestly cover. A larger subnet is searched only around this
    /// machine's own /24, and a CGNAT address (Tailscale, 100.64/10) is not a camera network.
    /// </summary>
    public static IEnumerable<LocalSubnet> LocalSubnets() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address))
            .Select(a =>
            {
                var b = a.Address.GetAddressBytes();
                return new LocalSubnet(a.Address, new IPAddress([b[0], b[1], b[2], 255]), $"{b[0]}.{b[1]}.{b[2]}");
            })
            .DistinctBy(l => l.Base);

    public static bool IsPrivate(IPAddress ip)
    {
        var b = ip.GetAddressBytes();
        return b[0] == 10 || (b[0] == 172 && b[1] is >= 16 and <= 31) || (b[0] == 192 && b[1] == 168);
    }
}

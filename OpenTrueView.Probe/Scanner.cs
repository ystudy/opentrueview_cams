using System.Net;
using System.Net.Sockets;

namespace OpenTrueView.Probe;

public sealed record ScanHit(IPAddress Address, int[] OpenPorts)
{
    public string Guess => OpenPorts switch
    {
        _ when OpenPorts.Contains(37777) => "Dahua / OEM (37777)",
        _ when OpenPorts.Contains(8000) => "Hikvision / OEM (8000)",
        _ when OpenPorts.Contains(554) => "RTSP source",
        _ when OpenPorts.Contains(8554) => "RTSP source (alt port)",
        _ => "ONVIF-ish"
    };
}

/// <summary>
/// Direct TCP sweep. WS-Discovery relies on multicast, which Windows Firewall and most
/// managed switches quietly drop, so a port sweep is the reliable fallback for finding
/// cameras you already own.
/// </summary>
public static class Scanner
{
    private static readonly int[] Ports = [554, 8554, 80, 8000, 37777, 88, 8080];

    public static async Task<IReadOnlyList<ScanHit>> SweepAsync(
        string cidrBase, int from, int to, int timeoutMs, CancellationToken ct = default)
    {
        var hits = new List<ScanHit>();
        var gate = new SemaphoreSlim(256);

        var tasks = Enumerable.Range(from, to - from + 1).Select(async i =>
        {
            var ip = IPAddress.Parse($"{cidrBase}.{i}");
            await gate.WaitAsync(ct);
            try
            {
                var open = new List<int>();
                foreach (var port in Ports)
                    if (await IsOpenAsync(ip, port, timeoutMs, ct))
                        open.Add(port);

                // 8000/88/8080 are common web-app ports too, so on their own they produce
                // false positives (a Heimdall dashboard looks identical to a camera here).
                // Only RTSP or a genuinely vendor-specific port counts as a real signal.
                var interesting = open.Any(p => p is 554 or 8554 or 37777);
                if (interesting) lock (hits) hits.Add(new ScanHit(ip, [.. open]));
            }
            finally { gate.Release(); }
        });

        await Task.WhenAll(tasks);
        return hits.OrderBy(h => h.Address.GetAddressBytes()[3]).ToList();
    }

    private static async Task<bool> IsOpenAsync(IPAddress ip, int port, int timeoutMs, CancellationToken ct)
    {
        using var client = new TcpClient();
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeoutMs);
        try
        {
            await client.ConnectAsync(ip, port, cts.Token);
            return client.Connected;
        }
        catch { return false; }
    }
}

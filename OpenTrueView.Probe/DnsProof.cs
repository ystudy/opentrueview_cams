using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;

namespace OpenTrueView.Probe;

/// <summary>
/// Putting a Let's Encrypt DNS answer in place and taking it away again, at Dynu - the DNS this
/// site's <c>mpms.aptcams.com</c> already lives at, and the reason a certificate can be had here
/// without port 80, which Blue Iris is using.
///
/// <para>Against Dynu's API v2 as its own OpenAPI document describes it (read 2026-12-21, not
/// guessed): <c>GET /dns/getroot/{hostname}</c> answers the domain id and the node,
/// <c>POST /dns/{id}/record</c> with <c>recordType: TXT</c> and <c>textData</c> adds one and answers
/// its id, <c>DELETE /dns/{id}/record/{recordId}</c> removes it. The key goes in an
/// <c>API-Key</c> header, never the URL - URLs land in logs on both ends. It is a different
/// credential from the IP Update Password the DDNS loop uses; Dynu issues it under
/// Control Panel, API Credentials.</para>
/// </summary>
public sealed class DynuDns(string apiKey, HttpClient? http = null) : IDisposable
{
    public const string Api = "https://api.dynu.com/v2";
    public const string WhereTheKeyIs = "https://www.dynu.com/ControlPanel/APICredentials";

    private readonly HttpClient _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(20) };

    public void Dispose() => _http.Dispose();

    /// <summary>The <c>_acme-challenge</c> node under a domain, for a name whose node Dynu reports.</summary>
    public static string ChallengeNode(string node) =>
        string.IsNullOrEmpty(node) ? "_acme-challenge" : $"_acme-challenge.{node}";

    public async Task<(int DomainId, string Node, string Domain)> RootAsync(string hostname, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Get, $"/dns/getroot/{Uri.EscapeDataString(hostname)}", null, ct);
        return (json["id"]!.GetValue<int>(), json["node"]?.GetValue<string>() ?? "",
            json["domainName"]?.GetValue<string>() ?? "");
    }

    /// <summary>
    /// The record as lego's Dynu provider sends it: TTL 300, and the domain and full hostname
    /// beside the node. Measured against this site's account on 2026-12-21, Dynu accepts this and
    /// the bare minimum alike - the fields were never why it answered 501. See <see cref="Body"/>.
    /// </summary>
    public static JsonObject TxtRecord(string domain, string node, string value) => new()
    {
        ["domainName"] = domain,
        ["nodeName"] = node,
        ["hostname"] = string.IsNullOrEmpty(node) ? domain : $"{node}.{domain}",
        ["recordType"] = "TXT",
        ["textData"] = value,
        ["ttl"] = 300,
        ["state"] = true
    };

    public async Task<int> AddTxtAsync(int domainId, string domain, string node, string value, CancellationToken ct)
    {
        var json = await SendAsync(HttpMethod.Post, $"/dns/{domainId}/record", TxtRecord(domain, node, value), ct);
        return json["id"]!.GetValue<int>();
    }

    public Task RemoveAsync(int domainId, int recordId, CancellationToken ct) =>
        SendAsync(HttpMethod.Delete, $"/dns/{domainId}/record/{recordId}", null, ct);

    private async Task<JsonNode> SendAsync(HttpMethod method, string path, JsonNode? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, Api + path);
        request.Headers.Add("API-Key", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        if (body is not null) request.Content = Body(body);

        using var response = await _http.SendAsync(request, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        JsonNode? json = null;
        try { json = text.Length > 0 ? JsonNode.Parse(text) : null; } catch { }

        var error = ErrorIn((int)response.StatusCode, json, text);
        if (error is not null)
            throw new InvalidOperationException(error.Value.Status == 401
                ? $"Dynu refused the API key ({error.Value.Message}). It is the key under Control Panel, API Credentials - not the IP Update Password."
                : $"Dynu said: {error.Value.Message}");

        return json ?? new JsonObject();
    }

    /// <summary>
    /// The request body, with its length known before it is sent. <c>JsonContent</c> is the
    /// obvious choice and does not know its length, so .NET sends it chunked - and Dynu does not
    /// read a chunked body: it answers <c>501 Argument Exception: Invalid.</c>, the same as for a
    /// record that is genuinely wrong. Measured on 2026-12-21 by sending one record both ways
    /// against this site's own account: accepted with a length, refused chunked, every other
    /// difference held still. It is what failed the first two real issuances.
    /// </summary>
    public static HttpContent Body(JsonNode body) =>
        new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");

    /// <summary>
    /// Whether an answer from Dynu is a refusal, and Dynu's own words for it. Its OpenAPI
    /// document nests the reason under <c>exception</c>; what it actually sent on 2026-12-21 was
    /// not that, so the reason was dropped and the site saw "HTTP 501" alone. So both shapes are
    /// read - nested, and <c>statusCode</c>/<c>type</c>/<c>message</c> at the top - a status in
    /// the body is believed as well as the HTTP one, and when no reason can be found the start
    /// of the body is shown rather than nothing. The body never carries the key: it goes in a
    /// header and Dynu does not echo it.
    /// </summary>
    public static (int Status, string Message)? ErrorIn(int httpStatus, JsonNode? json, string text)
    {
        var obj = json as JsonObject;
        var inner = obj?["exception"] as JsonObject ?? obj;
        int? bodyStatus = null;
        try { bodyStatus = (inner?["statusCode"] ?? obj?["statusCode"])?.GetValue<int>(); } catch { }

        var failed = httpStatus is < 200 or > 299 || obj?["exception"] is JsonObject
                     || bodyStatus is int b && b / 100 != 2;
        if (!failed) return null;

        var status = httpStatus is < 200 or > 299 ? httpStatus : bodyStatus ?? httpStatus;
        string? Str(string k) { try { return inner?[k]?.GetValue<string>(); } catch { return null; } }
        var message = Str("message");
        var type = Str("type");

        var said = (type, message) switch
        {
            (not null, not null) when !message.StartsWith(type, StringComparison.OrdinalIgnoreCase) => $"{type}: {message}",
            (_, not null) => message,
            (not null, null) => type,
            _ => text.Trim().Length == 0 ? "nothing" : text.Trim()[..Math.Min(text.Trim().Length, 300)]
        };
        return (status, $"HTTP {status} - {said}");
    }
}

/// <summary>
/// Asking DNS whether a TXT record is there yet - one UDP question, written out by hand the way
/// the STUN and SNTP clients are, because .NET has no TXT lookup and a package for one would be
/// this project's first dependency.
///
/// <para>Used to wait until Let's Encrypt will see the answer: telling it to check before the
/// record has reached the name's own servers fails the order outright and spends a rate-limited
/// attempt. Asked of the name's own nameservers where they can be found, because a public
/// resolver asked too early caches the "not there" for minutes.</para>
/// </summary>
public static class DnsTxt
{
    public static readonly string[] Public = ["1.1.1.1", "8.8.8.8"];

    /// <summary>The TXT strings at a name, from one server. Empty when there are none or no answer.</summary>
    public static async Task<IReadOnlyList<string>> AskAsync(string name, string server, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var query = Build(name, type: 16, out var id);
        await udp.SendAsync(query, new IPEndPoint(IPAddress.Parse(server), 53), ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var reply = await udp.ReceiveAsync(timeout.Token);
            return Parse(reply.Buffer, id, wantType: 16).Select(rdata => ReadTxt(rdata)).ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }

    /// <summary>
    /// After every nameserver answers, how much longer to wait before Let's Encrypt is asked.
    /// Dynu's slowest measured at 11.5s behind its fastest; this covers a server that answers
    /// from here before the copy a validator elsewhere reaches has caught up.
    /// </summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(15);

    /// <summary>
    /// The zones a record could live in, closest first - never the bare top-level domain.
    /// <c>_acme-challenge.mpms.aptcams.com</c> gives <c>mpms.aptcams.com</c> then
    /// <c>aptcams.com</c>: at Dynu <c>mpms.aptcams.com</c> is a domain of its own, and taking the
    /// last two labels would ask the parent's servers about a zone they may not serve.
    /// </summary>
    public static IReadOnlyList<string> Zones(string record)
    {
        var labels = record.TrimEnd('.').Split('.');
        return Enumerable.Range(1, Math.Max(0, labels.Length - 2))
            .Select(i => string.Join('.', labels.Skip(i))).ToList();
    }

    /// <summary>The servers that have not yet answered with the record, in their own order.</summary>
    public static IReadOnlyList<string> Missing(IReadOnlyList<string> servers, IReadOnlySet<string> showing) =>
        servers.Where(s => !showing.Contains(s)).ToList();

    /// <summary>The nameservers for a zone, asked of a public resolver, as addresses.</summary>
    public static async Task<IReadOnlyList<string>> NameserversAsync(string zone, CancellationToken ct)
    {
        using var udp = new UdpClient(AddressFamily.InterNetwork);
        var query = Build(zone, type: 2, out var id);
        await udp.SendAsync(query, new IPEndPoint(IPAddress.Parse(Public[0]), 53), ct);

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(4));
        try
        {
            var reply = await udp.ReceiveAsync(timeout.Token);
            var names = Parse(reply.Buffer, id, wantType: 2, decodeNames: true);
            var addresses = new List<string>();
            foreach (var host in names)
            {
                try
                {
                    var found = await Dns.GetHostAddressesAsync(Encoding.ASCII.GetString(host), AddressFamily.InterNetwork, ct);
                    addresses.AddRange(found.Select(a => a.ToString()));
                }
                catch { }
            }
            return addresses.Distinct().ToList();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return [];
        }
    }

    public static byte[] Build(string name, ushort type, out ushort id)
    {
        id = (ushort)Random.Shared.Next(1, 65535);
        var q = new List<byte> { (byte)(id >> 8), (byte)id, 0x01, 0x00, 0, 1, 0, 0, 0, 0, 0, 0 };
        foreach (var label in name.TrimEnd('.').Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            q.Add((byte)bytes.Length);
            q.AddRange(bytes);
        }
        q.Add(0);
        q.AddRange([(byte)(type >> 8), (byte)type, 0, 1]);
        return q.ToArray();
    }

    /// <summary>The RDATA of every answer of one type. With <paramref name="decodeNames"/>, each is
    /// a domain name decoded to dotted text (NS answers use compression).</summary>
    public static List<byte[]> Parse(byte[] m, ushort id, ushort wantType, bool decodeNames = false)
    {
        var found = new List<byte[]>();
        if (m.Length < 12 || ((m[0] << 8) | m[1]) != id) return found;

        var qd = (m[4] << 8) | m[5];
        var an = (m[6] << 8) | m[7];
        var i = 12;
        for (var q = 0; q < qd; q++) { i = SkipName(m, i) + 4; }

        for (var a = 0; a < an && i < m.Length; a++)
        {
            i = SkipName(m, i);
            if (i + 10 > m.Length) break;
            var type = (m[i] << 8) | m[i + 1];
            var length = (m[i + 8] << 8) | m[i + 9];
            var start = i + 10;
            if (start + length > m.Length) break;
            if (type == wantType)
                found.Add(decodeNames ? Encoding.ASCII.GetBytes(ReadName(m, start)) : m[start..(start + length)]);
            i = start + length;
        }
        return found;
    }

    /// <summary>A TXT RDATA is one or more length-prefixed strings, joined.</summary>
    public static string ReadTxt(byte[] rdata)
    {
        var sb = new StringBuilder();
        for (var i = 0; i < rdata.Length;)
        {
            var n = rdata[i++];
            sb.Append(Encoding.ASCII.GetString(rdata, i, Math.Min(n, rdata.Length - i)));
            i += n;
        }
        return sb.ToString();
    }

    private static int SkipName(byte[] m, int i)
    {
        while (i < m.Length)
        {
            var b = m[i];
            if (b == 0) return i + 1;
            if ((b & 0xC0) == 0xC0) return i + 2;
            i += b + 1;
        }
        return i;
    }

    private static string ReadName(byte[] m, int i)
    {
        var labels = new List<string>();
        for (var hops = 0; i < m.Length && hops < 20; hops++)
        {
            var b = m[i];
            if (b == 0) break;
            if ((b & 0xC0) == 0xC0) { i = ((b & 0x3F) << 8) | m[i + 1]; continue; }
            labels.Add(Encoding.ASCII.GetString(m, i + 1, b));
            i += b + 1;
        }
        return string.Join('.', labels);
    }
}

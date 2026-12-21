using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace OpenTrueView.Probe;

/// <summary>
/// Just enough of ACME (RFC 8555) to get a certificate from Let's Encrypt for one name - written
/// here rather than pulled in, the same line SOAP, RTSP, SNTP, STUN, DPAPI and the QR encoder held.
///
/// <para><b>Why a real certificate at all.</b> OpenTrueView's own certificate encrypts, and nothing
/// vouches for it, so every browser warns and the only safe answer is comparing a fingerprint by
/// hand - which nobody does on a phone. Worse, people learn to click through, and an attacker in
/// the middle produces the same warning. A certificate from Let's Encrypt for the site's own name
/// means no warning ever, so that a warning means something again.</para>
///
/// <para>Signed with an ES256 account key kept beside the config. The order is: account, order,
/// authorisation, challenge (DNS or HTTP - the caller proves the name), finalise with a CSR,
/// download. Everything that talks to Let's Encrypt is here; proving the name is the caller's, so
/// the same client serves Dynu, a hand-added TXT record and port 80.</para>
/// </summary>
public sealed class Acme : IDisposable
{
    public const string Production = "https://acme-v02.api.letsencrypt.org/directory";

    /// <summary>Let's Encrypt's test service: same protocol, generous rate limits, and a
    /// certificate no browser trusts. Everything is tried here first.</summary>
    public const string Staging = "https://acme-staging-v02.api.letsencrypt.org/directory";

    private readonly HttpClient _http;
    private readonly ECDsa _key;
    private readonly string _directoryUrl;
    private JsonObject? _directory;
    private string? _nonce;
    private string? _kid;

    public Acme(ECDsa accountKey, bool staging, HttpClient? http = null)
    {
        _key = accountKey;
        _directoryUrl = staging ? Staging : Production;
        _http = http ?? new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd("OpenTrueView-ACME/1");
    }

    public void Dispose() => _http.Dispose();

    // ------------------------------------------------------------------ the account key

    /// <summary>The JWK of an EC P-256 public key, members in the order RFC 7638 sorts them.</summary>
    public static string Jwk(ECDsa key)
    {
        var p = key.ExportParameters(false);
        return $"{{\"crv\":\"P-256\",\"kty\":\"EC\",\"x\":\"{B64(p.Q.X!)}\",\"y\":\"{B64(p.Q.Y!)}\"}}";
    }

    /// <summary>RFC 7638: SHA-256 over the canonical JWK - what a challenge's answer is built on.</summary>
    public static string Thumbprint(ECDsa key) => B64(SHA256.HashData(Encoding.UTF8.GetBytes(Jwk(key))));

    /// <summary>The key authorisation: token, a dot, the account's thumbprint.</summary>
    public static string KeyAuthorization(string token, ECDsa key) => $"{token}.{Thumbprint(key)}";

    /// <summary>What goes in the <c>_acme-challenge</c> TXT record for a DNS challenge.</summary>
    public static string DnsValue(string keyAuthorization) =>
        B64(SHA256.HashData(Encoding.UTF8.GetBytes(keyAuthorization)));

    public static string B64(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    // ------------------------------------------------------------------ the flow

    public sealed record Challenge(string Type, string Url, string Token, string KeyAuthorization);

    public sealed record Order(string Url, string Finalize, IReadOnlyList<string> Authorizations);

    public async Task EnsureAccountAsync(string? email, CancellationToken ct)
    {
        var payload = new JsonObject { ["termsOfServiceAgreed"] = true };
        if (!string.IsNullOrWhiteSpace(email))
            payload["contact"] = new JsonArray($"mailto:{email.Trim()}");

        var (response, _) = await PostAsync(await DirAsync("newAccount", ct), payload.ToJsonString(), useJwk: true, ct);
        _kid = response.Headers.Location?.ToString()
               ?? throw new AcmeException("Let's Encrypt did not say which account this is.");
    }

    public async Task<Order> NewOrderAsync(string name, CancellationToken ct)
    {
        var payload = new JsonObject
        {
            ["identifiers"] = new JsonArray(new JsonObject { ["type"] = "dns", ["value"] = name })
        };
        var (response, body) = await PostAsync(await DirAsync("newOrder", ct), payload.ToJsonString(), useJwk: false, ct);
        var json = JsonNode.Parse(body)!;

        return new Order(
            response.Headers.Location?.ToString() ?? throw new AcmeException("No order address came back."),
            json["finalize"]!.GetValue<string>(),
            json["authorizations"]!.AsArray().Select(a => a!.GetValue<string>()).ToList());
    }

    /// <summary>The challenges Let's Encrypt offers for one authorisation, with their answers worked
    /// out. Null when the authorisation is already valid - a name proved recently need not be again.</summary>
    public async Task<IReadOnlyList<Challenge>?> ChallengesAsync(string authorization, CancellationToken ct)
    {
        var json = JsonNode.Parse(await PostAsGetAsync(authorization, ct))!;
        if (json["status"]?.GetValue<string>() == "valid") return null;

        // Only the challenges this client can answer, and only ones carrying a token - Let's
        // Encrypt also offers newer types shaped differently (found on staging, 2026-12-21), and
        // reading one of those as if it were dns-01 threw before any could be used.
        return json["challenges"]!.AsArray()
            .Where(c => c?["token"] is not null && c["type"] is not null && c["url"] is not null)
            .Select(c => new Challenge(
                c!["type"]!.GetValue<string>(),
                c["url"]!.GetValue<string>(),
                c["token"]!.GetValue<string>(),
                KeyAuthorization(c["token"]!.GetValue<string>(), _key)))
            .ToList();
    }

    /// <summary>Tell Let's Encrypt the answer is in place, and wait for its verdict.</summary>
    public async Task AnswerAsync(Challenge challenge, string authorization, CancellationToken ct)
    {
        await PostAsync(challenge.Url, "{}", useJwk: false, ct);

        for (var i = 0; i < 40; i++)
        {
            await Task.Delay(TimeSpan.FromSeconds(i == 0 ? 2 : 4), ct);
            var json = JsonNode.Parse(await PostAsGetAsync(authorization, ct))!;
            var status = json["status"]?.GetValue<string>();
            if (status == "valid") return;
            if (status == "invalid")
            {
                var why = json["challenges"]?.AsArray()
                    .Select(c => c?["error"]?["detail"]?.GetValue<string>()).FirstOrDefault(d => d is not null);
                throw new AcmeException($"Let's Encrypt could not confirm the name: {why ?? "no reason given"}");
            }
        }

        throw new AcmeException("Let's Encrypt did not finish checking within about three minutes.");
    }

    /// <summary>Finalise with a fresh key, wait for issue, and return the certificate with its key.</summary>
    public async Task<X509Certificate2> FinishAsync(Order order, string name, CancellationToken ct)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest($"CN={name}", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        san.AddDnsName(name);
        request.CertificateExtensions.Add(san.Build());
        var csr = request.CreateSigningRequest();

        await PostAsync(order.Finalize, new JsonObject { ["csr"] = B64(csr) }.ToJsonString(), useJwk: false, ct);

        string? certificateUrl = null;
        for (var i = 0; i < 40 && certificateUrl is null; i++)
        {
            var json = JsonNode.Parse(await PostAsGetAsync(order.Url, ct))!;
            switch (json["status"]?.GetValue<string>())
            {
                case "valid": certificateUrl = json["certificate"]!.GetValue<string>(); break;
                case "invalid": throw new AcmeException("Let's Encrypt refused to issue the certificate.");
                default: await Task.Delay(TimeSpan.FromSeconds(3), ct); break;
            }
        }

        if (certificateUrl is null) throw new AcmeException("The certificate was not issued within about two minutes.");

        var pem = await PostAsGetAsync(certificateUrl, ct);
        var leaf = X509Certificate2.CreateFromPem(pem);
        using var withKey = leaf.CopyWithPrivateKey(key);

        // Round-tripped through PKCS#12 so the key is exportable and persisted the way every
        // other certificate here is, rather than an ephemeral handle that cannot be saved. The
        // chain - Let's Encrypt's intermediate - is kept in the file too, so Kestrel sends it.
        var chain = new X509Certificate2Collection();
        chain.ImportFromPem(pem);
        var all = new X509Certificate2Collection { withKey };
        foreach (var c in chain.Skip(1)) all.Add(c);

        return X509CertificateLoader.LoadPkcs12(all.Export(X509ContentType.Pkcs12)!, null, X509KeyStorageFlags.Exportable);
    }

    // ------------------------------------------------------------------ the wire

    private async Task<string> DirAsync(string name, CancellationToken ct)
    {
        _directory ??= JsonNode.Parse(await _http.GetStringAsync(_directoryUrl, ct))!.AsObject();
        return _directory[name]?.GetValue<string>() ?? throw new AcmeException($"Let's Encrypt's directory has no {name}.");
    }

    private async Task<string> NonceAsync(CancellationToken ct)
    {
        if (_nonce is { } n) { _nonce = null; return n; }

        using var head = new HttpRequestMessage(HttpMethod.Head, await DirAsync("newNonce", ct));
        using var response = await _http.SendAsync(head, ct);
        return response.Headers.TryGetValues("Replay-Nonce", out var v) ? v.First()
            : throw new AcmeException("Let's Encrypt gave no nonce.");
    }

    private async Task<string> PostAsGetAsync(string url, CancellationToken ct) =>
        (await PostAsync(url, null, useJwk: false, ct)).Body;

    /// <summary>
    /// A signed POST. A <c>badNonce</c> is retried once with the fresh nonce the refusal carried -
    /// RFC 8555 says to, and it is the one error that is the protocol's rather than the request's.
    /// </summary>
    private async Task<(HttpResponseMessage Response, string Body)> PostAsync(
        string url, string? payload, bool useJwk, CancellationToken ct, bool retried = false)
    {
        var protectedHeader = new JsonObject
        {
            ["alg"] = "ES256",
            ["nonce"] = await NonceAsync(ct),
            ["url"] = url
        };
        if (useJwk) protectedHeader["jwk"] = JsonNode.Parse(Jwk(_key));
        else protectedHeader["kid"] = _kid ?? throw new AcmeException("No account yet.");

        var p = B64(Encoding.UTF8.GetBytes(protectedHeader.ToJsonString()));
        var b = payload is null ? "" : B64(Encoding.UTF8.GetBytes(payload));
        var signature = B64(_key.SignData(Encoding.ASCII.GetBytes($"{p}.{b}"), HashAlgorithmName.SHA256));

        var body = $"{{\"protected\":\"{p}\",\"payload\":\"{b}\",\"signature\":\"{signature}\"}}";
        using var content = new StringContent(body, Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/jose+json");

        var response = await _http.PostAsync(url, content, ct);
        var text = await response.Content.ReadAsStringAsync(ct);

        if (response.Headers.TryGetValues("Replay-Nonce", out var next)) _nonce = next.First();

        if (!response.IsSuccessStatusCode)
        {
            string? type = null, detail = null;
            try
            {
                var problem = JsonNode.Parse(text);
                type = problem?["type"]?.GetValue<string>();
                detail = problem?["detail"]?.GetValue<string>();
            }
            catch (JsonException) { }

            if (!retried && type?.EndsWith(":badNonce") == true)
                return await PostAsync(url, payload, useJwk, ct, retried: true);

            throw new AcmeException(detail is not null
                ? $"Let's Encrypt said: {detail}"
                : $"Let's Encrypt answered {(int)response.StatusCode}.");
        }

        return (response, text);
    }
}

public sealed class AcmeException(string message) : Exception(message);

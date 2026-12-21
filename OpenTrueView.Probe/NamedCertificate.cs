using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>Where the certificate for the site's own name comes from. Each site chooses.</summary>
public enum CertificateSource
{
    /// <summary>OpenTrueView's own, as always. The default, so nothing changes until a site chooses.</summary>
    SelfSigned,

    /// <summary>Let's Encrypt, for the site's own name, renewed automatically where it can be.</summary>
    LetsEncrypt,

    /// <summary>A certificate the site already has, uploaded as a .pfx.</summary>
    File
}

/// <summary>How Let's Encrypt is shown the site owns the name.</summary>
public enum NameProof
{
    /// <summary>A TXT record put in place through Dynu's API. Automatic, renewals included, and
    /// needs no port 80 - which on this site Blue Iris is using.</summary>
    Dynu,

    /// <summary>A TXT record somebody adds by hand at whatever DNS provider has the name. Works
    /// anywhere; every renewal needs the same hand step, about every sixty days.</summary>
    DnsByHand,

    /// <summary>Let's Encrypt fetches a file from port 80. Automatic, but port 80 has to reach
    /// OpenTrueView from the internet - a router forward, and nothing else on the machine using it.</summary>
    Port80
}

/// <summary>
/// The site's choice of certificate, beside the config in <c>web-cert-source.json</c>, with the
/// Dynu key and the Let's Encrypt account key sealed the way a camera password is. A file of its
/// own rather than a block in <c>opentrueview.json</c>, for the same reason the accounts have one:
/// that file is copied between machines and pasted into support tickets.
/// </summary>
public sealed record CertificateChoice
{
    public CertificateSource Source { get; init; } = CertificateSource.SelfSigned;
    public NameProof Proof { get; init; } = NameProof.Dynu;

    /// <summary>The name the certificate is for: mpms.aptcams.com, cameras.example.com.</summary>
    public string? Name { get; init; }

    /// <summary>Optional - Let's Encrypt writes here if a certificate is about to lapse unrenewed.</summary>
    public string? Email { get; init; }

    /// <summary>Let's Encrypt's test service: an untrusted certificate, generous limits. Try here first.</summary>
    public bool Staging { get; init; }

    public Secret? DynuKey { get; init; }
    public Secret? AccountKey { get; init; }

    public DateTimeOffset? Issued { get; init; }
    public DateTimeOffset? Expires { get; init; }
    public DateTimeOffset? LastAttempt { get; init; }
    public string? LastError { get; init; }
}

/// <summary>
/// The certificate for the site's own name - Let's Encrypt's or an uploaded one - and getting it.
/// OpenTrueView's self-signed certificate (<see cref="WebCertificate"/>) is untouched and stays in
/// use for everything this one does not name: an IP address, a Tailscale address, and **the
/// phone's API-only port always**, because the phone pins that certificate's fingerprint and must
/// not have to pair again because the site got a real certificate.
/// </summary>
public static class NamedCertificate
{
    /// <summary>Renew a Let's Encrypt certificate this long before it lapses. Let's Encrypt's own
    /// advice is a third of the 90-day life; this keeps three weeks to notice a renewal failing.</summary>
    public static readonly TimeSpan RenewWithin = TimeSpan.FromDays(30);

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) }
    };

    public static string ChoicePath() =>
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath()) ?? ".", "web-cert-source.json");

    public static string CertificatePath() =>
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath()) ?? ".", "web-cert-named.pfx");

    public static CertificateChoice Load(string? path = null)
    {
        path ??= ChoicePath();
        if (!File.Exists(path)) return new CertificateChoice();
        try { return JsonSerializer.Deserialize<CertificateChoice>(File.ReadAllText(path), Json) ?? new(); }
        catch (JsonException ex) { throw new InvalidDataException($"{path} is not valid JSON: {ex.Message}", ex); }
    }

    public static void Save(CertificateChoice choice, string? path = null)
    {
        path ??= ChoicePath();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(choice, Json));
        if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        SecureFile.Harden(path);
    }

    /// <summary>The certificate for the site's name, or null when the site uses the self-signed one.</summary>
    public static X509Certificate2? LoadCertificate() =>
        Load() is { Source: not CertificateSource.SelfSigned } ? WebCertificate.Load(CertificatePath()) : null;

    // ------------------------------------------------------------------ which certificate a connection gets

    /// <summary>Whether a certificate names this host, a wildcard covering one label included.</summary>
    public static bool Covers(X509Certificate2 cert, string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;
        host = host.TrimEnd('.').ToLowerInvariant();

        foreach (var name in WebCertificate.NamesIn(cert).Select(n => n.ToLowerInvariant()))
        {
            if (name == host) return true;
            if (name.StartsWith("*.") && host.IndexOf('.') is var dot and > 0 && host[(dot + 1)..] == name[2..])
                return true;
        }
        return false;
    }

    /// <summary>
    /// The one decision about which certificate a TLS connection is handed. The phone's port always
    /// gets the self-signed one it pinned; anything else gets the named certificate when the browser
    /// asked for a name it covers and it has not lapsed; otherwise the self-signed one, as always.
    /// </summary>
    public static X509Certificate2 Pick(
        X509Certificate2 selfSigned, X509Certificate2? named, string? requestedName, bool phonePort, DateTimeOffset now)
    {
        if (phonePort || named is null) return selfSigned;
        if (named.NotAfter.ToUniversalTime() <= now.UtcDateTime) return selfSigned;
        return Covers(named, requestedName) ? named : selfSigned;
    }

    /// <summary>Whether a Let's Encrypt certificate is due for renewal - or was never obtained.</summary>
    public static bool Due(CertificateChoice choice, DateTimeOffset now) =>
        choice.Source == CertificateSource.LetsEncrypt &&
        (choice.Expires is not { } until || until - now < RenewWithin);

    // ------------------------------------------------------------------ getting one

    /// <summary>Answers for port 80, by token - what the port-80 listener serves while a check runs.</summary>
    public static readonly ConcurrentDictionary<string, string> Port80Answers = new();

    /// <summary>
    /// A Let's Encrypt order that is waiting on somebody to add a TXT record by hand. Kept for the
    /// web app between the "here is the record" step and the "I have added it" step.
    /// </summary>
    public sealed class Waiting(Acme acme, Acme.Order order, string authorization, Acme.Challenge challenge, string name)
    {
        public Acme Acme { get; } = acme;
        public Acme.Order Order { get; } = order;
        public string Authorization { get; } = authorization;
        public Acme.Challenge Challenge { get; } = challenge;
        public string Name { get; } = name;
        public string RecordName => $"_acme-challenge.{Name}";
        public string RecordValue => Acme.DnsValue(Challenge.KeyAuthorization);
        public DateTimeOffset Started { get; } = DateTimeOffset.UtcNow;
    }

    /// <summary>
    /// Get a certificate for the chosen name and store it. For <see cref="NameProof.DnsByHand"/>
    /// this stops at the record to add and hands back a <see cref="Waiting"/>; call
    /// <see cref="FinishByHandAsync"/> once it is in place. Every other proof runs to the end.
    /// </summary>
    public static async Task<(CertificateChoice Choice, Waiting? Waiting)> ObtainAsync(
        CertificateChoice choice, Action<string> say, CancellationToken ct)
    {
        var name = (choice.Name ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        if (!LooksLikeAName(name))
            throw new InvalidOperationException("Give the name the certificate is for, like cameras.example.com.");

        var (key, sealedKey) = AccountKey(choice);
        choice = choice with { AccountKey = sealedKey, LastAttempt = DateTimeOffset.UtcNow, LastError = null };

        var acme = new Acme(key, choice.Staging);
        try
        {
            say($"Asking Let's Encrypt{(choice.Staging ? " (staging - an untrusted test certificate)" : "")} for {name}.");
            await acme.EnsureAccountAsync(choice.Email, ct);
            var order = await acme.NewOrderAsync(name, ct);

            foreach (var authorization in order.Authorizations)
            {
                var challenges = await acme.ChallengesAsync(authorization, ct);
                if (challenges is null) { say("Let's Encrypt already trusts this machine with the name."); continue; }

                var type = choice.Proof == NameProof.Port80 ? "http-01" : "dns-01";
                var challenge = challenges.FirstOrDefault(c => c.Type == type)
                    ?? throw new AcmeException($"Let's Encrypt did not offer a {type} check for this name.");

                switch (choice.Proof)
                {
                    case NameProof.DnsByHand:
                        say($"Add a TXT record named _acme-challenge.{name} with the value shown, then continue.");
                        return (choice, new Waiting(acme, order, authorization, challenge, name));

                    case NameProof.Dynu:
                        await ProveWithDynuAsync(acme, choice, name, authorization, challenge, say, ct);
                        break;

                    case NameProof.Port80:
                        Port80Answers[challenge.Token] = challenge.KeyAuthorization;
                        try
                        {
                            say("Let's Encrypt is fetching the check file from port 80.");
                            await acme.AnswerAsync(challenge, authorization, ct);
                        }
                        finally { Port80Answers.TryRemove(challenge.Token, out _); }
                        break;
                }
            }

            var done = await FinishAsync(acme, order, name, choice, say, ct);
            acme.Dispose();
            return (done, null);
        }
        catch
        {
            acme.Dispose();
            throw;
        }
    }

    public static async Task<CertificateChoice> FinishByHandAsync(
        Waiting waiting, CertificateChoice choice, Action<string> say, CancellationToken ct)
    {
        try
        {
            await WaitForTxtAsync(waiting.RecordName, waiting.RecordValue, say, ct);
            say("Asking Let's Encrypt to check it.");
            await waiting.Acme.AnswerAsync(waiting.Challenge, waiting.Authorization, ct);
            return await FinishAsync(waiting.Acme, waiting.Order, waiting.Name, choice, say, ct);
        }
        finally
        {
            waiting.Acme.Dispose();
        }
    }

    private static async Task ProveWithDynuAsync(
        Acme acme, CertificateChoice choice, string name, string authorization, Acme.Challenge challenge,
        Action<string> say, CancellationToken ct)
    {
        var apiKey = choice.DynuKey?.Reveal()
            ?? throw new InvalidOperationException("No Dynu API key is stored. Enter it on the Remote access tab.");

        using var dynu = new DynuDns(apiKey);
        var (domainId, node, domain) = await dynu.RootAsync(name, ct);
        var recordNode = DynuDns.ChallengeNode(node);
        var value = Acme.DnsValue(challenge.KeyAuthorization);

        say($"Adding the TXT record {recordNode}.{domain} at Dynu.");
        var recordId = await dynu.AddTxtAsync(domainId, domain, recordNode, value, ct);
        try
        {
            await WaitForTxtAsync($"_acme-challenge.{name}", value, say, ct);
            say("Asking Let's Encrypt to check it.");
            await acme.AnswerAsync(challenge, authorization, ct);
        }
        finally
        {
            // Always taken away again, success or not: a stale challenge record is clutter at best,
            // and the next renewal makes its own.
            try { await dynu.RemoveAsync(domainId, recordId, CancellationToken.None); say("Removed the TXT record again."); }
            catch (Exception ex) { say($"Could not remove the TXT record ({ex.Message}) - remove it at Dynu by hand."); }
        }
    }

    /// <summary>
    /// Wait until the record answers with the value, from the name's own nameservers where they can
    /// be found, so Let's Encrypt is not asked to check before it can see it.
    /// </summary>
    /// <summary>
    /// Waits until EVERY nameserver for the record's zone answers with it, then a little longer.
    /// The first version asked two of them and stopped at the first that answered - and Dynu's
    /// are not in step: measured 2026-12-21, a new record reached ns3-ns6 in 2s and ns1-ns2 in
    /// 11.5s. It asked ns5 and ns6, said "visible" after 2s, and Let's Encrypt - which asks
    /// from several places, of whichever server it reaches - asked one of the slow two and
    /// failed the order: "No TXT record found". Hence all of them, and then a margin, because
    /// "every server we can see answers" is still only what is true from here.
    /// </summary>
    private static async Task WaitForTxtAsync(string record, string value, Action<string> say, CancellationToken ct)
    {
        IReadOnlyList<string> servers = [];
        foreach (var zone in DnsTxt.Zones(record))
        {
            servers = await DnsTxt.NameserversAsync(zone, ct);
            if (servers.Count > 0) break;
        }
        if (servers.Count == 0) servers = DnsTxt.Public;

        say($"Waiting until all {servers.Count} nameservers answer with the record ({string.Join(", ", servers)}).");
        var showing = new HashSet<string>();
        var deadline = DateTime.UtcNow + TimeSpan.FromMinutes(4);
        while (true)
        {
            foreach (var server in DnsTxt.Missing(servers, showing))
                if ((await DnsTxt.AskAsync(record, server, ct)).Contains(value)) showing.Add(server);

            var missing = DnsTxt.Missing(servers, showing);
            if (missing.Count == 0)
            {
                say($"Every nameserver has it. Waiting {DnsTxt.Margin.TotalSeconds:0}s more, because Let's Encrypt asks from several places.");
                await Task.Delay(DnsTxt.Margin, ct);
                return;
            }
            if (DateTime.UtcNow > deadline)
            {
                say($"After four minutes {string.Join(", ", missing)} still do not answer with it; asking Let's Encrypt anyway.");
                return;
            }
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
        }
    }

    private static async Task<CertificateChoice> FinishAsync(
        Acme acme, Acme.Order order, string name, CertificateChoice choice, Action<string> say, CancellationToken ct)
    {
        say("Confirmed. Collecting the certificate.");
        var cert = await acme.FinishAsync(order, name, ct);
        WebCertificate.Store(cert, CertificatePath(), say);

        say($"Done: {name}, good until {cert.NotAfter:yyyy-MM-dd}.");
        return choice with
        {
            Source = CertificateSource.LetsEncrypt,
            Name = name,
            Issued = DateTimeOffset.UtcNow,
            Expires = cert.NotAfter.ToUniversalTime(),
            LastError = null
        };
    }

    /// <summary>
    /// Take a certificate the site already has. Refused unless it carries its private key, has not
    /// lapsed, and names something - a certificate that fails any of those would be served and
    /// fail in every browser, which is worse than not being taken.
    /// </summary>
    public static CertificateChoice Import(byte[] pfx, string? password, CertificateChoice choice, Action<string> say)
    {
        X509Certificate2 cert;
        try { cert = X509CertificateLoader.LoadPkcs12(pfx, password, X509KeyStorageFlags.Exportable); }
        catch (CryptographicException ex) { throw new InvalidOperationException($"That file did not open: {ex.Message}"); }

        if (!cert.HasPrivateKey)
            throw new InvalidOperationException("That certificate has no private key in it - export it as a .pfx with the key.");
        if (cert.NotAfter.ToUniversalTime() <= DateTime.UtcNow)
            throw new InvalidOperationException($"That certificate ran out on {cert.NotAfter:yyyy-MM-dd}.");

        var names = WebCertificate.NamesIn(cert);
        if (names.Count == 0)
            throw new InvalidOperationException("That certificate names nothing a browser would match.");

        WebCertificate.Store(cert, CertificatePath(), say);
        return choice with
        {
            Source = CertificateSource.File,
            Name = names[0],
            Issued = cert.NotBefore.ToUniversalTime(),
            Expires = cert.NotAfter.ToUniversalTime(),
            LastError = null
        };
    }

    public static bool LooksLikeAName(string name) =>
        name.Length is > 3 and < 254 && name.Contains('.') &&
        !System.Net.IPAddress.TryParse(name, out _) &&
        name.Split('.').All(l => l.Length is > 0 and < 64 &&
                                 l.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') &&
                                 !l.StartsWith('-') && !l.EndsWith('-'));

    private static (ECDsa Key, Secret Sealed) AccountKey(CertificateChoice choice)
    {
        if (choice.AccountKey?.Reveal() is { Length: > 0 } stored)
        {
            var existing = ECDsa.Create();
            existing.ImportPkcs8PrivateKey(Convert.FromBase64String(stored), out _);
            return (existing, choice.AccountKey);
        }

        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var sealedKey = Secret.Protect(Convert.ToBase64String(key.ExportPkcs8PrivateKey()), machineScope: true)
            ?? throw new InvalidOperationException("The Let's Encrypt account key could not be stored securely here.");
        return (key, sealedKey);
    }
}

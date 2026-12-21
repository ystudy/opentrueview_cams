using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Mvc;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

public sealed record CertificateChoiceRequest(
    string? Source, string? Proof, string? Name, string? Email, bool? Staging, string? DynuKey);

/// <summary>
/// Which certificate each TLS connection is handed, getting a Let's Encrypt one, and renewing it.
/// The decisions are <see cref="NamedCertificate"/>'s; this keeps the loaded certificates and runs
/// the one job at a time that talks to Let's Encrypt.
/// </summary>
public static class Certificates
{
    private static X509Certificate2? _selfSigned;
    private static X509Certificate2? _named;
    private static DateTime _namedStamp;
    private static DateTimeOffset _checked;
    private static readonly Lock Gate = new();

    /// <summary>The port the phone app pins its fingerprint on. Always the self-signed certificate.</summary>
    public static IReadOnlySet<int> PhonePorts { get; set; } = new HashSet<int>();

    public static void UseSelfSigned(X509Certificate2 cert) => _selfSigned = cert;

    /// <summary>
    /// Kestrel's certificate selector. Re-reads the named certificate when its file changes -
    /// checked at most once a minute - so a renewal is served without restarting anything.
    /// </summary>
    public static X509Certificate2? Select(int localPort, string? requestedName)
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _checked > TimeSpan.FromMinutes(1))
        {
            lock (Gate)
            {
                _checked = now;
                var path = NamedCertificate.CertificatePath();
                var stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
                if (stamp != _namedStamp)
                {
                    _namedStamp = stamp;
                    try { _named = NamedCertificate.LoadCertificate(); } catch { _named = null; }
                }
                else if (stamp != default && NamedCertificate.Load().Source == CertificateSource.SelfSigned)
                {
                    _named = null;
                }
            }
        }

        return _selfSigned is null ? _named
            : NamedCertificate.Pick(_selfSigned, _named, requestedName, PhonePorts.Contains(localPort), now);
    }

    /// <summary>Forget what was loaded, so a change made on the page takes effect on the next connection.</summary>
    public static void Reload() { lock (Gate) { _checked = default; _namedStamp = DateTime.MinValue.AddTicks(1); } }

    // ------------------------------------------------------------------ the one job

    private static readonly Lock JobGate = new();
    private static Task? _job;
    private static readonly List<string> JobLog = [];
    private static NamedCertificate.Waiting? _waiting;

    public static bool Running { get { lock (JobGate) return _job is { IsCompleted: false }; } }

    private static void Say(string line)
    {
        lock (JobGate)
        {
            JobLog.Add($"{DateTime.Now:HH:mm:ss}  {line}");
            if (JobLog.Count > 60) JobLog.RemoveAt(0);
        }
    }

    public static bool Start(Func<Task> work)
    {
        lock (JobGate)
        {
            if (_job is { IsCompleted: false }) return false;
            JobLog.Clear();
            _job = Task.Run(work);
            return true;
        }
    }

    private static async Task ObtainAsync(Actor by)
    {
        var choice = NamedCertificate.Load();
        try
        {
            var (after, waiting) = await NamedCertificate.ObtainAsync(choice, Say, CancellationToken.None);
            lock (JobGate) _waiting = waiting;
            NamedCertificate.Save(after);
            if (waiting is null) Done(after, by);
        }
        catch (Exception ex)
        {
            Say($"Failed: {ex.Message}");
            NamedCertificate.Save(NamedCertificate.Load() with { LastAttempt = DateTimeOffset.UtcNow, LastError = ex.Message });
        }
    }

    private static async Task ContinueAsync(Actor by)
    {
        NamedCertificate.Waiting? waiting;
        lock (JobGate) { waiting = _waiting; _waiting = null; }
        if (waiting is null) { Say("Nothing is waiting - start again."); return; }

        try
        {
            var after = await NamedCertificate.FinishByHandAsync(waiting, NamedCertificate.Load(), Say, CancellationToken.None);
            NamedCertificate.Save(after);
            Done(after, by);
        }
        catch (Exception ex)
        {
            Say($"Failed: {ex.Message}");
            NamedCertificate.Save(NamedCertificate.Load() with { LastAttempt = DateTimeOffset.UtcNow, LastError = ex.Message });
        }
    }

    private static void Done(CertificateChoice after, Actor by)
    {
        Reload();
        EventLog.Write(EventLog.CertificateReplaced, by, after.Name,
            $"Let's Encrypt{(after.Staging ? " staging (untrusted test certificate)" : "")}, good until {after.Expires:yyyy-MM-dd}");
    }

    /// <summary>
    /// Every six hours: renew a Let's Encrypt certificate that is due, where that can be done
    /// without a person. A by-hand DNS proof cannot, and says so on the page instead.
    /// </summary>
    public static async Task RenewLoopAsync(CancellationToken stopping)
    {
        await Task.Delay(TimeSpan.FromMinutes(2), stopping);
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                var choice = NamedCertificate.Load();
                if (NamedCertificate.Due(choice, DateTimeOffset.UtcNow) && choice.Proof != NameProof.DnsByHand &&
                    choice.Expires is not null)
                {
                    Start(async () =>
                    {
                        Say("Renewing - the certificate is within 30 days of running out.");
                        await ObtainAsync(Actor.System);
                    });
                }
            }
            catch { }

            try { await Task.Delay(TimeSpan.FromHours(6), stopping); } catch (OperationCanceledException) { }
        }
    }

    // ------------------------------------------------------------------ endpoints

    public static void Map(WebApplication app, bool port80Listening)
    {
        app.MapGet("/api/certificate", () =>
        {
            var choice = NamedCertificate.Load();
            var named = choice.Source == CertificateSource.SelfSigned ? null : WebCertificate.Load(NamedCertificate.CertificatePath());
            NamedCertificate.Waiting? waiting;
            string[] log;
            lock (JobGate) { waiting = _waiting; log = JobLog.ToArray(); }

            return Results.Ok(new
            {
                source = choice.Source.ToString(),
                proof = choice.Proof.ToString(),
                choice.Name,
                choice.Email,
                choice.Staging,
                hasDynuKey = choice.DynuKey is not null,
                choice.Issued,
                choice.Expires,
                choice.LastAttempt,
                choice.LastError,
                due = NamedCertificate.Due(choice, DateTimeOffset.UtcNow),
                byHandRenewal = choice.Source == CertificateSource.LetsEncrypt && choice.Proof == NameProof.DnsByHand,
                named = named is null ? null : new
                {
                    names = WebCertificate.NamesIn(named),
                    issuer = named.GetNameInfo(X509NameType.SimpleName, forIssuer: true),
                    notAfter = named.NotAfter,
                    fingerprint = WebCertificate.Fingerprint(named)
                },
                selfSigned = _selfSigned is null ? null : new
                {
                    fingerprint = WebCertificate.Fingerprint(_selfSigned),
                    notAfter = _selfSigned.NotAfter
                },
                port80Listening,
                running = Running,
                waiting = waiting is null ? null : new { record = waiting.RecordName, value = waiting.RecordValue },
                log,
                dynuKeyHelp = DynuDns.WhereTheKeyIs
            });
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/certificate", ([FromBody] CertificateChoiceRequest request, HttpContext http) =>
        {
            var choice = NamedCertificate.Load();
            var errors = new List<string>();

            if (request.Source is { } s && !Enum.TryParse<CertificateSource>(s, true, out var source)) errors.Add("source is SelfSigned, LetsEncrypt or File");
            else if (request.Source is not null) choice = choice with { Source = Enum.Parse<CertificateSource>(request.Source, true) };

            if (request.Proof is { } p && !Enum.TryParse<NameProof>(p, true, out _)) errors.Add("proof is Dynu, DnsByHand or Port80");
            else if (request.Proof is not null) choice = choice with { Proof = Enum.Parse<NameProof>(request.Proof, true) };

            if (request.Name is { } n)
            {
                var name = n.Trim().TrimEnd('.').ToLowerInvariant();
                if (name.Length > 0 && !NamedCertificate.LooksLikeAName(name)) errors.Add($"'{n}' is not a name a certificate can be for - a name like cameras.example.com, not an address.");
                else choice = choice with { Name = name.Length > 0 ? name : null };
            }

            if (request.Email is { } e) choice = choice with { Email = e.Trim().Length > 0 ? e.Trim() : null };
            if (request.Staging is { } st) choice = choice with { Staging = st };

            if (!string.IsNullOrWhiteSpace(request.DynuKey))
            {
                if (Secret.Protect(request.DynuKey.Trim(), machineScope: true) is not { } sealedKey)
                    errors.Add("The Dynu key could not be stored securely on this machine.");
                else choice = choice with { DynuKey = sealedKey };
            }

            if (errors.Count > 0) return Results.BadRequest(new { errors });

            NamedCertificate.Save(choice);
            Reload();
            return Results.Ok(new { saved = true });
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/certificate/obtain", (HttpContext http) =>
        {
            var choice = NamedCertificate.Load();
            if (choice.Proof == NameProof.Port80 && !port80Listening)
                return Results.Json(new { errors = new[] { "Nothing is answering on port 80 for Let's Encrypt. Start the web app with --acme-http-urls http://0.0.0.0:80 (the Remote access tab gives the command) - or use Dynu or a TXT record by hand, which need no port 80." } },
                    statusCode: StatusCodes.Status409Conflict);
            if (choice.Proof == NameProof.Dynu && choice.DynuKey is null)
                return Results.Json(new { errors = new[] { "Enter the Dynu API key first." } }, statusCode: StatusCodes.Status409Conflict);

            var by = Auth.ActorOf(http);
            return Start(() => ObtainAsync(by))
                ? Results.Accepted()
                : Results.Json(new { errors = new[] { "A certificate request is already running." } }, statusCode: StatusCodes.Status409Conflict);
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/certificate/continue", (HttpContext http) =>
        {
            var by = Auth.ActorOf(http);
            return Start(() => ContinueAsync(by))
                ? Results.Accepted()
                : Results.Json(new { errors = new[] { "A certificate request is already running." } }, statusCode: StatusCodes.Status409Conflict);
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/certificate/upload", async (HttpContext http) =>
        {
            if (!http.Request.HasFormContentType) return Results.BadRequest(new { errors = new[] { "Send the .pfx as a form upload." } });
            var form = await http.Request.ReadFormAsync();
            if (form.Files.GetFile("file") is not { Length: > 0 and < 1_000_000 } file)
                return Results.BadRequest(new { errors = new[] { "Choose a .pfx file (under 1 MB)." } });

            using var ms = new MemoryStream();
            await file.CopyToAsync(ms);
            try
            {
                var after = NamedCertificate.Import(ms.ToArray(), form["password"].ToString(), NamedCertificate.Load(), _ => { });
                NamedCertificate.Save(after);
                Reload();
                EventLog.Write(EventLog.CertificateReplaced, Auth.ActorOf(http), after.Name,
                    $"uploaded certificate, good until {after.Expires:yyyy-MM-dd}");
                return Results.Ok(new { after.Name, after.Expires });
            }
            catch (InvalidOperationException ex)
            {
                return Results.BadRequest(new { errors = new[] { ex.Message } });
            }
        }).RequireAuthorization(Auth.Admin).DisableAntiforgery();
    }
}

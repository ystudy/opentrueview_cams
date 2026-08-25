using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// A dynamic-DNS arrangement: a hostname somewhere that should always point at this site's
/// public address, kept current by the recorder. <c>opentrueview.json</c> holds it beside the
/// object-detector block for the same reason: it is a fact about the site, not about a camera.
/// </summary>
public sealed record DdnsOptions
{
    /// <summary>The name to keep pointed here - e.g. <c>mysite.dynu.net</c>.</summary>
    public string? Hostname { get; init; }

    /// <summary>The provider account name. Sent in the Authorization header, never in the URL.</summary>
    public string? Username { get; init; }

    /// <summary>
    /// The provider's update password - for Dynu, the account's <i>IP update password</i> rather
    /// than the sign-in one, which is exactly what that narrower credential exists for. Stored
    /// the same way a camera password is, and <b>machine-scoped by default</b>, because the
    /// process that presents it is the recorder, which starts at boot as SYSTEM.
    /// </summary>
    public Secret Password { get; init; } = Secret.Plain("");

    /// <summary>
    /// The update endpoint. Null means Dynu's; any provider speaking the dyndns2 protocol -
    /// which is most of them, No-IP included - works by naming its URL here.
    /// </summary>
    public string? UpdateUrl { get; init; }

    public bool Configured => !string.IsNullOrWhiteSpace(Hostname);
}

/// <summary>What one update attempt came back as, from the provider's own one-word answer.</summary>
public enum DdnsAnswer
{
    Updated,
    Unchanged,
    /// <summary>Wrong credential, unknown hostname, or the provider flagging abuse. Retrying is
    /// what turns a typo into a blocked account, so a loop must stop on this for good.</summary>
    RefusedForGood,
    TryAgainLater,
}

public sealed record DdnsResult(DdnsAnswer Answer, string Raw, string Meaning);

/// <summary>
/// Keeping a dynamic-DNS hostname pointed at this site, so the address a phone paired with
/// survives the ISP changing the public IP underneath it.
///
/// <para><b>The protocol is dyndns2</b> - one authenticated GET, one word back - which Dynu,
/// No-IP and most of the others all speak, so implementing the standard covers the provider the
/// site chose and the next one. The credential travels in the Authorization header and never in
/// the URL, because URLs land in logs on both ends.</para>
///
/// <para><b>The loop compares two answers nobody has to remember: what DNS says the name points
/// at, and what a STUN server says this site is.</b> Equal means nothing to do; different means
/// one update. That makes it self-healing with no stored state - a record that is right is left
/// alone however the run started - and it is what keeps the provider happy: hammering updates
/// that change nothing is how the protocol's own <c>abuse</c> answer gets earned. The one wrinkle
/// is DNS lag: for a few minutes after an update, DNS still serves the old answer, so a push this
/// loop just made is remembered and not re-made while the record catches up.</para>
///
/// <para><b>A refused credential stops the loop for good</b> - <c>badauth</c> at 10-minute
/// intervals forever is a blocked provider account, and a loop that retries a permanent answer is
/// the retry-forever client the API-token work already declined to log. It says so loudly once,
/// and comes back when the recorder does.</para>
/// </summary>
public static class DynamicDns
{
    public const string DynuUpdateUrl = "https://api.dynu.com/nic/update";

    private static readonly TimeSpan Every = TimeSpan.FromMinutes(10);

    /// <summary>How long a push this loop made is trusted over a disagreeing DNS answer, which
    /// is just the record's TTL still serving the old address.</summary>
    private static readonly TimeSpan DnsLagGrace = TimeSpan.FromHours(1);

    // ------------------------------------------------------------------ the wire

    /// <summary>The one request: hostname and address in the query, credential in the header.</summary>
    public static HttpRequestMessage UpdateRequest(DdnsOptions ddns, string publicIp, string password)
    {
        var baseUrl = string.IsNullOrWhiteSpace(ddns.UpdateUrl) ? DynuUpdateUrl : ddns.UpdateUrl.Trim();
        var joiner = baseUrl.Contains('?') ? "&" : "?";

        var request = new HttpRequestMessage(HttpMethod.Get,
            $"{baseUrl}{joiner}hostname={Uri.EscapeDataString(ddns.Hostname ?? "")}" +
            $"&myip={Uri.EscapeDataString(publicIp)}");

        request.Headers.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.UTF8.GetBytes($"{ddns.Username}:{password}")));

        return request;
    }

    /// <summary>
    /// The provider's one-word answer, read into what a loop may do about it. Unknown words are
    /// <b>try-again-later and never success</b> - a provider that invents a new happy word loses
    /// nothing to a retry, and one that invents a new refusal must not be read as "updated".
    /// </summary>
    public static DdnsResult ParseAnswer(string body)
    {
        var raw = (body ?? "").Trim();
        var word = raw.Split(' ', '\t', '\r', '\n')[0].ToLowerInvariant();

        return word switch
        {
            "good" => new(DdnsAnswer.Updated, raw, "the record was updated"),
            "nochg" => new(DdnsAnswer.Unchanged, raw, "the record already pointed here"),
            // Surface-neutral on purpose: this sentence is shown by the console AND the settings
            // page, and "re-enter it with 'config ddns'" in a browser is advice for the wrong
            // surface - the same lesson LiveNotice already carries about remedies differing.
            "badauth" => new(DdnsAnswer.RefusedForGood, raw,
                "the provider refused the credential - re-enter the update password"),
            "nohost" or "notfqdn" => new(DdnsAnswer.RefusedForGood, raw,
                "the provider does not know that hostname - check the spelling against the account"),
            "abuse" => new(DdnsAnswer.RefusedForGood, raw,
                "the provider has flagged this hostname for abusive updates - sort it out at the " +
                "provider before anything retries"),
            "badagent" or "!donator" => new(DdnsAnswer.RefusedForGood, raw,
                "the provider refused this client outright"),
            "911" or "dnserr" or "servererror" => new(DdnsAnswer.TryAgainLater, raw,
                "the provider is having trouble; it will be retried"),
            _ => new(DdnsAnswer.TryAgainLater, raw.Length == 0 ? "(empty)" : raw,
                "an answer this build does not recognise - treated as worth retrying, never as success"),
        };
    }

    // ------------------------------------------------------------------ the judgement

    /// <summary>
    /// Whether to send an update, from the two live answers and what this loop last pushed.
    /// Unsure means do nothing: a loop that cannot learn the public address has no business
    /// rewriting DNS records over it.
    /// </summary>
    public static bool ShouldUpdate(
        string? dnsSays, string? publicIp, string? lastPushedIp, TimeSpan? sinceLastPush)
    {
        if (publicIp is null) return false;
        if (dnsSays == publicIp) return false;

        // DNS disagrees - but if we just told the provider this exact address, the disagreement
        // is the record's TTL still serving the old one, and re-pushing "nochg" every pass is how
        // the abuse flag gets earned.
        if (lastPushedIp == publicIp && sinceLastPush is { } age && age < DnsLagGrace) return false;

        return true;
    }

    /// <summary>The IPv4 answer for a name, or null - which reads as "worth an update attempt",
    /// because a record that does not resolve is exactly the record this exists to fix.</summary>
    public static async Task<string?> ResolveAsync(string hostname, CancellationToken ct)
    {
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(hostname, AddressFamily.InterNetwork, ct);
            return addresses.FirstOrDefault()?.ToString();
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ the loop

    /// <summary>One pass, shared by the loop and by <c>config ddns --try</c>.</summary>
    public static async Task<DdnsResult> SendAsync(
        DdnsOptions ddns, string publicIp, string password, CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        using var response = await http.SendAsync(UpdateRequest(ddns, publicIp, password), ct);

        // dyndns2 answers in the body whatever the status code; a hard 401 with no body still
        // has to read as the refusal it is.
        var body = await response.Content.ReadAsStringAsync(ct);
        if (string.IsNullOrWhiteSpace(body) && response.StatusCode == HttpStatusCode.Unauthorized)
            body = "badauth";

        return ParseAnswer(body);
    }

    public static async Task LoopAsync(DdnsOptions? ddns, Action<string> log, CancellationToken ct)
    {
        if (ddns is not { Configured: true }) return;

        // Revealed once, up front, so a password this account cannot read is one loud line at
        // start-up rather than a silent loop doing nothing. Machine scope is the default for
        // exactly this reason - the recorder that runs this starts at boot as SYSTEM.
        var password = ddns.Password.Reveal();

        if (password is null)
        {
            log($"ddns: the password for {ddns.Hostname} cannot be read by this account, so the " +
                "record will not be kept current. Re-enter it with 'config ddns' - it is stored " +
                "machine-scoped so the boot entry can read it.");
            return;
        }

        string? lastPushedIp = null;
        var lastPushedAt = DateTimeOffset.MinValue;
        var said = false;

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var seen = await InternetExposure.DiscoverAsync(ct);
                var dnsSays = await ResolveAsync(ddns.Hostname!, ct);

                if (!said)
                {
                    said = true;
                    log($"ddns: keeping {ddns.Hostname} pointed at this site - it says " +
                        $"{dnsSays ?? "nothing"}, this site is {seen.Address ?? "unknown"}");
                }

                if (ShouldUpdate(dnsSays, seen.Address, lastPushedIp,
                        DateTimeOffset.Now - lastPushedAt))
                {
                    var result = await SendAsync(ddns, seen.Address!, password, ct);

                    switch (result.Answer)
                    {
                        case DdnsAnswer.Updated or DdnsAnswer.Unchanged:
                            lastPushedIp = seen.Address;
                            lastPushedAt = DateTimeOffset.Now;
                            log($"ddns: {ddns.Hostname} -> {seen.Address} ({result.Raw})");
                            break;

                        case DdnsAnswer.RefusedForGood:
                            log($"ddns: '{result.Raw}' - {result.Meaning}. Not retrying until the " +
                                "recorder restarts: retrying a refused credential is how a " +
                                "provider account gets blocked.");
                            return;

                        default:
                            log($"ddns: '{result.Raw}' - {result.Meaning}");
                            break;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                log($"ddns: {ex.Message} - it will be retried");
            }

            try { await Task.Delay(Every, ct); }
            catch (OperationCanceledException) { return; }
        }
    }
}

/// <summary>
/// The <c>config ddns</c> verb: point a dynamic-DNS hostname at this site and let the recorder
/// keep it there. Console-only for now - there is no settings-page panel - which is worth
/// remembering when the next surface sweep runs.
/// </summary>
public static class DdnsCommands
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        if (args.Contains("--off")) return Off(config);
        if (args.Contains("--try")) return await TryAsync(config, ct);

        if (Value(args, "--host") is { } host) return Setup(config, host, args);

        return await StatusAsync(config, ct);
    }

    private static int Setup(OpenTrueViewConfig config, string host, string[] args)
    {
        var user = Value(args, "--user") ?? Credentials.PromptMasked("Provider username: ");

        var pass = Value(args, "--password-env") is { } variable
            ? Environment.GetEnvironmentVariable(variable) ?? ""
            : Credentials.PromptMasked("Update password (for Dynu, the IP update password): ");

        // Machine scope, because the process that will present this is the recorder, which
        // starts at boot as SYSTEM - the same lesson the camera passwords paid for.
        var secret = Secret.Protect(pass, machineScope: true, warn: w => Console.WriteLine($"  ! {w}"));
        if (secret is null) return 1;

        var ddns = new DdnsOptions
        {
            Hostname = host.Trim(),
            Username = user,
            Password = secret,
            UpdateUrl = Value(args, "--url"),
        };

        var updated = config with { Ddns = ddns };
        updated.Save();

        SiteEvents.DdnsChanged(Actor.AtTheConsole(), config.Ddns, ddns);

        Console.WriteLine($"\n  hostname    {ddns.Hostname}");
        Console.WriteLine($"  provider    {(ddns.UpdateUrl is null ? "Dynu" : ddns.UpdateUrl)} (dyndns2)");
        Console.WriteLine($"  password    {(secret.Enc == "plain" ? "empty, stored in the clear" : "stored, machine scope")}");
        Console.WriteLine("\n  The recorder keeps the record current while it runs - checked every " +
                          "10 minutes, updated only when the name and this site's public address " +
                          "disagree. 'config ddns --try' sends one update now to prove the credential.");

        ConfigCommands.NoteIfRecording("ddns");
        return 0;
    }

    private static int Off(OpenTrueViewConfig config)
    {
        if (config.Ddns is not { Configured: true })
        {
            Console.WriteLine("No dynamic DNS is configured.");
            return 0;
        }

        var was = config.Ddns;
        (config with { Ddns = null }).Save();

        SiteEvents.DdnsChanged(Actor.AtTheConsole(), was, null);

        Console.WriteLine($"Dynamic DNS is off. {was.Hostname} stops being kept current - the " +
                          "record itself is the provider's and keeps its last value.");

        ConfigCommands.NoteIfRecording("ddns");
        return 0;
    }

    private static async Task<int> StatusAsync(OpenTrueViewConfig config, CancellationToken ct)
    {
        if (config.Ddns is not { Configured: true })
        {
            Console.WriteLine("""

              No dynamic DNS is configured. If this site's public address changes - which most
              ISPs do sooner or later - anything paired with the bare address stops finding home.
              A dynamic-DNS hostname is the fix: a name that follows the address.

                config ddns --host mysite.dynu.net --user <account>     set it up (asks for the
                                                                        update password, masked)
                    [--url <endpoint>]     any dyndns2 provider; Dynu's endpoint is the default
                    [--password-env VAR]   take the password from the environment instead
                config ddns --try          send one update now, to prove the credential
                config ddns --off          stop keeping it current
            """);
            return 0;
        }

        var ddns = config.Ddns;

        Console.WriteLine($"\n  hostname    {ddns.Hostname}");
        Console.WriteLine($"  provider    {(ddns.UpdateUrl is null ? "Dynu" : ddns.UpdateUrl)} (dyndns2)");
        Console.WriteLine($"  username    {ddns.Username}");
        Console.WriteLine($"  password    {(ddns.Password.Reveal() is null ? "NOT READABLE by this account - re-enter it" : "readable")}");

        Console.WriteLine("\n  Asking DNS and a STUN server whether the record is right...");

        var dnsSays = await DynamicDns.ResolveAsync(ddns.Hostname!, ct);
        var seen = await InternetExposure.DiscoverAsync(ct);

        Console.WriteLine($"\n  {ddns.Hostname} says   {dnsSays ?? "nothing - the name does not resolve"}");
        Console.WriteLine($"  this site is         {seen.Address ?? $"unknown - {seen.Failure}"}");

        Console.WriteLine(dnsSays is not null && dnsSays == seen.Address
            ? "\n  They agree, so there is nothing to do - which is what the recorder's own check " +
              "concludes every 10 minutes while it runs."
            : seen.Address is null
                ? "\n  With no public address to compare against, nothing can be concluded."
                : "\n  They disagree. A running recorder updates the record within 10 minutes; " +
                  "'config ddns --try' does it now.");

        return 0;
    }

    private static async Task<int> TryAsync(OpenTrueViewConfig config, CancellationToken ct)
    {
        if (config.Ddns is not { Configured: true })
        {
            Console.Error.WriteLine("No dynamic DNS is configured. 'config ddns --host ...' first.");
            return 1;
        }

        var ddns = config.Ddns;
        var password = ddns.Password.Reveal(w => Console.WriteLine($"  ! {w}"));

        if (password is null)
        {
            Console.Error.WriteLine("The stored password cannot be read by this account. " +
                                    "Re-enter it with 'config ddns --host ...'.");
            return 1;
        }

        Console.WriteLine("\n  Asking a STUN server for this site's public address...");
        var seen = await InternetExposure.DiscoverAsync(ct);

        if (seen.Address is null)
        {
            Console.Error.WriteLine($"\n  {seen.Failure}");
            return 1;
        }

        Console.WriteLine($"  public address   {seen.Address}");
        Console.WriteLine($"\n  Sending one update for {ddns.Hostname}...");

        var result = await DynamicDns.SendAsync(ddns, seen.Address, password, ct);

        Console.WriteLine($"\n  answer   '{result.Raw}' - {result.Meaning}");

        return result.Answer is DdnsAnswer.Updated or DdnsAnswer.Unchanged ? 0 : 1;
    }

    private static string? Value(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        return at >= 0 && at + 1 < args.Length ? args[at + 1] : null;
    }
}

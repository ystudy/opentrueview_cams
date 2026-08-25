using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;

namespace OpenTrueView.Probe;

/// <summary>What the internet sees this site as, learned by asking a STUN server - or why it
/// could not be learned. <see cref="Failure"/> is prose meant for the person who clicked.</summary>
public sealed record PublicAddress(string? Address, string? Server, string? Failure);

/// <summary>
/// The whole answer to "can the internet reach this, and should it": what could be learned, what
/// could not and why, and what a raw port forward would actually expose. The wording lives here
/// so the page and the console cannot come to say it two ways.
/// </summary>
/// <param name="Exposed">Whether the app is listening beyond loopback. Null when the caller is a
/// console that cannot know - only the web app process knows its own <c>--urls</c>.</param>
public sealed record InternetReport(
    PublicAddress Public,
    bool? Exposed,
    string CanBeSaidFromHere,
    string? TestUrl,
    List<string> Standing,
    List<string> Gaps,
    string Advice);

/// <summary>
/// Whether the internet has a way in to this site, answered as honestly as the question allows.
///
/// <para><b>A router's port forward is only visible from outside the router, and this code runs
/// inside it.</b> Testing a forward by connecting to our own public address from inside needs the
/// router to hairpin the connection, which most home and small-business routers do not - so an
/// inside test answers "no" about forwards that work, which is a check that is wrong in the
/// alarming direction and would send somebody to re-do a router that was fine. What <i>can</i> be
/// learned from inside is the public address itself, by asking a STUN server what source address
/// it saw - one small UDP question, RFC 5389, no library. Everything past that is an instruction
/// for the one test that settles it: a phone with Wi-Fi off.</para>
///
/// <para>This is the one check on the webserver panel that sends a packet anywhere, which is why
/// it runs on a click and never on page load - the passive panel's claim that it classifies
/// addresses "by arithmetic, not by asking anything" stays true of the passive panel.</para>
/// </summary>
public static class InternetExposure
{
    /// <summary>
    /// Two independent operators, tried in order, so one being down does not read as "this host
    /// has no egress". Both answer an unauthenticated binding request; nothing about this site
    /// is sent beyond the empty question itself.
    /// </summary>
    private static readonly (string Host, int Port)[] Servers =
    [
        ("stun.cloudflare.com", 3478),
        ("stun.l.google.com", 19302),
    ];

    /// <summary>Ask what address this site shows the internet. IPv4 deliberately - a port
    /// forward at a router is an IPv4 arrangement on this fleet's kind of network.</summary>
    public static async Task<PublicAddress> DiscoverAsync(CancellationToken ct = default)
    {
        foreach (var (host, port) in Servers)
        {
            try
            {
                using var udp = new UdpClient(AddressFamily.InterNetwork);
                udp.Connect(host, port);

                var txn = RandomNumberGenerator.GetBytes(12);
                await udp.SendAsync(BindingRequest(txn), ct);

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(2));

                var answer = await udp.ReceiveAsync(timeout.Token);

                if (MappedAddress(answer.Buffer, txn) is { } ip)
                    return new PublicAddress(ip.ToString(), host, null);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch
            {
                // DNS failure, timeout, refused - all mean "try the next one". The failure that
                // matters is both failing, which gets its own sentence below.
            }
        }

        return new PublicAddress(null, null,
            "No STUN server answered, so this site's public address could not be learned - either " +
            "this host has no internet egress right now, or outbound UDP is blocked. Nothing about " +
            "the site changed; this was only a question.");
    }

    /// <summary>A binding request: 20 bytes, type 1, no attributes, under the magic cookie.</summary>
    public static byte[] BindingRequest(byte[] transactionId)
    {
        if (transactionId.Length != 12)
            throw new ArgumentException("a STUN transaction id is 12 bytes", nameof(transactionId));

        var m = new byte[20];
        m[0] = 0x00; m[1] = 0x01;                         // binding request
        m[4] = 0x21; m[5] = 0x12; m[6] = 0xA4; m[7] = 0x42;
        transactionId.CopyTo(m, 8);
        return m;
    }

    /// <summary>
    /// The address out of a binding response, or null for anything that is not our answer.
    ///
    /// <para>XOR-MAPPED-ADDRESS is preferred and the plain MAPPED-ADDRESS is the fallback - the
    /// XOR form exists because some NATs rewrite any bytes that look like their own address, so
    /// the plain form can arrive mangled by the very thing being measured. The address is XORed
    /// with the magic cookie (and, for IPv6, the transaction id), which is why the raw bytes on
    /// the wire look nothing like the answer.</para>
    /// </summary>
    public static IPAddress? MappedAddress(ReadOnlySpan<byte> response, ReadOnlySpan<byte> transactionId)
    {
        if (response.Length < 20) return null;
        if (response[0] != 0x01 || response[1] != 0x01) return null;   // binding success only
        if (response[4] != 0x21 || response[5] != 0x12 || response[6] != 0xA4 || response[7] != 0x42) return null;
        if (!response.Slice(8, 12).SequenceEqual(transactionId)) return null;

        var length = (response[2] << 8) | response[3];
        var end = Math.Min(response.Length, 20 + length);

        IPAddress? plain = null;
        var at = 20;

        while (at + 4 <= end)
        {
            var type = (response[at] << 8) | response[at + 1];
            var len = (response[at + 2] << 8) | response[at + 3];
            var value = at + 4;

            if (value + len > end) break;   // a truncated attribute settles nothing further

            if (type is 0x0020 or 0x8020 && Decode(response.Slice(value, len), xored: true, transactionId) is { } ip)
                return ip;                   // 0x8020 is the pre-RFC number old servers still use

            if (type == 0x0001)
                plain ??= Decode(response.Slice(value, len), xored: false, transactionId);

            at = value + len + ((4 - len % 4) % 4);
        }

        return plain;
    }

    private static IPAddress? Decode(ReadOnlySpan<byte> value, bool xored, ReadOnlySpan<byte> transactionId)
    {
        if (value.Length < 8) return null;

        if (value[1] == 0x01)               // IPv4
        {
            var b = value.Slice(4, 4).ToArray();
            if (xored) { b[0] ^= 0x21; b[1] ^= 0x12; b[2] ^= 0xA4; b[3] ^= 0x42; }
            return new IPAddress(b);
        }

        if (value[1] == 0x02 && value.Length >= 20)   // IPv6: XORed with cookie then transaction id
        {
            var b = value.Slice(4, 16).ToArray();

            if (xored)
            {
                Span<byte> key = stackalloc byte[16];
                key[0] = 0x21; key[1] = 0x12; key[2] = 0xA4; key[3] = 0x42;
                transactionId.CopyTo(key[4..]);
                for (var i = 0; i < 16; i++) b[i] ^= key[i];
            }

            return new IPAddress(b);
        }

        return null;
    }

    // ------------------------------------------------------------------ the judgement

    /// <summary>
    /// The report, given what the caller knows. Pure, so the self-test drives every shape of it
    /// without a network. <paramref name="encrypted"/> is nullable for the same reason
    /// <paramref name="exposed"/> is: a console that does not know the binding does not know its
    /// scheme either, and the first run of this asserted "it is serving plain HTTP" about a
    /// binding it had just said it could not know - a confident claim about the wrong question,
    /// which is this project's oldest fault. Unknown says neither.
    /// </summary>
    /// <param name="apiOnly">
    /// Whether the port a forward would target serves only the token-checked API
    /// (<c>--api-urls</c>). It changes both halves of this report, and neither is cosmetic: what
    /// a scanner meets there is an empty 401 rather than a sign-in form, and <b>the honest test
    /// changes too</b> - a phone browser opening an API-only port gets a blank 401, which is
    /// what <i>working</i> looks like there and reads exactly like broken.
    /// </param>
    public static InternetReport Describe(
        bool? exposed, bool? encrypted, int? port, PublicAddress seen, bool apiOnly = false)
    {
        string said;
        string? test = null;

        if (exposed is false)
        {
            said = "Nothing from the internet can reach this app today whatever the router does: it " +
                   "is listening on loopback only, so even a perfect port forward would arrive at a " +
                   "port nothing answers. Binding it beyond loopback comes first, and is its own " +
                   "decision - the exposure preview above prices it.";
        }
        else if (seen.Address is null)
        {
            said = seen.Failure ?? "This site's public address could not be learned.";
        }
        else
        {
            if (exposed is true && port is { } p)
                test = $"{(encrypted is false ? "http" : "https")}://{seen.Address}:{p}/";

            said =
                (exposed is null
                    ? "Only the web app itself knows where it is listening - that is decided by " +
                      "--urls on the process that started it - so /machine.html answers the " +
                      "reachability half from inside it, or pass the binding to this command. "
                    : "") +
                $"Whether a port at {seen.Address} actually reaches this app cannot be answered " +
                "from this machine: a router's forward is only visible from outside the router, and " +
                "testing it from inside gives a false \"no\" on most routers, which do not hairpin. " +
                "The honest test is a phone with Wi-Fi off" +
                (test is not null ? $" opening {test}" : " opening this site's public address and port") +
                (apiOnly

                    // An API-only port answers a browser with an empty 401 - which is what
                    // working looks like there, and reads exactly like broken. Somebody told to
                    // look for a page would conclude the forward failed on a forward that is
                    // fine, which is this report's own cardinal sin in a new place.
                    ? ". That port serves only the API, so a browser gets an empty page and a " +
                      "\"401 Unauthorized\" rather than a sign-in form - and on this binding that " +
                      "is success, not failure: it means the forward reached this app and this app " +
                      "declined to say anything to a caller with no token. The paired phone app is " +
                      "what actually uses it, and it pins the certificate fingerprint the pairing " +
                      "code gave it rather than asking anybody to compare one."

                    : ". If the page loads, compare the certificate's SHA-256 against `" +
                      Executable.Probe + " cert` at this console before signing in - from the " +
                      "internet, that comparison is the only thing standing between the phone and " +
                      "an impostor.") +
                " If nothing answers at all, " +
                "either no forward exists at the router, or the ISP's own address translation sits " +
                "above it (carrier-grade NAT), which no router setting can open.";
        }

        var standing = new List<string>();

        if (encrypted is true)
            standing.Add("the traffic is encrypted, so the password and the session cookie never " +
                         "cross a network in the clear");

        standing.Add("a password costs an attacker 50 ms a guess, three failures on an account " +
                     "start a lockout that grows to five minutes, an address that keeps failing " +
                     $"is refused outright ({AddressThrottle.Grace} failed sign-ins per " +
                     $"{(int)AddressThrottle.Window.TotalMinutes} minutes, however many names it " +
                     "tries), and every refusal lands in the event log");
        standing.Add("a caller that is not a browser presents a revocable token rather than a password");

        if (apiOnly)
        {
            standing.Add("that port serves only the token-checked API: no sign-in form, no pages, " +
                         "no first-run flow and no cookie - a scanner that finds it meets an empty " +
                         "401 for everything, which is far less to attack and far less to learn " +
                         "this site from");
            standing.Add("the credential there is a 256-bit token presented on every request, not a " +
                         "password somebody chose - guessing it is not slow, it does not finish - " +
                         "and it is revocable from the accounts tab without touching anybody's " +
                         "password");
        }

        var gaps = new List<string>();

        if (encrypted is false)
            gaps.Add("it is serving plain HTTP, which the app itself refuses off loopback - HTTPS " +
                     "comes before any of this");

        // The certificate gap turns on who is doing the trusting. A browser visit rests on a
        // human comparing a fingerprint, which nobody does on a phone; a paired app rests on the
        // fingerprint it was handed by the QR, which it checks on every connection and cannot
        // forget to do. Same certificate, genuinely different exposure.
        gaps.Add(apiOnly
            ? "nothing vouches for the certificate to anything that has not been paired - the app " +
              "pinning it is safe, and anything else reaching that port has no way to tell this " +
              "site from an impostor"
            : "nothing vouches for the certificate, so every first visit is a browser warning - " +
              "and the fingerprint comparison that makes that warning safe is exactly the step " +
              "nobody performs on a phone");

        // On an API-only binding there is no password sign-in to be the whole of anything, so
        // saying so would price a door that is not there. What survives is the honest half.
        gaps.Add(apiOnly
            ? "a token is the whole of a request - anything that obtains one is that account, up " +
              "to its cap, until somebody revokes it"
            : "a password is the whole of a sign-in - there is no second factor, and the " +
              "throttles slow guessing rather than stop it: a botnet brings as many addresses " +
              "as it needs");
        gaps.Add("the web server itself becomes internet-facing software, so every future framework " +
                 "security update becomes urgent rather than routine");

        var advice = apiOnly

            // The narrow forward is the deliberate middle ground the phone-app plan chose, so
            // calling it "raw" here would price the wrong thing - but a VPN still opens no port
            // at all, and that remains the strongest answer rather than the only acceptable one.
            ? "That is a deliberately narrow forward rather than a raw one - the whole site is not " +
              "on it, only the API a paired credential can use. A VPN into the property network - " +
              "WireGuard, or Tailscale - is still stronger, because it opens no port to anybody at " +
              "all; this is the trade that buys a phone which works without one. Which of them to " +
              "run is the site's call; this report exists to price it, not to make it."

            : "The way to reach this site from off the property without accepting that list is a VPN " +
              "into the property network - WireGuard, or Tailscale - so the phone joins the network " +
              "and no port is opened to anybody. A raw port forward is the site's call to make; this " +
              "report exists to price it, not to make it.";

        return new InternetReport(seen, exposed, said, test, standing, gaps, advice);
    }
}

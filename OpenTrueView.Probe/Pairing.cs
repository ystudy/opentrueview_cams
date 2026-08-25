using System.Text.Json;

namespace OpenTrueView.Probe;

/// <summary>
/// What a phone scans to pair with this site: one JSON object carrying the address, the API
/// token, and the certificate fingerprint - everything the app needs to connect and nothing it
/// can look up for itself.
///
/// <para><b>This is a wire contract, not an implementation detail.</b> The phone app is built on
/// the site's own machine, not in this repository, so this shape is what the two ends agree on
/// and the self-test pins it byte for byte. Version 1:</para>
///
/// <code>
/// {"otv":1,"host":"mpms.aptcams.com","port":5443,"fp":"6F9C9677...5E592E","token":"otv_..."}
/// </code>
///
/// <para><c>otv</c> is both the identifier (this is an Open True View pairing) and the payload
/// version. <c>host</c> is what the app connects to - the dynamic-DNS name by preference, since
/// a bare address stops finding home the day the provider moves it. <c>port</c> is the HTTPS
/// port the router forwards. <c>fp</c> is the SHA-256 of the site's certificate, upper-case hex
/// <b>without</b> the colons - 64 characters instead of 95, which is a whole QR version - and it
/// is the half that makes the pairing safe: the app must refuse any connection whose certificate
/// does not hash to exactly this, because nothing else vouches for a self-signed certificate.
/// <c>token</c> is a standing API credential, sent as <c>Authorization: Bearer</c> on every
/// request - see <see cref="ApiToken"/> for what it may do and how it dies.</para>
/// </summary>
public static class Pairing
{
    public const int PayloadVersion = 1;

    /// <summary>The colon-separated fingerprint every other surface shows, made QR-sized.</summary>
    public static string CompactFingerprint(string fingerprint) => fingerprint.Replace(":", "");

    /// <summary>
    /// The pairing payload. Serialised rather than concatenated because a hostname is typed by a
    /// person and a payload that breaks on the first quote character would break exactly when
    /// somebody names something creatively.
    /// </summary>
    public static string PayloadFor(string host, int port, string fingerprint, string token) =>
        JsonSerializer.Serialize(new
        {
            otv = PayloadVersion,
            host,
            port,
            fp = CompactFingerprint(fingerprint),
            token
        });

    /// <summary>
    /// What is wrong with a proposed pairing address, before a token is spent on it. The port is
    /// the router's forward, which only the site knows, so the checks are shape rather than
    /// reachability - whether a forward actually works is deliberately not answerable from
    /// inside the router, and the internet-exposure report already says so.
    /// </summary>
    public static List<string> Problems(string? host, int port)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(host))
            problems.Add("pairing needs a hostname or address for the phone to connect to");
        else if (host.Contains("://") || host.Contains('/') || host.Contains(':') || host.Contains(' '))
            problems.Add($"'{host}' should be a bare hostname or address - no scheme, port or path; " +
                         "the port has its own field");

        if (port is < 1 or > 65535)
            problems.Add($"{port} is not a TCP port");

        return problems;
    }
}

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

/// <summary>
/// Minimal ONVIF SOAP 1.2 client. No WCF, no generated proxies, no NuGet packages -
/// ONVIF is just SOAP over HTTP with a WS-Security UsernameToken header, and hand-rolling
/// it keeps the dependency list (and the licence surface) empty.
/// </summary>
public static class Soap
{
    public static readonly XNamespace S    = "http://www.w3.org/2003/05/soap-envelope";
    public static readonly XNamespace Wsse = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-secext-1.0.xsd";
    public static readonly XNamespace Wsu  = "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-wssecurity-utility-1.0.xsd";
    public static readonly XNamespace Wsa  = "http://www.w3.org/2005/08/addressing";
    public static readonly XNamespace Tds  = "http://www.onvif.org/ver10/device/wsdl";
    public static readonly XNamespace Trt  = "http://www.onvif.org/ver10/media/wsdl";
    public static readonly XNamespace Tr2  = "http://www.onvif.org/ver20/media/wsdl";
    public static readonly XNamespace Tev  = "http://www.onvif.org/ver10/events/wsdl";
    public static readonly XNamespace Tptz = "http://www.onvif.org/ver20/ptz/wsdl";
    public static readonly XNamespace Tt   = "http://www.onvif.org/ver10/schema";
    public static readonly XNamespace Wsnt = "http://docs.oasis-open.org/wsn/b-2";
    public static readonly XNamespace Wstop = "http://docs.oasis-open.org/wsn/t-1";

    private const string PasswordType =
        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-username-token-profile-1.0#PasswordDigest";
    private const string EncodingType =
        "http://docs.oasis-open.org/wss/2004/01/oasis-200401-wss-soap-message-security-1.0#Base64Binary";

    private static readonly HttpClient Http = new(new HttpClientHandler
    {
        // Cameras almost universally ship self-signed certs; this tool is a diagnostic
        // run against gear on your own LAN, so trust is delegated to the network.
        ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
    })
    { Timeout = TimeSpan.FromSeconds(90) };

    /// <summary>
    /// Builds the WS-Security header. The digest is SHA1(nonce || created || password),
    /// where nonce is the *raw* bytes, not their base64 text - getting that wrong is the
    /// classic reason a camera answers every request with "Sender not authorized".
    /// </summary>
    private static XElement SecurityHeader(string user, string pass)
    {
        var nonce = RandomNumberGenerator.GetBytes(16);
        var created = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");

        var payload = new byte[nonce.Length + Encoding.UTF8.GetByteCount(created) + Encoding.UTF8.GetByteCount(pass)];
        nonce.CopyTo(payload, 0);
        var n = nonce.Length;
        n += Encoding.UTF8.GetBytes(created, 0, created.Length, payload, n);
        Encoding.UTF8.GetBytes(pass, 0, pass.Length, payload, n);

        var digest = Convert.ToBase64String(SHA1.HashData(payload));

        return new XElement(Wsse + "Security",
            new XAttribute(S + "mustUnderstand", "true"),
            new XElement(Wsse + "UsernameToken",
                new XElement(Wsse + "Username", user),
                new XElement(Wsse + "Password", new XAttribute("Type", PasswordType), digest),
                new XElement(Wsse + "Nonce", new XAttribute("EncodingType", EncodingType), Convert.ToBase64String(nonce)),
                new XElement(Wsu + "Created", created)));
    }

    public static async Task<XElement> CallAsync(
        string endpoint,
        XElement body,
        string? user = null,
        string? pass = null,
        string? action = null,
        CancellationToken ct = default)
    {
        var header = new XElement(S + "Header");
        if (action is not null)
        {
            header.Add(new XElement(Wsa + "Action", action));
            header.Add(new XElement(Wsa + "To", endpoint));
            header.Add(new XElement(Wsa + "MessageID", "urn:uuid:" + Guid.NewGuid()));
            header.Add(new XElement(Wsa + "ReplyTo",
                new XElement(Wsa + "Address", "http://www.w3.org/2005/08/addressing/anonymous")));
        }
        if (!string.IsNullOrEmpty(user))
            header.Add(SecurityHeader(user, pass ?? ""));

        var envelope = new XDocument(
            new XElement(S + "Envelope",
                new XAttribute(XNamespace.Xmlns + "s", S.NamespaceName),
                header,
                new XElement(S + "Body", body)));

        var content = new StringContent(envelope.ToString(SaveOptions.DisableFormatting), Encoding.UTF8);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/soap+xml")
        { CharSet = "utf-8" };
        if (action is not null)
            content.Headers.ContentType.Parameters.Add(
                new System.Net.Http.Headers.NameValueHeaderValue("action", "\"" + action + "\""));

        using var resp = await Http.PostAsync(endpoint, content, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);

        if (string.IsNullOrWhiteSpace(text))
            throw new InvalidOperationException($"Empty response from {endpoint} (HTTP {(int)resp.StatusCode}).");

        XDocument doc;
        try { doc = XDocument.Parse(text); }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Unparseable response from {endpoint} (HTTP {(int)resp.StatusCode}): {Trim(text)}", ex);
        }

        var respBody = doc.Root?.Element(S + "Body")
            ?? throw new InvalidOperationException("SOAP response had no Body element.");

        var fault = respBody.Element(S + "Fault");
        if (fault is not null)
        {
            var reason = fault.Descendants(S + "Text").FirstOrDefault()?.Value;
            var sub = fault.Descendants(S + "Subcode").Descendants(S + "Value").FirstOrDefault()?.Value;
            throw new SoapFaultException($"{reason ?? "SOAP fault"}{(sub is null ? "" : $" [{sub}]")}");
        }

        return respBody;
    }

    private static string Trim(string s) => s.Length <= 300 ? s : s[..300] + "...";
}

public sealed class SoapFaultException(string message) : Exception(message);

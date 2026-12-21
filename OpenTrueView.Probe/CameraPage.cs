namespace OpenTrueView.Probe;

/// <summary>
/// The rules of the camera-page port: a binding that passes one camera's own web interface
/// through to an administrator's browser, so the camera can be changed from anywhere the site
/// itself can be reached - not only from a machine on the camera network.
///
/// <para><b>Why a port of its own, and one camera at a time.</b> A camera's web interface is a
/// whole application whose links are absolute paths - Hikvision's <c>/doc/page/login.asp</c>,
/// Dahua's <c>/RPC2</c>, Reolink's <c>/cgi-bin/api.cgi</c>. Mounted under a prefix on the site
/// they escape it and hit OpenTrueView instead, and fixing that means rewriting HTML and
/// JavaScript on the fly, which breaks with the next firmware. Given a whole origin, the page
/// believes it is talking to the camera and nothing needs rewriting. Measured on 2026-12-21
/// against five camera families on this fleet: every one signed in and saved through a plain
/// pass-through, and none of their pages carries the camera's own address.</para>
///
/// <para><b>Admin, cookie, and only the camera that was opened.</b> The port answers nobody but
/// an administrator signed in with a browser session - never a token - and only for the camera
/// that administrator last opened from the wall, for half an hour of idleness. Everybody else
/// gets an empty 401, the same as the API-only port. It is the doorway to every camera's admin
/// page, and camera web interfaces have a long record of holes; behind this sign-in they are
/// never reachable directly, which is strictly better than a router forward to a camera.</para>
///
/// <para><b>The sign-in cookie has to arrive here.</b> It does, because browsers scope cookies
/// to the host and not to the port, so the session made on the site is sent to this port too.
/// That only holds when the two share a scheme: the session cookie is <c>SameSite=Strict</c>,
/// and http and https are different sites. So a camera binding must sit beside a site binding
/// of the same scheme on a compatible address, or nobody could ever be let in - refused at
/// start rather than discovered as a port that 401s for ever.</para>
///
/// <para>Lives in the recorder beside <see cref="ApiBinding"/> for the same reason: the
/// judgements are pure, the self-test drives them, and the web app is a caller.</para>
/// </summary>
public static class CameraPage
{
    /// <summary>The cookie that says which camera this browser opened. Never forwarded.</summary>
    public const string GrantCookie = "otv-campage";

    /// <summary>OpenTrueView's own session cookie. Never forwarded to a camera, and a camera may
    /// not set one of this name either.</summary>
    public const string SessionCookie = "opentrueview";

    /// <summary>How long an opened camera stays open without being used.</summary>
    public static readonly TimeSpan Idle = TimeSpan.FromMinutes(30);

    /// <summary>The longest an opened camera stays open however busy it is, so a tab left
    /// working away cannot hold a camera's admin page open indefinitely.</summary>
    public static readonly TimeSpan Longest = TimeSpan.FromHours(4);

    private static readonly string[] Reserved = [GrantCookie, SessionCookie];

    /// <summary>
    /// Where a browser is first sent when a camera is opened: answered by OpenTrueView, never the
    /// camera, with an instruction to forget everything it cached for this port and a redirect to
    /// the camera's front page.
    ///
    /// <para>Every camera is served at the same address, so a page the browser kept from one
    /// camera is a page it will show for the next - without asking. Found on 2026-12-21 the first
    /// time anybody switched cameras: a Reolink's front page carries a Last-Modified and no
    /// Cache-Control, a browser guessed it fresh for about seventeen hours, and every camera
    /// opened after it showed the Reolink. The server had switched correctly; the browser never
    /// asked it. Nothing is cached any more (see <see cref="DropFromCamera"/>); this clears what a
    /// browser kept before that was true.</para>
    /// </summary>
    public const string OpenedPath = "/__otv/opened";

    /// <summary>What every response on the camera port tells the browser about keeping it.</summary>
    public const string NoStore = "no-store";

    // ------------------------------------------------------------------ bindings

    /// <summary>The scheme and host of a listen URL, read the same forgiving way PortOf does,
    /// because <c>https://+:5445</c> is not a legal URI and is exactly what somebody types.</summary>
    public static (string Scheme, string Host)? Parts(string url)
    {
        var split = (url ?? "").Split("://", 2);
        if (split.Length != 2) return null;

        var authority = split[1].TrimEnd('/');
        string host;
        if (authority.StartsWith('['))
        {
            var close = authority.IndexOf(']');
            if (close < 0) return null;
            host = authority[..(close + 1)];
        }
        else
        {
            var colon = authority.LastIndexOf(':');
            host = colon >= 0 ? authority[..colon] : authority;
        }

        return host.Length == 0 ? null : (split[0].ToLowerInvariant(), host.ToLowerInvariant());
    }

    /// <summary>Every address, in the spellings Kestrel takes for "all of them".</summary>
    public static bool IsWildcard(string host) =>
        host is "+" or "*" or "0.0.0.0" or "[::]" or "::";

    /// <summary>
    /// Whether a browser that reached the site at <paramref name="siteUrl"/> would carry its
    /// session to <paramref name="cameraUrl"/>: same scheme, and an address one could be reached
    /// at while the other is. A wildcard on either side is compatible with anything.
    /// </summary>
    public static bool Pairs(string siteUrl, string cameraUrl)
    {
        if (Parts(siteUrl) is not { } site || Parts(cameraUrl) is not { } cam) return false;
        if (site.Scheme != cam.Scheme) return false;

        return site.Host == cam.Host || IsWildcard(site.Host) || IsWildcard(cam.Host);
    }

    /// <summary>
    /// Reasons the camera-page bindings cannot start. A port shared with the site or the API
    /// binding would be decided by whichever matched first; an unreadable port cannot be told
    /// apart at all; and a binding no site session can reach is a port that refuses everybody
    /// for ever, which reads as broken rather than as misconfigured.
    /// </summary>
    public static List<string> Refusals(
        IEnumerable<string> siteUrls, IEnumerable<string> apiUrls, IEnumerable<string> cameraUrls)
    {
        var refusals = new List<string>();
        var sites = siteUrls.ToList();
        var taken = sites.Concat(apiUrls).Select(WebServerInfo.PortOf).Where(p => p is not null).ToList();

        foreach (var url in cameraUrls)
        {
            if (WebServerInfo.PortOf(url) is not { } port)
            {
                refusals.Add($"--camera-urls {url}: the port cannot be read from it, so it cannot be " +
                             "told apart from the site - which would put camera admin pages on it.");
                continue;
            }

            if (taken.Contains(port))
                refusals.Add($"Port {port} is in --camera-urls and in --urls or --api-urls. One socket " +
                             "cannot be both a camera's web page and OpenTrueView; give it its own port.");

            if (!sites.Any(s => Pairs(s, url)))
                refusals.Add($"--camera-urls {url} has no --urls binding on the same scheme and address. " +
                             "The sign-in session is made on the site and only reaches a port of the same " +
                             "scheme on the same host, so nobody could ever be let in. Pair it with one: " +
                             "http with http on 127.0.0.1, https with https on the same address.");
        }

        return refusals;
    }

    /// <summary>
    /// Where to send a browser that reached the site as <paramref name="scheme"/>://
    /// <paramref name="host"/> - the host exactly as it typed it, so the session cookie goes with
    /// it. Null when no camera binding pairs with that, which the page says in words.
    ///
    /// <para><paramref name="arrivedOn"/> is the address of this machine the connection came in
    /// on. A visitor through a router forward types a name (<c>mpms.aptcams.com</c>) and arrives on
    /// the local address (<c>192.168.20.19</c>), so matching the name alone never found a camera
    /// binding on that address - found 2026-12-21, the first time the wall's Camera page was used
    /// from the internet. The address handed back still uses the name typed, so the cookie, and the
    /// certificate for that name, go with it.</para>
    /// </summary>
    public static string? UrlFor(IEnumerable<string> cameraUrls, string scheme, string host, string? arrivedOn = null)
    {
        var bare = HostWithoutPort(host);
        var local = (arrivedOn ?? "").Trim().ToLowerInvariant();
        if (local.StartsWith("::ffff:")) local = local["::ffff:".Length..];
        foreach (var url in cameraUrls)
        {
            if (Parts(url) is not { } cam || cam.Scheme != scheme.ToLowerInvariant()) continue;
            if (!IsWildcard(cam.Host) && cam.Host != bare.ToLowerInvariant()
                && (local.Length == 0 || cam.Host != local)) continue;
            if (WebServerInfo.PortOf(url) is not { } port) continue;

            return $"{cam.Scheme}://{bare}:{port}{OpenedPath}";
        }

        return null;
    }

    /// <summary>A Host header without its port, keeping an IPv6 literal's brackets.</summary>
    public static string HostWithoutPort(string host)
    {
        host = (host ?? "").Trim();
        if (host.StartsWith('['))
        {
            var close = host.IndexOf(']');
            return close > 0 ? host[..(close + 1)] : host;
        }

        var colon = host.LastIndexOf(':');
        return colon > 0 && host.IndexOf(':') == colon ? host[..colon] : host;
    }

    // ------------------------------------------------------------------ cookies

    /// <summary>
    /// The Cookie header a camera may see: everything the browser sent except OpenTrueView's own.
    ///
    /// <para>Deliberately not "only the cookies this camera set". Camera pages set several of
    /// their own from JavaScript rather than in a response header - Dahua and Hikvision both do -
    /// so a filter built from Set-Cookie alone would strip the camera's own session and every
    /// sign-in would fail. What protects one camera from another's cookies is that they are
    /// cleared when a different camera is opened (see <see cref="Names"/>).</para>
    /// </summary>
    public static string? ForwardCookies(string? header)
    {
        if (string.IsNullOrWhiteSpace(header)) return null;

        var kept = header.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(pair => !IsReserved(NameOf(pair)))
            .ToList();

        return kept.Count == 0 ? null : string.Join("; ", kept);
    }

    /// <summary>The cookie names in a Cookie header, minus OpenTrueView's own.</summary>
    public static IEnumerable<string> Names(string? header) =>
        (header ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(NameOf).Where(n => n.Length > 0 && !IsReserved(n));

    /// <summary>
    /// A camera's Set-Cookie made safe to hand to the browser, or null to drop it.
    ///
    /// <para>A cookie under one of OpenTrueView's own names is dropped: it would sign the
    /// administrator out, or worse, put a camera's value where the site reads a session.
    /// A <c>Domain</c> attribute is removed, because a camera naming its own address there makes
    /// the browser reject the cookie outright on any other host - which looks like a camera that
    /// will not stay signed in.</para>
    /// </summary>
    public static string? AcceptSetCookie(string setCookie)
    {
        var parts = (setCookie ?? "").Split(';', StringSplitOptions.TrimEntries).ToList();
        if (parts.Count == 0 || parts[0].Length == 0) return null;

        var name = NameOf(parts[0]);
        if (name.Length == 0 || IsReserved(name)) return null;

        parts.RemoveAll(p => p.StartsWith("domain=", StringComparison.OrdinalIgnoreCase));
        return string.Join("; ", parts);
    }

    /// <summary>The name a Set-Cookie sets.</summary>
    public static string SetCookieName(string setCookie) =>
        NameOf((setCookie ?? "").Split(';', 2)[0]);

    private static string NameOf(string pair)
    {
        var eq = pair.IndexOf('=');
        return (eq < 0 ? pair : pair[..eq]).Trim();
    }

    private static bool IsReserved(string name) =>
        Reserved.Any(r => string.Equals(r, name, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ headers

    /// <summary>
    /// A request header value with this port's origin replaced by the camera's own, so that a
    /// camera checking Origin or Referer against itself sees itself.
    /// </summary>
    public static string ToCamera(string value, string ourOrigin, string cameraOrigin) =>
        value.Replace(ourOrigin.TrimEnd('/'), cameraOrigin.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A redirect pointing at the camera's own address, pointed back at this port instead - or
    /// left alone when it goes anywhere else, because sending a browser somewhere this proxy does
    /// not lead is the camera's decision to make, not one to quietly rewrite.
    /// </summary>
    public static string FromCamera(string location, string ourOrigin, string cameraOrigin)
    {
        var cam = cameraOrigin.TrimEnd('/');
        return location.StartsWith(cam, StringComparison.OrdinalIgnoreCase)
            ? ourOrigin.TrimEnd('/') + location[cam.Length..]
            : location;
    }

    /// <summary>
    /// Response headers from a camera that must not reach the browser.
    ///
    /// <para>Strict-Transport-Security above all: a camera that sends it would pin HSTS on the
    /// site's own address, and HSTS on a self-signed host removes the browser's click-through,
    /// locking the administrator out of OpenTrueView itself.</para>
    /// </summary>
    /// <para>And every caching header, replaced by <see cref="NoStore"/>. One address serves every
    /// camera, so a validator from one camera could even be answered 304 by another on a matching
    /// date - nothing a camera says about keeping a response can be trusted here.</para>
    public static bool DropFromCamera(string header) =>
        header.Equals("Strict-Transport-Security", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Alt-Svc", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Cache-Control", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Expires", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("ETag", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Last-Modified", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Pragma", StringComparison.OrdinalIgnoreCase) ||
        IsHopByHop(header);

    /// <summary>Request headers that are about this connection rather than the request.</summary>
    /// <para>The browser's conditional headers too: what it is holding came from whichever camera
    /// was open before, and must not be offered to this one as if it were its own.</para>
    public static bool DropToCamera(string header) =>
        IsHopByHop(header) ||
        header.Equals("If-None-Match", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("If-Modified-Since", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Host", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Cookie", StringComparison.OrdinalIgnoreCase) ||
        header.StartsWith("X-Forwarded-", StringComparison.OrdinalIgnoreCase) ||
        header.StartsWith("Sec-WebSocket-", StringComparison.OrdinalIgnoreCase);

    private static bool IsHopByHop(string header) =>
        header.Equals("Connection", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Keep-Alive", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Upgrade", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Proxy-Connection", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Proxy-Authenticate", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Proxy-Authorization", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("TE", StringComparison.OrdinalIgnoreCase) ||
        header.Equals("Trailer", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether a request to OpenTrueView itself came from a camera's page.
    ///
    /// <para>The camera page runs on this host, so to the browser it is the same <i>site</i> as
    /// OpenTrueView - a different origin, but SameSite=Strict does not tell the two apart. A
    /// camera page could therefore send requests to the site that carry the administrator's
    /// session. Browsers put the Origin on every cross-origin write, so the site refuses any
    /// request whose Origin is one of these ports, which closes that door without trusting
    /// camera firmware to be benign.</para>
    /// </summary>
    public static bool FromCameraPort(string? origin, IReadOnlySet<int> cameraPorts)
    {
        if (string.IsNullOrEmpty(origin) || cameraPorts.Count == 0) return false;
        if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri)) return false;
        return cameraPorts.Contains(uri.Port);
    }
}

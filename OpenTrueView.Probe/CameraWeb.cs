namespace OpenTrueView.Probe;

/// <summary>
/// A link to a camera's own web interface.
///
/// <para><b>Why this is worth a file rather than string concatenation at each call site.</b> This
/// fleet needs that link more than most: six cameras will only take their encoder settings in
/// their own UI, <c>.26</c> needs its sensitivity lowered there, <c>.23</c> wants a detection
/// zone, and the four Reolinks can only have their clocks set from Reolink's own app. The health
/// page already tells people to go there several times per check - and then made them find the
/// address themselves.</para>
///
/// <para><b>And it has a sharp edge that has already cut once.</b> <c>.17</c> hands out URLs with
/// a working credential in them: its ONVIF snapshot URI carries the password in plain text and
/// its stream URI carries the MD5 the camera actually accepts. Anything built by taking a stored
/// URL and trimming the path back would put that credential in an <c>href</c>, in browser history
/// and in the Referer header, which is exactly the leak <see cref="ProfilePicker"/> was changed to
/// stop. So the link is built from <see cref="CameraConfig.Host"/> and nothing else, and this type
/// exists so there is one place that is true of.</para>
/// </summary>
public static class CameraWeb
{
    /// <summary>
    /// Where a person goes to change what OpenTrueView cannot. Null when the host is not something
    /// that can be put in a link at all.
    ///
    /// <para>Port 80 always, never the ONVIF port. Reolink answers ONVIF on 8000 and its web
    /// interface on 80, so reusing the discovered service port - which is the obvious shortcut,
    /// since it is already stored - would send four of fourteen cameras to a page that is not
    /// their UI. A camera that redirects to HTTPS does so itself.</para>
    /// </summary>
    public static string? UrlFor(CameraConfig camera) => UrlForHost(camera.Host);

    public static string? UrlForHost(string? host)
    {
        var bare = (host ?? "").Trim();
        if (bare.Length == 0) return null;

        // A host that was typed as a full URL keeps only its host part. Deliberately not its
        // scheme, port, path or - the point of all this - its userinfo.
        if (Uri.TryCreate(bare, UriKind.Absolute, out var typed) && typed.Host.Length > 0)
            bare = typed.Host;

        // An address goes back out in its canonical form, and an IPv6 one in brackets - without
        // them "http://::1/" is not a URL at all.
        if (System.Net.IPAddress.TryParse(bare, out var ip))
            return ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6
                ? $"http://[{ip}]/"
                : $"http://{ip}/";

        // Anything else has to be a plain host name. Refused rather than emitted and hoped for:
        // a credential smuggled in as "admin:123456@192.168.20.17" contains characters no host
        // name may contain, so this is the check that stops it rather than a separate one.
        if (bare.Any(c => c is '@' or '/' or '\\' or '?' or '#' or ':' or ' ')) return null;

        return $"http://{bare}/";
    }
}

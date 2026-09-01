using System.Globalization;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

public sealed record StreamProfile(
    string Token, string Name, string? Encoding,
    int Width, int Height, double FrameRate, int Bitrate, int GovLength,
    string? StreamUri, string? SnapshotUri,
    string? EncoderToken = null);

/// <summary>
/// The handful of ONVIF calls that matter when you are deciding how to record a camera.
/// </summary>
/// <summary>One of a camera's audio outputs - a speaker, or a socket for one.</summary>
public sealed record AudioOutput(string Token, int? Level);

public sealed partial class OnvifDevice(string deviceServiceUrl, string user, string pass)
{
    public string DeviceServiceUrl { get; } = deviceServiceUrl;
    public string? MediaUrl { get; private set; }
    public string? Media2Url { get; private set; }
    public string? EventsUrl { get; private set; }

    /// <summary>
    /// The PTZ service, when the camera lists one. Null means it did not - which is a clean "this
    /// camera does not move" only in the sense that nothing here can ask it to. See
    /// <see cref="CameraPtz"/> for why a service that IS listed still settles nothing.
    /// </summary>
    public string? PtzUrl { get; private set; }

    public static string DeviceUrlFor(string host) =>
        host.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            ? host
            : $"http://{host}/onvif/device_service";

    /// <summary>
    /// Finds the device service, trying the ports cameras actually use.
    ///
    /// Port 80 is the common case, but **Reolink serves ONVIF on 8000**. Assuming 80 is why
    /// .20/.25/.31/.32 were written off as "ONVIF disabled" on 2026-08-18 - they had been
    /// answering on 8000 the whole time. GetSystemDateAndTime is the right probe because
    /// ONVIF requires it to work unauthenticated, so this costs nothing and needs no
    /// credentials.
    /// </summary>
    public static async Task<string> ResolveDeviceUrlAsync(string host, CancellationToken ct = default)
    {
        if (host.StartsWith("http", StringComparison.OrdinalIgnoreCase)) return host;

        foreach (var candidate in new[]
                 {
                     $"http://{host}/onvif/device_service",
                     $"http://{host}:8000/onvif/device_service"
                 })
        {
            try
            {
                await Soap.CallAsync(candidate, new XElement(Soap.Tds + "GetSystemDateAndTime"),
                    null, null, "http://www.onvif.org/ver10/device/wsdl/GetSystemDateAndTime", ct);
                return candidate;
            }
            catch
            {
                // Wrong port, or the camera wants auth even for this; try the next.
            }
        }

        return DeviceUrlFor(host);
    }

    public async Task<Dictionary<string, string>> GetDeviceInformationAsync(CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(DeviceServiceUrl, new XElement(Soap.Tds + "GetDeviceInformation"),
            user, pass, "http://www.onvif.org/ver10/device/wsdl/GetDeviceInformation", ct);

        var resp = body.Element(Soap.Tds + "GetDeviceInformationResponse");
        return resp?.Elements().ToDictionary(e => e.Name.LocalName, e => e.Value) ?? [];
    }

    /// <summary>
    /// The camera's MAC address, or null when it will not say.
    ///
    /// <para><b>Why bother, on a fleet addressed by IP.</b> An address is where a camera is
    /// today; the MAC is which camera it is. On DHCP a unit that comes back on a different
    /// address is indistinguishable from a different unit, and this fleet has fourteen cameras
    /// from three vendors whose ONVIF model strings are things like <c>IPC</c> and
    /// <c>General IP Camera</c> — four of them share a name. The first three bytes are also the
    /// vendor, which is the only machine-readable answer to the NDAA question this file already
    /// records as a live operational concern.</para>
    ///
    /// <para>Best-effort by construction: it is a nicety, and a camera that refuses the call - or
    /// answers it without a <c>HwAddress</c>, which is legal - must not stop it being added.</para>
    /// </summary>
    public async Task<string?> GetMacAddressAsync(CancellationToken ct = default)
    {
        try
        {
            var body = await Soap.CallAsync(DeviceServiceUrl, new XElement(Soap.Tds + "GetNetworkInterfaces"),
                user, pass, "http://www.onvif.org/ver10/device/wsdl/GetNetworkInterfaces", ct);

            return MacFrom(body);
        }
        catch (Exception ex) when (ex is SoapFaultException or InvalidOperationException or HttpRequestException
                                       or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads the MAC out of a <c>GetNetworkInterfacesResponse</c> body.
    ///
    /// <para><b>The wrapper is tds and its contents are tt</b>, and that split cost a round of
    /// live probing to find: <c>NetworkInterfaces</c> is in the device WSDL namespace because it
    /// is part of the operation's response, but <c>Info</c>, <c>Enabled</c> and <c>HwAddress</c>
    /// are ONVIF <i>schema</i> types and live in tt. Reading the lot as tds finds nothing at all
    /// on every camera — which is indistinguishable from a fleet that will not answer, and is
    /// exactly what it looked like until this was pulled out and given a response to parse.</para>
    ///
    /// <para>Separated from the call so it can be tested against a real body rather than against
    /// a camera.</para>
    /// </summary>
    public static string? MacFrom(XElement body)
    {
        var interfaces = body.Descendants(Soap.Tds + "NetworkInterfaces").ToList();

        // The interface that is up wins. A camera with a disabled second NIC would otherwise
        // report whichever one the firmware happened to list first, and that is the one not
        // carrying the video.
        var mac =
            interfaces.FirstOrDefault(i => i.Element(Soap.Tt + "Enabled")?.Value == "true")
                ?.Descendants(Soap.Tt + "HwAddress").FirstOrDefault()?.Value
            ?? body.Descendants(Soap.Tt + "HwAddress").FirstOrDefault()?.Value;

        return NormaliseMac(mac);
    }

    /// <summary>
    /// One spelling. Vendors return <c>00:11:22:33:44:55</c>, <c>00-11-22-33-44-55</c> and
    /// <c>001122334455</c>, and a fleet listing that shows all three formats invites somebody to
    /// conclude two of them are different kinds of thing.
    /// </summary>
    public static string? NormaliseMac(string? raw)
    {
        if (raw is null) return null;

        var hex = new string(raw.Where(Uri.IsHexDigit).ToArray()).ToUpperInvariant();
        if (hex.Length != 12) return null;

        // All-zero is what a camera returns when it does not know its own address, and reporting
        // it as an identity would be worse than reporting nothing.
        if (hex.All(c => c == '0')) return null;

        return string.Join(':', Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
    }

    /// <summary>
    /// Resolves the media and events endpoints. Cameras disagree about which of these two
    /// calls they implement, so try the modern one and fall back.
    /// </summary>
    public async Task ResolveServicesAsync(CancellationToken ct = default)
    {
        try
        {
            var body = await Soap.CallAsync(DeviceServiceUrl,
                new XElement(Soap.Tds + "GetServices", new XElement(Soap.Tds + "IncludeCapability", "false")),
                user, pass, "http://www.onvif.org/ver10/device/wsdl/GetServices", ct);

            foreach (var svc in body.Descendants(Soap.Tds + "Service"))
            {
                var ns = svc.Element(Soap.Tds + "Namespace")?.Value ?? "";
                var addr = svc.Element(Soap.Tds + "XAddr")?.Value;
                if (addr is null) continue;
                if (ns.Contains("/ver10/media/wsdl")) MediaUrl ??= addr;
                if (ns.Contains("/ver20/media/wsdl")) Media2Url ??= addr;
                if (ns.Contains("/events/wsdl")) EventsUrl ??= addr;
                if (ns.Contains("/ptz/wsdl")) PtzUrl ??= addr;
            }
        }
        catch (Exception ex) when (ex is SoapFaultException or InvalidOperationException)
        {
            // Older firmware only answers GetCapabilities; fall through to it.
        }

        // PTZ is deliberately NOT part of this early return. Most cameras here list it in
        // GetServices or not at all, and a camera that answered GetServices completely has said
        // all it is going to; falling through to GetCapabilities for a service the device just
        // enumerated would cost every camera a second round trip to learn nothing.
        if (MediaUrl is not null && EventsUrl is not null) return;

        var caps = await Soap.CallAsync(DeviceServiceUrl,
            new XElement(Soap.Tds + "GetCapabilities", new XElement(Soap.Tds + "Category", "All")),
            user, pass, "http://www.onvif.org/ver10/device/wsdl/GetCapabilities", ct);

        MediaUrl ??= caps.Descendants(Soap.Tt + "Media").Elements(Soap.Tt + "XAddr").FirstOrDefault()?.Value;
        EventsUrl ??= caps.Descendants(Soap.Tt + "Events").Elements(Soap.Tt + "XAddr").FirstOrDefault()?.Value;
        PtzUrl ??= caps.Descendants(Soap.Tt + "PTZ").Elements(Soap.Tt + "XAddr").FirstOrDefault()?.Value;
    }

    public async Task<List<StreamProfile>> GetProfilesAsync(CancellationToken ct = default)
    {
        var media = MediaUrl ?? throw new InvalidOperationException("Media service not resolved.");
        var body = await Soap.CallAsync(media, new XElement(Soap.Trt + "GetProfiles"),
            user, pass, "http://www.onvif.org/ver10/media/wsdl/GetProfiles", ct);

        var profiles = new List<StreamProfile>();

        foreach (var p in body.Descendants(Soap.Trt + "Profiles"))
        {
            var token = p.Attribute("token")?.Value ?? "";
            var name = p.Element(Soap.Tt + "Name")?.Value ?? token;
            var enc = p.Descendants(Soap.Tt + "VideoEncoderConfiguration").FirstOrDefault();

            // Media1 only ever knew about H.264, so GovLength lives under an <H264> element.
            var gov = ParseInt(enc?.Element(Soap.Tt + "H264")?.Element(Soap.Tt + "GovLength")?.Value);

            // Media1 cannot be trusted for any of this, for three separate reasons, and all
            // three are fixed by preferring Media2 whenever the camera offers it:
            //
            //  - Dahua/Amcrest answer GetProfiles (and GetVideoEncoderConfiguration) with a
            //    stub holding only Name and UseCount - no resolution, no rate, no GOP.
            //  - Media1 predates HEVC, so its GovLength sits under an <H264> element that does
            //    not exist on an H.265 stream. Hikvision's H.265 profiles then parse perfectly
            //    except for the one number the whole pre-roll design turns on.
            //  - Worse, Media1's Encoding field has no legal H265 value, so firmware reports
            //    an H.265 encoder as "H264". Confirmed on .22 (2026-08-18): Media1 said H264,
            //    Media2 said H265, and the actual RTSP stream was H265. Believing Media1 there
            //    would route HEVC into the H.264 depacketiser and produce silent garbage.
            //
            // Hence: consult Media2 for every profile it knows about, not only the broken ones.
            if (enc?.Attribute("token")?.Value is { } encToken)
            {
                var m2 = await Media2EncodersAsync(ct);
                if (m2.TryGetValue(encToken, out var full))
                {
                    enc = full;
                    gov = ParseInt(full.Attribute("GovLength")?.Value);
                }
            }

            var res = enc?.Element(Soap.Tt + "Resolution");
            var rate = enc?.Element(Soap.Tt + "RateControl");

            profiles.Add(new StreamProfile(
                Token: token,
                Name: name,
                Encoding: enc?.Element(Soap.Tt + "Encoding")?.Value,
                Width: ParseInt(res?.Element(Soap.Tt + "Width")?.Value),
                Height: ParseInt(res?.Element(Soap.Tt + "Height")?.Value),
                FrameRate: ParseDouble(rate?.Element(Soap.Tt + "FrameRateLimit")?.Value),
                Bitrate: ParseInt(rate?.Element(Soap.Tt + "BitrateLimit")?.Value),
                GovLength: gov,
                StreamUri: await TryStreamUriAsync(media, token, ct),
                SnapshotUri: await TrySnapshotUriAsync(media, token, ct),
                EncoderToken: enc?.Attribute("token")?.Value));
        }

        return profiles;
    }

    private Dictionary<string, XElement>? _media2Encoders;

    /// <summary>
    /// Media2 encoder configurations, keyed by configuration token. Fetched once and cached;
    /// an empty map means the camera has no Media2 service or refused the call, in which case
    /// whatever Media1 gave us stands.
    /// </summary>
    private async Task<Dictionary<string, XElement>> Media2EncodersAsync(CancellationToken ct)
    {
        if (_media2Encoders is not null) return _media2Encoders;
        _media2Encoders = [];

        if (Media2Url is null) return _media2Encoders;

        try
        {
            var body = await Soap.CallAsync(Media2Url,
                new XElement(Soap.Tr2 + "GetVideoEncoderConfigurations"),
                user, pass, "http://www.onvif.org/ver20/media/wsdl/GetVideoEncoderConfigurations", ct);

            foreach (var c in body.Descendants(Soap.Tr2 + "Configurations"))
                if (c.Attribute("token")?.Value is { } t)
                    _media2Encoders[t] = c;
        }
        catch
        {
            // Media2 advertised but not usable; fall back to the Media1 values.
        }

        return _media2Encoders;
    }


    /// <summary>
    /// Writes frame rate, keyframe interval and bitrate back to the camera over Media2.
    ///
    /// This is the only honest place to put a frame-rate control. OpenTrueView never transcodes -
    /// that is a hard constraint, it is what keeps CPU near zero and stays clear of codec
    /// patent licensing - and without decoding there is no way to drop frames from an H.264 or
    /// H.265 stream: every non-keyframe is a delta from its predecessor, so discarding one
    /// corrupts everything after it until the next IDR. So "record this camera at 4 fps
    /// instead of 15" is a message to the camera's encoder, not a recorder setting.
    ///
    /// The whole configuration is sent back, not just the changed fields. ONVIF's Set calls
    /// replace the configuration wholesale, and cameras differ about which omitted elements
    /// they treat as "leave alone" versus "reset to default" - Dahua in particular. Round-
    /// tripping the element the camera itself returned avoids guessing.
    /// </summary>
    public async Task<string> SetVideoEncoderAsync(
        string encoderToken, int? frameRate, int? govLength, int? bitrateKbps, CancellationToken ct = default)
    {
        var encoders = Media2Url is null ? [] : await Media2EncodersAsync(ct);

        // Reolink serves no Media2 at all. That is survivable here in a way it is not for
        // *reading* a profile, because all four Reolinks on this fleet are H.264 - and Media1
        // can express an H.264 encoder perfectly well. Its GovLength just lives in a different
        // place: an <H264> child element rather than an attribute. The Media1 path is only
        // hopeless for H.265, which Media1 predates and cannot describe at all.
        if (!encoders.TryGetValue(encoderToken, out var existing))
            return await SetVideoEncoderViaMedia1Async(encoderToken, frameRate, govLength, bitrateKbps, ct);

        var config = new XElement(existing);            // clone; never mutate the cache
        config.Name = Soap.Tr2 + "Configuration";

        var changes = new List<string>();

        if (govLength is { } gov)
        {
            changes.Add($"GOP {config.Attribute("GovLength")?.Value ?? "?"} -> {gov}");
            config.SetAttributeValue("GovLength", gov);
        }

        var rateControl = config.Element(Soap.Tt + "RateControl");

        if (frameRate is { } fps)
        {
            if (rateControl is null) throw new InvalidOperationException(
                "The camera returned no RateControl block, so its frame rate cannot be set over ONVIF.");

            var element = rateControl.Element(Soap.Tt + "FrameRateLimit");
            changes.Add($"fps {element?.Value ?? "?"} -> {fps}");
            element?.SetValue(fps);
        }

        if (bitrateKbps is { } kbps)
        {
            if (rateControl is null) throw new InvalidOperationException(
                "The camera returned no RateControl block, so its bitrate cannot be set over ONVIF.");

            var element = rateControl.Element(Soap.Tt + "BitrateLimit");
            changes.Add($"bitrate {element?.Value ?? "?"} -> {kbps} kbps");
            element?.SetValue(kbps);
        }

        if (changes.Count == 0) return "nothing to change";

        // Non-null by construction: the token was found in the Media2 map, which is only ever
        // populated when Media2Url is set.
        await Soap.CallAsync(Media2Url!,
            new XElement(Soap.Tr2 + "SetVideoEncoderConfiguration", config),
            user, pass, "http://www.onvif.org/ver20/media/wsdl/SetVideoEncoderConfiguration", ct);

        // The cache now describes what the camera used to be. Drop it so the verification read
        // that follows goes back to the camera rather than reporting our own request back.
        _media2Encoders = null;

        return string.Join(", ", changes);
    }

    /// <summary>
    /// The Media1 fallback, for cameras that expose no Media2 service - which on this fleet
    /// means the four Reolinks.
    ///
    /// Two differences from the Media2 path, both of which will silently do nothing if missed:
    /// <c>GovLength</c> is a child of an <c>&lt;H264&gt;</c> element rather than an attribute
    /// on the configuration, and the request needs an explicit <c>ForcePersistence</c> or
    /// several firmwares apply the change only until the next reboot.
    /// </summary>
    private async Task<string> SetVideoEncoderViaMedia1Async(
        string encoderToken, int? frameRate, int? govLength, int? bitrateKbps, CancellationToken ct)
    {
        var media = MediaUrl ?? throw new InvalidOperationException("Media service not resolved.");

        var body = await Soap.CallAsync(media,
            new XElement(Soap.Trt + "GetVideoEncoderConfiguration",
                new XElement(Soap.Trt + "ConfigurationToken", encoderToken)),
            user, pass, "http://www.onvif.org/ver10/media/wsdl/GetVideoEncoderConfiguration", ct);

        var existing = body.Descendants().FirstOrDefault(e => e.Name.LocalName == "Configuration")
            ?? throw new InvalidOperationException(
                $"Camera returned no Media1 encoder configuration for '{encoderToken}'.");

        var config = new XElement(existing) { Name = Soap.Trt + "Configuration" };
        var encoding = config.Element(Soap.Tt + "Encoding")?.Value ?? "";

        var changes = new List<string>();

        if (govLength is { } gov)
        {
            var h264 = config.Element(Soap.Tt + "H264");

            if (h264 is null)
                throw new InvalidOperationException(
                    encoding.Contains("265", StringComparison.OrdinalIgnoreCase)
                        ? "This camera has no Media2 service and is encoding H.265, which Media1 cannot " +
                          "describe - so its keyframe interval cannot be set over ONVIF. Change it in the " +
                          "camera's own web UI."
                        : "The camera's Media1 encoder configuration has no H264 block, so its keyframe " +
                          "interval cannot be set over ONVIF.");

            var element = h264.Element(Soap.Tt + "GovLength");
            changes.Add($"GOP {element?.Value ?? "?"} -> {gov}");
            element?.SetValue(gov);
        }

        var rateControl = config.Element(Soap.Tt + "RateControl");

        if (frameRate is { } fps)
        {
            var element = rateControl?.Element(Soap.Tt + "FrameRateLimit");
            changes.Add($"fps {element?.Value ?? "?"} -> {fps}");
            element?.SetValue(fps);
        }

        if (bitrateKbps is { } kbps)
        {
            var element = rateControl?.Element(Soap.Tt + "BitrateLimit");
            changes.Add($"bitrate {element?.Value ?? "?"} -> {kbps} kbps");
            element?.SetValue(kbps);
        }

        if (changes.Count == 0) return "nothing to change";

        await Soap.CallAsync(media,
            new XElement(Soap.Trt + "SetVideoEncoderConfiguration",
                config,
                new XElement(Soap.Trt + "ForcePersistence", "true")),
            user, pass, "http://www.onvif.org/ver10/media/wsdl/SetVideoEncoderConfiguration", ct);

        return string.Join(", ", changes) + " (via Media1)";
    }

    private async Task<string?> TryStreamUriAsync(string media, string token, CancellationToken ct)
    {
        try
        {
            var body = await Soap.CallAsync(media,
                new XElement(Soap.Trt + "GetStreamUri",
                    new XElement(Soap.Trt + "StreamSetup",
                        new XElement(Soap.Tt + "Stream", "RTP-Unicast"),
                        new XElement(Soap.Tt + "Transport", new XElement(Soap.Tt + "Protocol", "RTSP"))),
                    new XElement(Soap.Trt + "ProfileToken", token)),
                user, pass, "http://www.onvif.org/ver10/media/wsdl/GetStreamUri", ct);

            return body.Descendants(Soap.Tt + "Uri").FirstOrDefault()?.Value;
        }
        catch { return null; }
    }

    private async Task<string?> TrySnapshotUriAsync(string media, string token, CancellationToken ct)
    {
        try
        {
            var body = await Soap.CallAsync(media,
                new XElement(Soap.Trt + "GetSnapshotUri", new XElement(Soap.Trt + "ProfileToken", token)),
                user, pass, "http://www.onvif.org/ver10/media/wsdl/GetSnapshotUri", ct);

            return body.Descendants(Soap.Tt + "Uri").FirstOrDefault()?.Value;
        }
        catch { return null; }
    }

    /// <summary>
    /// The topic set is the interesting part: it is where a camera advertises whether it can
    /// tell you "person" or "vehicle" rather than only "something moved".
    /// </summary>
    /// <summary>
    /// The camera's <b>audio outputs</b> - a speaker, or a line out to one. Empty means this
    /// camera has nothing to play sound through, so no amount of client work makes talkback
    /// possible on it.
    ///
    /// <para>Asked over Media ver10, because <c>GetAudioOutputs</c> never moved to ver20 and the
    /// Reolinks on this fleet expose no ver20 media service at all. A camera without the feature
    /// answers a SOAP fault, which is a clean no rather than an error - the caller treats it as
    /// an empty list and says which of the two it was.</para>
    ///
    /// <para>Children are matched on <b>local name</b>, not on namespace. That is not laziness:
    /// <see cref="MacFrom"/> is on this class because <c>GetNetworkInterfaces</c> returns its
    /// wrapper in the device WSDL namespace and everything inside it in the schema namespace, and
    /// reading the lot as one namespace found nothing <i>on every camera</i> - indistinguishable
    /// from a fleet that refuses the call. A survey whose whole job is to answer "does this exist"
    /// must not be able to fail that way.</para>
    /// </summary>
    public async Task<List<AudioOutput>> GetAudioOutputsAsync(CancellationToken ct = default)
    {
        var media = MediaUrl ?? throw new InvalidOperationException("Media service not resolved.");

        var body = await Soap.CallAsync(media, new XElement(Soap.Trt + "GetAudioOutputs"),
            user, pass, "http://www.onvif.org/ver10/media/wsdl/GetAudioOutputs", ct);

        var outputs = body.Descendants()
            .Where(e => e.Name.LocalName == "AudioOutputs")
            .Select(e => e.Attribute("token")?.Value)
            .Where(t => !string.IsNullOrWhiteSpace(t))
            .Distinct()
            .Select(t => new AudioOutput(t!, null))
            .ToList();

        if (outputs.Count == 0) return outputs;

        // The level is best-effort and never load-bearing: a camera that lists an output and
        // refuses to describe its configuration still has an output.
        try
        {
            var cfg = await Soap.CallAsync(media, new XElement(Soap.Trt + "GetAudioOutputConfigurations"),
                user, pass, "http://www.onvif.org/ver10/media/wsdl/GetAudioOutputConfigurations", ct);

            var levels = cfg.Descendants()
                .Where(e => e.Name.LocalName == "Configurations")
                .Select(e => (
                    Output: e.Descendants().FirstOrDefault(c => c.Name.LocalName == "OutputToken")?.Value,
                    Level: e.Descendants().FirstOrDefault(c => c.Name.LocalName == "OutputLevel")?.Value))
                .Where(x => x.Output is not null)
                .ToDictionary(x => x.Output!, x => ParseInt(x.Level));

            for (var i = 0; i < outputs.Count; i++)
                if (levels.TryGetValue(outputs[i].Token, out var level))
                    outputs[i] = outputs[i] with { Level = level };
        }
        catch (SoapFaultException) { }
        catch (InvalidOperationException) { }
        catch (HttpRequestException) { }

        return outputs;
    }

    public async Task<List<string>> GetEventTopicsAsync(CancellationToken ct = default)
    {
        var events = EventsUrl ?? throw new InvalidOperationException("Events service not resolved.");
        var body = await Soap.CallAsync(events, new XElement(Soap.Tev + "GetEventProperties"),
            user, pass, "http://www.onvif.org/ver10/events/wsdl/GetEventProperties", ct);

        var set = body.Descendants(Soap.Wstop + "TopicSet").FirstOrDefault();
        if (set is null) return [];

        var topics = new List<string>();
        Walk(set, "", topics);
        return topics;
    }

    private static void Walk(XElement node, string path, List<string> found)
    {
        foreach (var child in node.Elements())
        {
            if (child.Name.Namespace == Soap.Wstop && child.Name.LocalName == "Documentation") continue;

            var name = child.Name.LocalName;
            var next = path.Length == 0 ? name : $"{path}/{name}";

            var isTopic = child.Attributes().Any(a => a.Name.LocalName == "topic" && a.Value == "true");
            if (isTopic)
            {
                var fields = child.Descendants(Soap.Tt + "SimpleItemDescription")
                    .Select(d => d.Attribute("Name")?.Value)
                    .Where(v => v is not null)
                    .Distinct()
                    .ToArray();

                found.Add(fields.Length == 0 ? next : $"{next}   [{string.Join(", ", fields)}]");
            }

            Walk(child, next, found);
        }
    }

    private static int ParseInt(string? s) =>
        int.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;

    // Dahua reports rates as "6.000000", which int.TryParse rejects outright - parsing these
    // as ints silently yielded 0 fps and made every Dahua profile look like a dead stream.
    private static double ParseDouble(string? s) =>
        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;
}

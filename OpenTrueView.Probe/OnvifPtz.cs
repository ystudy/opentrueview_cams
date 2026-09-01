using System.Globalization;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

/// <summary>
/// One movement axis, as the camera describes its own limits. The range is the camera's own
/// numbers and is deliberately not normalised here - a camera reporting pan as -180..180 degrees
/// and one reporting it as -1..1 generic are saying different things, and flattening them would
/// throw away the only clue about which.
/// </summary>
public sealed record PtzAxis(string Space, double Min, double Max)
{
    /// <summary>The ONVIF generic spaces are unitless -1..1; anything else names real units.</summary>
    public bool Generic => Space.Contains("Generic", StringComparison.OrdinalIgnoreCase);

    public string Summary =>
        $"{Min.ToString("0.##", CultureInfo.InvariantCulture)}..{Max.ToString("0.##", CultureInfo.InvariantCulture)}" +
        (Generic ? "" : $" ({Space.Split('/').LastOrDefault()})");
}

/// <summary>
/// A PTZ node - the camera's own account of what it can move and how far.
///
/// <para><b>A node is a claim, not a motor.</b> ONVIF lets a device expose the PTZ service and a
/// fully populated node whether or not anything behind it turns, and this fleet has punished that
/// exact assumption repeatedly in other forms - an encoder that accepts settings it never applies,
/// a clock that discards writes, a motion topic advertised and never fired. What a node settles is
/// which commands are legal to send. Whether sending one changes the picture is a separate
/// question, and only a real move answers it.</para>
/// </summary>
public sealed record PtzNodeFacts(string Token, string Name)
{
    public PtzAxis? ContinuousPanTilt { get; init; }
    public PtzAxis? ContinuousZoom { get; init; }
    public PtzAxis? AbsolutePanTilt { get; init; }
    public PtzAxis? AbsoluteZoom { get; init; }
    public PtzAxis? RelativePanTilt { get; init; }
    public PtzAxis? RelativeZoom { get; init; }

    public int MaximumPresets { get; init; }
    public bool HomeSupported { get; init; }

    /// <summary>Wiper, lamp, washer - vendor extras, kept verbatim because they are vendor strings.</summary>
    public IReadOnlyList<string> AuxiliaryCommands { get; init; } = [];

    /// <summary>Whether anything here would let this camera pan or tilt at all.</summary>
    public bool PanTilts => ContinuousPanTilt is not null || AbsolutePanTilt is not null || RelativePanTilt is not null;

    /// <summary>Whether anything here would let it zoom.</summary>
    public bool Zooms => ContinuousZoom is not null || AbsoluteZoom is not null || RelativeZoom is not null;
}

/// <summary>Where a camera says it is pointing, and whether it is moving.</summary>
public sealed record PtzStatus(double? Pan, double? Tilt, double? Zoom)
{
    /// <summary>
    /// IDLE or MOVING, per axis, when the camera reports it at all.
    ///
    /// <para>Null is the interesting value rather than a missing detail. ONVIF makes MoveStatus
    /// optional, and a device with no motor has nothing to say about one - so a camera that
    /// answers GetStatus with a position and <b>no</b> move status is the shape a firmware stub
    /// takes. It is evidence, not proof, and it is reported rather than acted on.</para>
    /// </summary>
    public string? PanTiltState { get; init; }
    public string? ZoomState { get; init; }

    /// <summary>The camera's own clock on the reading, when it gave one.</summary>
    public DateTimeOffset? At { get; init; }
}

/// <summary>A stored position somebody can send the camera back to.</summary>
public sealed record PtzPreset(string Token, string Name);

public sealed partial class OnvifDevice
{
    private string Ptz => PtzUrl
        ?? throw new InvalidOperationException("This camera lists no PTZ service.");

    private const string PtzAction = "http://www.onvif.org/ver20/ptz/wsdl/";

    // ---------------------------------------------------------------- asking

    public async Task<List<PtzNodeFacts>> GetPtzNodesAsync(CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(Ptz, new XElement(Soap.Tptz + "GetNodes"),
            user, pass, PtzAction + "GetNodes", ct);

        var nodes = new List<PtzNodeFacts>();

        foreach (var n in body.Descendants(Soap.Tptz + "PTZNode"))
        {
            var spaces = n.Element(Soap.Tt + "SupportedPTZSpaces");
            var token = n.Attribute("token")?.Value ?? "";

            nodes.Add(new PtzNodeFacts(token, n.Element(Soap.Tt + "Name")?.Value ?? token)
            {
                ContinuousPanTilt = AxisFrom(spaces, "ContinuousPanTiltVelocitySpace"),
                ContinuousZoom    = AxisFrom(spaces, "ContinuousZoomVelocitySpace"),
                AbsolutePanTilt   = AxisFrom(spaces, "AbsolutePanTiltPositionSpace"),
                AbsoluteZoom      = AxisFrom(spaces, "AbsoluteZoomPositionSpace"),
                RelativePanTilt   = AxisFrom(spaces, "RelativePanTiltTranslationSpace"),
                RelativeZoom      = AxisFrom(spaces, "RelativeZoomTranslationSpace"),
                MaximumPresets    = ParseInt(n.Element(Soap.Tt + "MaximumNumberOfPresets")?.Value),
                HomeSupported     = n.Element(Soap.Tt + "HomeSupported")?.Value is "true" or "1",
                AuxiliaryCommands = n.Elements(Soap.Tt + "AuxiliaryCommands")
                                        .Select(a => a.Value)
                                        .Where(v => !string.IsNullOrWhiteSpace(v))
                                        .ToList()
            });
        }

        return nodes;
    }

    /// <summary>
    /// The PTZ configurations and how many media profiles each is bound into.
    ///
    /// <para>UseCount is worth having on its own: a configuration bound into no profile is one no
    /// move command can name, so a camera can list a service, a node and a configuration and still
    /// have nothing a client could actually drive.</para>
    /// </summary>
    public async Task<Dictionary<string, int>> GetPtzConfigurationUseAsync(CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(Ptz, new XElement(Soap.Tptz + "GetConfigurations"),
            user, pass, PtzAction + "GetConfigurations", ct);

        var map = new Dictionary<string, int>();

        foreach (var c in body.Descendants(Soap.Tptz + "PTZConfiguration"))
            if (c.Attribute("token")?.Value is { Length: > 0 } token)
                map[token] = ParseInt(c.Element(Soap.Tt + "UseCount")?.Value);

        return map;
    }

    public async Task<PtzStatus> GetPtzStatusAsync(string profileToken, CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "GetStatus", new XElement(Soap.Tptz + "ProfileToken", profileToken)),
            user, pass, PtzAction + "GetStatus", ct);

        var pos = body.Descendants(Soap.Tt + "Position").FirstOrDefault();
        var pt = pos?.Element(Soap.Tt + "PanTilt");
        var zm = pos?.Element(Soap.Tt + "Zoom");
        var move = body.Descendants(Soap.Tt + "MoveStatus").FirstOrDefault();

        DateTimeOffset? at = null;
        if (body.Descendants(Soap.Tt + "UtcTime").FirstOrDefault()?.Value is { } utc &&
            DateTimeOffset.TryParse(utc, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed))
            at = parsed;

        return new PtzStatus(
            ParseNullable(pt?.Attribute("x")?.Value),
            ParseNullable(pt?.Attribute("y")?.Value),
            ParseNullable(zm?.Attribute("x")?.Value))
        {
            PanTiltState = move?.Element(Soap.Tt + "PanTilt")?.Value,
            ZoomState    = move?.Element(Soap.Tt + "Zoom")?.Value,
            At = at
        };
    }

    public async Task<List<PtzPreset>> GetPtzPresetsAsync(string profileToken, CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "GetPresets", new XElement(Soap.Tptz + "ProfileToken", profileToken)),
            user, pass, PtzAction + "GetPresets", ct);

        return body.Descendants(Soap.Tptz + "Preset")
            .Select(p => new PtzPreset(
                p.Attribute("token")?.Value ?? "",
                p.Element(Soap.Tt + "Name")?.Value ?? p.Attribute("token")?.Value ?? ""))
            .Where(p => p.Token.Length > 0)
            .ToList();
    }

    // ---------------------------------------------------------------- moving

    /// <summary>
    /// Starts a move that runs until something stops it. <b>Never call this without stopping it.</b>
    ///
    /// <para>The <c>Timeout</c> below is the camera's own dead-man switch and it is sent because
    /// the standard offers it - but nothing here relies on it, because a camera that accepts a
    /// value and ignores it is this fleet's single most reproducible behaviour. The caller stops
    /// the move itself. <see cref="CameraPtz.NudgeAsync"/> is the only thing that should be
    /// calling this, and it is built around exactly that guarantee.</para>
    /// </summary>
    public async Task PtzContinuousMoveAsync(
        string profileToken, double pan, double tilt, double zoom,
        TimeSpan timeout, CancellationToken ct = default)
    {
        var velocity = new XElement(Soap.Tptz + "Velocity");

        // Only the axes actually being driven are named. An explicit zero is not the same as
        // silence: firmware differs about whether it means "stop that axis" or "no opinion", and
        // sending only what is meant removes the question rather than answering it per vendor.
        if (pan != 0 || tilt != 0)
            velocity.Add(new XElement(Soap.Tt + "PanTilt",
                new XAttribute("x", Num(pan)), new XAttribute("y", Num(tilt))));

        if (zoom != 0)
            velocity.Add(new XElement(Soap.Tt + "Zoom", new XAttribute("x", Num(zoom))));

        if (!velocity.HasElements)
            throw new ArgumentException("A continuous move with no velocity on any axis is not a move.");

        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "ContinuousMove",
                new XElement(Soap.Tptz + "ProfileToken", profileToken),
                velocity,
                new XElement(Soap.Tptz + "Timeout", Duration(timeout))),
            user, pass, PtzAction + "ContinuousMove", ct);
    }

    /// <summary>
    /// Stops a move, naming both axes explicitly, always.
    ///
    /// <para>ONVIF makes both flags optional and defaults them to <i>false</i>, so a Stop that
    /// names neither axis is a well-formed request to stop nothing - which from outside is
    /// indistinguishable from a camera that will not stop.</para>
    /// </summary>
    public async Task PtzStopAsync(string profileToken, CancellationToken ct = default) =>
        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "Stop",
                new XElement(Soap.Tptz + "ProfileToken", profileToken),
                new XElement(Soap.Tptz + "PanTilt", "true"),
                new XElement(Soap.Tptz + "Zoom", "true")),
            user, pass, PtzAction + "Stop", ct);

    /// <summary>Moves by an offset from wherever the camera is now. Self-limiting: it ends by itself.</summary>
    public async Task PtzRelativeMoveAsync(
        string profileToken, double pan, double tilt, double zoom, CancellationToken ct = default)
    {
        var translation = new XElement(Soap.Tptz + "Translation");

        if (pan != 0 || tilt != 0)
            translation.Add(new XElement(Soap.Tt + "PanTilt",
                new XAttribute("x", Num(pan)), new XAttribute("y", Num(tilt))));

        if (zoom != 0)
            translation.Add(new XElement(Soap.Tt + "Zoom", new XAttribute("x", Num(zoom))));

        if (!translation.HasElements)
            throw new ArgumentException("A relative move of zero on every axis is not a move.");

        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "RelativeMove",
                new XElement(Soap.Tptz + "ProfileToken", profileToken),
                translation),
            user, pass, PtzAction + "RelativeMove", ct);
    }

    /// <summary>Moves to a stated position. Self-limiting: it ends by itself.</summary>
    public async Task PtzAbsoluteMoveAsync(
        string profileToken, double? pan, double? tilt, double? zoom, CancellationToken ct = default)
    {
        var position = new XElement(Soap.Tptz + "Position");

        if (pan is not null || tilt is not null)
            position.Add(new XElement(Soap.Tt + "PanTilt",
                new XAttribute("x", Num(pan ?? 0)), new XAttribute("y", Num(tilt ?? 0))));

        if (zoom is not null)
            position.Add(new XElement(Soap.Tt + "Zoom", new XAttribute("x", Num(zoom.Value))));

        if (!position.HasElements)
            throw new ArgumentException("An absolute move naming no axis is not a move.");

        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "AbsoluteMove",
                new XElement(Soap.Tptz + "ProfileToken", profileToken),
                position),
            user, pass, PtzAction + "AbsoluteMove", ct);
    }

    public async Task PtzGotoPresetAsync(string profileToken, string preset, CancellationToken ct = default) =>
        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "GotoPreset",
                new XElement(Soap.Tptz + "ProfileToken", profileToken),
                new XElement(Soap.Tptz + "PresetToken", preset)),
            user, pass, PtzAction + "GotoPreset", ct);

    public async Task PtzGotoHomeAsync(string profileToken, CancellationToken ct = default) =>
        await Soap.CallAsync(Ptz,
            new XElement(Soap.Tptz + "GotoHomePosition",
                new XElement(Soap.Tptz + "ProfileToken", profileToken)),
            user, pass, PtzAction + "GotoHomePosition", ct);

    // ---------------------------------------------------------------- parsing

    internal static PtzAxis? AxisFrom(XElement? spaces, string name)
    {
        var e = spaces?.Element(Soap.Tt + name);
        if (e is null) return null;

        var x = e.Element(Soap.Tt + "XRange");

        return new PtzAxis(
            e.Element(Soap.Tt + "URI")?.Value ?? "",
            ParseNullable(x?.Element(Soap.Tt + "Min")?.Value) ?? 0,
            ParseNullable(x?.Element(Soap.Tt + "Max")?.Value) ?? 0);
    }

    /// <summary>
    /// Invariant formatting, always. A velocity written as <c>0,5</c> under a comma-decimal locale
    /// is either a SOAP fault or, worse, a number the camera reads as something else entirely -
    /// and this project has already paid once for a locale writing <c>-ss 10,345</c> into an
    /// ffmpeg command line.
    /// </summary>
    internal static string Num(double v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

    /// <summary>xs:duration, which is not a count of seconds however much it looks like one.</summary>
    internal static string Duration(TimeSpan t) =>
        "PT" + t.TotalSeconds.ToString("0.###", CultureInfo.InvariantCulture) + "S";

    internal static double? ParseNullable(string? s) =>
        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : null;
}

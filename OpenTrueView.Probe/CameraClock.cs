using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

/// <summary>What a camera says about its own clock, and how far out that makes it.</summary>
public sealed record ClockReading(
    DateTimeOffset? CameraUtc,
    TimeSpan? Drift,
    string Mode,
    string? TimeZone,
    bool DaylightSavings,
    string? NtpServer)
{
    /// <summary>
    /// What the camera calls its own local time. Diagnostic, and it earns its place: when a
    /// camera's UTC is wrong, local time is what says whether it failed to sync or synced fine
    /// and then applied the zone backwards. Those look identical in the UTC column and want
    /// opposite fixes.
    /// </summary>
    public DateTimeOffset? CameraLocal { get; init; }

    /// <summary>
    /// What the camera's local clock reads against what this host's does. Both sides are compared
    /// as bare wall-clock readings - the camera reports its local time with no offset attached,
    /// which is the whole reason its zone has to be set separately.
    /// </summary>
    public TimeSpan? LocalDrift => CameraLocal is { } l ? l.DateTime - DateTime.Now : null;

    public static readonly ClockReading Unknown = new(null, null, "unknown", null, false, null);

    public bool Reachable => CameraUtc is not null;

    /// <summary>
    /// Five seconds. Not a precision target - it is the point past which two cameras watching the
    /// same incident stop lining up frame for frame, which is the entire reason this matters.
    /// </summary>
    public static readonly TimeSpan Acceptable = TimeSpan.FromSeconds(5);

    public bool Aligned => Drift is { } d && d.Duration() <= Acceptable;

    public string DriftText => Drift switch
    {
        null => "unknown",
        { } d when d.Duration() < TimeSpan.FromSeconds(1) => "under 1 s",
        { } d when d.Duration() < TimeSpan.FromMinutes(2) => $"{d.TotalSeconds:+0;-0} s",
        { } d when d.Duration() < TimeSpan.FromHours(2) => $"{d.TotalMinutes:+0.0;-0.0} min",
        { } d when d.Duration() < TimeSpan.FromDays(2) => $"{d.TotalHours:+0.0;-0.0} h",
        { } d => $"{d.TotalDays:+0;-0} days"
    };

    public string Summary =>
        !Reachable ? "clock not readable"
        : $"{Mode}, {DriftText}, TZ {TimeZone ?? "unset"}";
}

public enum ClockOutcome
{
    /// <summary>Dry run: what would change.</summary>
    Planned,

    /// <summary>Written, and the camera reports the new settings.</summary>
    Applied,

    /// <summary>Written, accepted, and the camera still reports the old settings.</summary>
    Ignored,

    /// <summary>Nothing to do - already on the right server, in the right zone, and in step.</summary>
    AlreadyRight,

    /// <summary>Could not be attempted: no password, no ONVIF, no clock service.</summary>
    Skipped,

    /// <summary>
    /// This camera is known to discard clock writes, so none was attempted. Its drift is still
    /// read and reported - a read-only clock that has wandered is something an operator needs
    /// to know, even though the remedy is in the camera's own app.
    /// </summary>
    ReadOnly,

    Failed
}

public sealed record ClockReport(string Camera, string Name, ClockOutcome Outcome)
{
    public ClockReading Before { get; init; } = ClockReading.Unknown;
    public ClockReading After { get; init; } = ClockReading.Unknown;
    public List<string> Plan { get; init; } = [];
    public string? Problem { get; init; }
    public string? Advice { get; init; }
}

public sealed record ClockRequest
{
    /// <summary>Where to point the camera. Defaults to this host's address on the camera's VLAN.</summary>
    public string? NtpServer { get; init; }

    /// <summary>POSIX TZ string. Defaults to this host's own zone.</summary>
    public string? TimeZone { get; init; }

    /// <summary>
    /// Set the clock by hand and leave the camera in Manual, instead of handing it to NTP.
    ///
    /// For cameras whose NTP client is broken in a way that cannot be worked around from here.
    /// On this fleet that is the three HS/Hikvision units: seed them and they read correctly,
    /// switch them to NTP and they jump <b>exactly seven hours</b> - the offset of this zone -
    /// because that firmware treats the time the server hands it as local and then converts it
    /// to UTC a second time. A camera left in Manual drifts and has to be re-seeded, which is
    /// what re-running this command does for anything more than five seconds out.
    /// </summary>
    public bool Manual { get; init; }

    /// <summary>Force the daylight-saving flag rather than deriving it from the zone string.</summary>
    public bool? DaylightSavings { get; init; }

    /// <summary>Without this it is a dry run, which is the default because this changes cameras.</summary>
    public bool Apply { get; init; }
}

/// <summary>
/// Reads and sets camera clocks, which is the oldest unfixed problem on this fleet.
///
/// <para>Surveyed 2026-08-18: three cameras were years out - one by 3,130 days and two by over
/// 7,000 - and among the ones that were merely wrong, `.21` and `.22` sat <b>93 minutes apart</b>.
/// An incident recorded on both is unreconstructable, which makes the multi-angle review the whole
/// system exists for impossible. Two cameras were already set to NTP mode and still 74 seconds
/// out, so their sync was failing rather than switched off - they still report the factory
/// <c>CST+8</c>, i.e. they are pointed at a Chinese NTP pool that is slow or unreachable from
/// here.</para>
///
/// <para><b>OpenTrueView never trusts a camera clock and this does not change that.</b> Triggers are
/// stamped with our clock, deliberately, because a camera 3,130 days out would ask
/// <see cref="PreRollBuffer"/> for a moment it has never held. What camera time governs is the
/// camera's own OSD burn-in, its event timestamps, and any footage anyone ever pulls off the
/// device directly - and it is what makes two angles of one incident line up.</para>
///
/// <para><b>The server is probed before any camera is pointed at it.</b> Pointing fourteen
/// cameras at an NTP server that does not answer is exactly the failure this fleet is already
/// in - two of them have been in NTP mode and 74 seconds out since before this project started.
/// A camera cannot tell you that its time source is unreachable; it just quietly stays wrong.</para>
/// </summary>
public static class CameraClock
{
    // ---------------------------------------------------------------- reading

    /// <summary>
    /// ONVIF requires <c>GetSystemDateAndTime</c> to work without credentials, so a clock can be
    /// read from a camera whose password is lost or wrong. Worth keeping: the cameras most likely
    /// to be years out are the ones nobody has logged into.
    /// </summary>
    public static async Task<ClockReading> ReadAsync(
        string deviceUrl, string? user = null, string? pass = null, CancellationToken ct = default)
    {
        XElement body;

        try
        {
            body = await Soap.CallAsync(deviceUrl, new XElement(Soap.Tds + "GetSystemDateAndTime"),
                user, pass, "http://www.onvif.org/ver10/device/wsdl/GetSystemDateAndTime", ct);
        }
        catch
        {
            return ClockReading.Unknown;
        }

        var sdt = body.Descendants(Soap.Tds + "SystemDateAndTime").FirstOrDefault()
               ?? body.Descendants().FirstOrDefault(e => e.Name.LocalName == "SystemDateAndTime");

        if (sdt is null) return ClockReading.Unknown;

        var mode = Child(sdt, "DateTimeType") ?? "unknown";
        var dst = string.Equals(Child(sdt, "DaylightSavings"), "true", StringComparison.OrdinalIgnoreCase);
        var tz = sdt.Descendants().FirstOrDefault(e => e.Name.LocalName == "TZ")?.Value;

        var utc = ParseUtc(sdt);

        // Read against our clock at the moment of the reply. A round trip on this VLAN is
        // milliseconds and the drifts that matter here are minutes to decades, so no attempt is
        // made to correct for it - claiming millisecond precision on a 3,130-day error would be
        // its own kind of dishonesty.
        var drift = utc is { } u ? u - DateTimeOffset.UtcNow : (TimeSpan?)null;

        var ntp = user is null ? null : await ReadNtpServerAsync(deviceUrl, user, pass, ct);

        return new ClockReading(utc, drift, mode, tz, dst, ntp) { CameraLocal = ParseLocal(sdt) };
    }

    private static DateTimeOffset? ParseLocal(XElement sdt) =>
        sdt.Descendants().FirstOrDefault(e => e.Name.LocalName == "LocalDateTime") is { } local
            ? ParseStamp(local) : null;

    private static string? Child(XElement parent, string name) =>
        parent.Descendants().FirstOrDefault(e => e.Name.LocalName == name)?.Value;

    private static DateTimeOffset? ParseUtc(XElement sdt) =>
        sdt.Descendants().FirstOrDefault(e => e.Name.LocalName == "UTCDateTime") is { } utc
            ? ParseStamp(utc) : null;

    private static DateTimeOffset? ParseStamp(XElement utc)
    {
        var date = utc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Date");
        var time = utc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Time");
        if (date is null || time is null) return null;

        int? N(XElement? p, string n) =>
            p?.Descendants().FirstOrDefault(e => e.Name.LocalName == n) is { } e
            && int.TryParse(e.Value, out var v) ? v : null;

        if (N(date, "Year") is not { } y || N(date, "Month") is not { } mo || N(date, "Day") is not { } d)
            return null;

        try
        {
            return new DateTimeOffset(y, mo, d,
                N(time, "Hour") ?? 0, N(time, "Minute") ?? 0, N(time, "Second") ?? 0, TimeSpan.Zero);
        }
        catch
        {
            // A camera reporting month 0 or day 32 is not a parse failure worth throwing over.
            return null;
        }
    }

    private static async Task<string?> ReadNtpServerAsync(
        string deviceUrl, string user, string? pass, CancellationToken ct)
    {
        try
        {
            var body = await Soap.CallAsync(deviceUrl, new XElement(Soap.Tds + "GetNTP"),
                user, pass, "http://www.onvif.org/ver10/device/wsdl/GetNTP", ct);

            var info = body.Descendants().FirstOrDefault(e => e.Name.LocalName == "NTPInformation");
            if (info is null) return null;

            var address = info.Descendants()
                .FirstOrDefault(e => e.Name.LocalName is "IPv4Address" or "IPv6Address" or "DNSname")?.Value;

            var fromDhcp = string.Equals(Child(info, "FromDHCP"), "true", StringComparison.OrdinalIgnoreCase);
            return address is { Length: > 0 } ? (fromDhcp ? $"{address} (DHCP)" : address)
                 : fromDhcp ? "from DHCP" : null;
        }
        catch
        {
            return null;   // plenty of firmware does not implement GetNTP; it is not a failure
        }
    }

    // ---------------------------------------------------------------- writing

    public static async Task<ClockReport> ApplyAsync(
        OpenTrueViewConfig config, CameraConfig cam, ClockRequest request, CancellationToken ct = default)
    {
        var deviceUrl = cam.DeviceServiceUrl is { Length: > 0 } stored
            ? stored
            : await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, ct);

        var before = await ReadAsync(deviceUrl, cam.Username, cam.Password.Reveal(), ct);

        if (!before.Reachable)
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.Skipped)
            {
                Problem = "the camera did not report a clock",
                Advice = "check ONVIF is reachable - 'config check' says whether it is"
            };

        var server = request.NtpServer ?? LocalAddressFacing(cam.Host) ?? "";
        var zone = request.TimeZone ?? PosixTimeZone(TimeZoneInfo.Local);

        var wantDst = request.DaylightSavings ?? DaylightFlagFor(zone);
        var plan = new List<string>();

        // Nothing to try on a camera that has been shown to discard clock writes. Reporting the
        // drift is still worth doing - a read-only clock that has wandered is something an
        // operator has to fix in the camera's own app, and silence would not tell them.
        if (cam.ClockReadOnly == true)
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.ReadOnly)
            {
                Before = before,
                After = before,
                Problem = before.Aligned ? null : $"{before.DriftText} out, and its clock cannot be set over ONVIF",
                Advice = before.Aligned ? null : "set it in the camera's own app"
            };

        // Pinned on the camera once its NTP client has been caught setting the clock wrong.
        var manual = request.Manual || cam.ClockManual == true;
        var wantMode = manual ? "Manual" : "NTP";

        if (!string.Equals(before.Mode, wantMode, StringComparison.OrdinalIgnoreCase))
            plan.Add($"time source {before.Mode} -> {wantMode}");

        if (!manual && server is { Length: > 0 }
            && !string.Equals(before.NtpServer, server, StringComparison.OrdinalIgnoreCase))
            plan.Add($"NTP server {before.NtpServer ?? "unset"} -> {server}");

        if (manual && !before.Aligned)
            plan.Add($"set the clock by hand: {before.DriftText} out");

        if (!SameZone(before.TimeZone, zone))
            plan.Add($"timezone {before.TimeZone ?? "unset"} -> {zone}");

        // Only worth planning when the zone carries no rules of its own. When it does, cameras
        // report this flag as "is daylight saving in force right now" rather than as the setting
        // they were given, so comparing it to what we sent would show a change on every run and
        // re-push a setting that is not wrong. Same trap as comparing the zone as text.
        if (!zone.Contains(',') && before.DaylightSavings != wantDst)
            plan.Add($"daylight-saving flag {Yes(before.DaylightSavings)} -> {Yes(wantDst)}");

        if (plan.Count == 0 && before.Aligned)
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.AlreadyRight)
                { Before = before, After = before };

        // Configured correctly and still wrong. Doing nothing here is the wrong answer twice
        // over: it is the state two cameras on this fleet have been stuck in for years, and it
        // is the state a camera lands in when a write is accepted and quietly not acted on. So
        // an apply re-sends, which is the only remedy available from this end.
        if (plan.Count == 0)
        {
            if (!request.Apply)
                return new ClockReport(cam.Id, cam.Name, ClockOutcome.Planned)
                {
                    Before = before,
                    After = before,
                    Problem = $"already pointed at {server} and still {before.DriftText} out - " +
                              "the setting is right and the sync is not"
                };

            plan.Add($"re-sending: configured correctly and still {before.DriftText} out");
        }

        if (!request.Apply)
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.Planned) { Before = before, Plan = plan };

        if (cam.Password.Reveal() is not { } password)
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.Skipped)
            {
                Before = before,
                Plan = plan,
                Problem = "could not read the stored password",
                Advice = $"config passwd {cam.Id}"
            };

        try
        {
            // Server first, then the switch to NTP. The other order asks a camera to start
            // synchronising against whatever it was last told, which on this fleet is a factory
            // pool in China - and two cameras have been failing at exactly that for years.
            if (!manual && server is { Length: > 0 })
                await Retry(() => SetNtpAsync(deviceUrl, cam.Username, password, server, ct), ct);

            // Seed the clock by hand before handing it to NTP, whenever it is badly out. An NTP
            // client that will not step a large offset is the classic way a camera sits years
            // wrong while reporting NTP mode, and this fleet has three cameras stuck exactly 7
            // hours out that will not close it on their own. Setting the time is what a person
            // would do in the camera's own web UI first, and it costs one extra call.
            if (manual || !before.Aligned)
                await Retry(() => SeedClockAsync(deviceUrl, cam.Username, password, zone, wantDst, ct), ct);

            if (!manual)
                await Retry(() => SetDateTimeAsync(deviceUrl, cam.Username, password, zone, wantDst, ct), ct);
        }
        catch (Exception ex)
        {
            return new ClockReport(cam.Id, cam.Name, ClockOutcome.Failed)
            {
                Before = before, Plan = plan, Problem = ex.Message
            };
        }

        var after = await ReadAsync(deviceUrl, cam.Username, password, ct);

        // A seeded camera is judged on its clock, because that is the only thing the seed was
        // for. One handed to NTP is judged on its settings, because its clock will not be right
        // for minutes yet - and saying so is the tool's job rather than pretending otherwise.
        var took = manual
            ? string.Equals(after.Mode, "Manual", StringComparison.OrdinalIgnoreCase) && after.Aligned
            : string.Equals(after.Mode, "NTP", StringComparison.OrdinalIgnoreCase)
                && (server.Length == 0 || string.Equals(after.NtpServer, server, StringComparison.OrdinalIgnoreCase)
                    || after.NtpServer is null)   // firmware without GetNTP cannot confirm either way
                && (SameZone(after.TimeZone, zone) || after.TimeZone is null);

        // Did handing it to NTP make it worse? On the HS/Hikvision units here it does, by exactly
        // the offset of this zone: that firmware treats the time the server gives it as local and
        // converts it to UTC a second time. Seeded, they read correctly; switched to NTP, they
        // jump seven hours. So the tool tries NTP, measures, and puts the camera back if the
        // measurement says so - which is the same shape as every other decision on this fleet.
        if (!manual && after.Drift is { } now && before.Drift is { } was
            && now.Duration() > was.Duration() + TimeSpan.FromMinutes(1))
        {
            try
            {
                await Retry(() => SeedClockAsync(deviceUrl, cam.Username, password, zone, wantDst, ct), ct);
                after = await ReadAsync(deviceUrl, cam.Username, password, ct);

                return new ClockReport(cam.Id, cam.Name, ClockOutcome.Applied)
                {
                    Before = before,
                    Plan = plan,
                    After = after,
                    Advice = $"its own NTP client moved the clock {now.Subtract(was).TotalHours:+0.0;-0.0} h " +
                             "the wrong way, so it is set by hand and left in Manual. " +
                             $"Pin it: config set {cam.Id} clockManual true"
                };
            }
            catch
            {
                // Falling back failed as well; report what the NTP switch did rather than hiding it.
            }
        }

        // A write that changed nothing at all - not the mode, not the zone, not even the clock -
        // is a camera whose time cannot be set from here, and saying that once is worth more than
        // reporting the same failed write for ever.
        var movedNothing = !took
            && after.Drift is { } moved && before.Drift is { } started
            && (moved - started).Duration() < TimeSpan.FromSeconds(2);

        return new ClockReport(cam.Id, cam.Name, took ? ClockOutcome.Applied : ClockOutcome.Ignored)
        {
            Before = before,
            Plan = plan,
            After = after,
            Advice = took && !after.Aligned
                ? "the settings took; the clock has not caught up yet. Re-run 'config time' in " +
                  "a few minutes - the drift closing is the only proof that matters"
                : movedNothing
                    ? "its clock did not move either, so it cannot be set from here. " +
                      $"Pin it: config set {cam.Id} clockReadOnly true"
                    : null,
            Problem = took ? null : "the camera accepted the write and reports the old settings"
        };
    }

    /// <summary>
    /// Whether to tell the camera daylight saving is in force - and the answer is no whenever the
    /// zone string carries its own transition rules, which is measured rather than reasoned.
    ///
    /// Sending true alongside a rule-bearing TZ is what "is it summer time right now" plainly
    /// suggests, and it moved cam-30 from 83 seconds out to <b>exactly 60 minutes out</b>: the
    /// firmware applies the rule and then adds the flag on top of it. The readback called it a
    /// success both before and after, which is the same shape as every other lie this fleet
    /// tells - ONVIF is a statement of intent and only the measurement settles it.
    /// </summary>
    private static bool DaylightFlagFor(string zone) =>
        !zone.Contains(',') && TimeZoneInfo.Local.IsDaylightSavingTime(DateTime.Now);

    private static string Yes(bool b) => b ? "on" : "off";

    private static Task SetNtpAsync(
        string deviceUrl, string user, string pass, string server, CancellationToken ct)
    {
        var manual = IPAddress.TryParse(server, out var ip)
            ? new XElement(Soap.Tds + "NTPManual",
                new XElement(Soap.Tt + "Type", ip.AddressFamily == AddressFamily.InterNetworkV6 ? "IPv6" : "IPv4"),
                new XElement(Soap.Tt + (ip.AddressFamily == AddressFamily.InterNetworkV6
                    ? "IPv6Address" : "IPv4Address"), server))
            : new XElement(Soap.Tds + "NTPManual",
                new XElement(Soap.Tt + "Type", "DNS"),
                new XElement(Soap.Tt + "DNSname", server));

        return Soap.CallAsync(deviceUrl,
            new XElement(Soap.Tds + "SetNTP",
                new XElement(Soap.Tds + "FromDHCP", "false"),
                manual),
            user, pass, "http://www.onvif.org/ver10/device/wsdl/SetNTP", ct);
    }

    /// <summary>
    /// Switches the camera to NTP and sets its zone. <c>UTCDateTime</c> is deliberately omitted:
    /// the ONVIF schema forbids it when the type is NTP, and sending it is how a camera ends up
    /// pinned to the moment the command was run.
    ///
    /// <para>The <paramref name="dst"/> flag is the trap here. ONVIF describes it as whether
    /// daylight saving is in effect, and a POSIX TZ string with transition rules in it already
    /// says that - so a camera that honours both applies the hour twice. Measured on cam-30, and
    /// the readback called it a success both times. See the caller for the numbers.</para>
    /// </summary>
    /// <summary>
    /// One retry on a dropped connection. cam-45 closes the socket on roughly one device-service
    /// call in three - the same unit that accepts encoder settings and never applies them, and
    /// that the trigger audit caught advertising motion it never reports. Treating that as a
    /// failure would report a camera as unfixable when it merely needs asking twice.
    /// </summary>
    private static async Task Retry(Func<Task> call, CancellationToken ct)
    {
        try
        {
            await call();
        }
        catch (HttpRequestException)
        {
            await Task.Delay(500, ct);
            await call();
        }
    }

    /// <summary>
    /// Writes the current UTC straight onto the camera, in Manual mode. Only ever a prelude to
    /// switching it back to NTP - a camera left in Manual is a camera that will be wrong again by
    /// next year - but it is the only way to close an offset the camera's own client will not.
    /// </summary>
    private static Task SeedClockAsync(
        string deviceUrl, string user, string pass, string zone, bool dst, CancellationToken ct)
    {
        var now = DateTime.UtcNow;

        return Soap.CallAsync(deviceUrl,
            new XElement(Soap.Tds + "SetSystemDateAndTime",
                new XElement(Soap.Tds + "DateTimeType", "Manual"),
                new XElement(Soap.Tds + "DaylightSavings", dst ? "true" : "false"),
                new XElement(Soap.Tds + "TimeZone", new XElement(Soap.Tt + "TZ", zone)),
                new XElement(Soap.Tds + "UTCDateTime",
                    new XElement(Soap.Tt + "Time",
                        new XElement(Soap.Tt + "Hour", now.Hour),
                        new XElement(Soap.Tt + "Minute", now.Minute),
                        new XElement(Soap.Tt + "Second", now.Second)),
                    new XElement(Soap.Tt + "Date",
                        new XElement(Soap.Tt + "Year", now.Year),
                        new XElement(Soap.Tt + "Month", now.Month),
                        new XElement(Soap.Tt + "Day", now.Day)))),
            user, pass, "http://www.onvif.org/ver10/device/wsdl/SetSystemDateAndTime", ct);
    }

    private static Task SetDateTimeAsync(
        string deviceUrl, string user, string pass, string zone, bool dst, CancellationToken ct) =>
        Soap.CallAsync(deviceUrl,
            new XElement(Soap.Tds + "SetSystemDateAndTime",
                new XElement(Soap.Tds + "DateTimeType", "NTP"),
                new XElement(Soap.Tds + "DaylightSavings", dst ? "true" : "false"),
                new XElement(Soap.Tds + "TimeZone", new XElement(Soap.Tt + "TZ", zone))),
            user, pass, "http://www.onvif.org/ver10/device/wsdl/SetSystemDateAndTime", ct);

    // ---------------------------------------------------------------- the server end

    /// <summary>
    /// Asks an NTP server for the time, over SNTP, in about forty lines and with no dependency.
    ///
    /// This exists because the fleet already contains the failure it detects: two cameras have
    /// been set to NTP and 74 seconds out for as long as anyone has looked. A camera cannot tell
    /// you that its time source is unreachable - it stays wrong and says nothing - so the server
    /// has to be checked from here before fourteen cameras are pointed at it.
    /// </summary>
    public static async Task<TimeSpan?> ProbeNtpAsync(
        string host, int timeoutMs = 2000, CancellationToken ct = default)
    {
        try
        {
            using var udp = new UdpClient();
            udp.Client.ReceiveTimeout = timeoutMs;

            var request = new byte[48];
            request[0] = 0x1B;   // leap 0, version 3, mode 3 (client)

            await udp.SendAsync(request, request.Length, host, 123);

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeoutMs);

            var reply = await udp.ReceiveAsync(cts.Token);
            if (reply.Buffer.Length < 48) return null;

            // Transmit timestamp: seconds since 1900 in the first four bytes, big-endian, then a
            // 32-bit fraction. Only the seconds are useful at the scale this fleet is wrong by.
            var seconds = ((uint)reply.Buffer[40] << 24) | ((uint)reply.Buffer[41] << 16)
                        | ((uint)reply.Buffer[42] << 8) | reply.Buffer[43];

            var fraction = ((uint)reply.Buffer[44] << 24) | ((uint)reply.Buffer[45] << 16)
                         | ((uint)reply.Buffer[46] << 8) | reply.Buffer[47];

            if (seconds == 0) return null;

            var served = new DateTimeOffset(1900, 1, 1, 0, 0, 0, TimeSpan.Zero)
                .AddSeconds(seconds)
                .AddMilliseconds(fraction * 1000.0 / uint.MaxValue);

            return served - DateTimeOffset.UtcNow;
        }
        catch
        {
            return null;   // no answer, blocked, or not a time server
        }
    }

    /// <summary>
    /// This host's own address on the camera's network, found by asking the routing table which
    /// interface would be used. No packet is sent - a connected UDP socket only binds locally.
    ///
    /// Better than a configured value: the whole point is that the cameras are on an isolated
    /// VLAN, so the address they must be given is whichever one of ours faces them.
    /// </summary>
    public static string? LocalAddressFacing(string host)
    {
        try
        {
            using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            probe.Connect(host, 123);
            return (probe.LocalEndPoint as IPEndPoint)?.Address.ToString();
        }
        catch
        {
            return null;
        }
    }


    // ---------------------------------------------------------------- comparing zones

    /// <summary>
    /// Whether two POSIX TZ strings mean the same thing, which is not the same as whether they
    /// read the same.
    ///
    /// <para>Every camera on this fleet re-renders what it is given. Send <c>PST8PDT,M3.2.0/2,
    /// M11.1.0/2</c> to a Hikvision and read it back as <c>PST+8:00:00PDT07:00:00,M3.2.0/02:00:00,
    /// M11.1.0/02:00:00</c> - the same zone, spelled out. Compared as text that is a camera that
    /// ignored the write, so the tool would report four cameras as accepted-but-ignored for ever
    /// and re-push the same setting on every run, which is exactly the noise that makes a real
    /// ignored write invisible.</para>
    ///
    /// <para>It is the same lesson the trigger topics taught: a string assembled for a person to
    /// read must never be the string a machine matches on.</para>
    /// </summary>
    public static bool SameZone(string? a, string? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return ParseZone(a) is { } x && ParseZone(b) is { } y && x == y;
    }

    private sealed record ParsedZone(int StdSeconds, int? DstSeconds, string? Rules);

    /// <summary>
    /// Enough of the POSIX TZ grammar to compare two of them: <c>std offset [dst [offset]]
    /// [,start[/time],end[/time]]</c>. Names are dropped deliberately - they are a label for a
    /// person and cameras rewrite them freely - and the offsets and transition rules are what
    /// actually decide what a clock reads.
    /// </summary>
    private static ParsedZone? ParseZone(string zone)
    {
        var comma = zone.IndexOf(',');
        var head = comma < 0 ? zone : zone[..comma];
        var rules = comma < 0 ? null : Normalise(zone[(comma + 1)..]);

        var offsets = new List<int>();
        var i = 0;

        while (i < head.Length)
        {
            // A name: letters, or anything inside angle brackets.
            if (head[i] == '<')
            {
                var close = head.IndexOf('>', i);
                if (close < 0) return null;
                i = close + 1;
                continue;
            }

            if (char.IsLetter(head[i])) { i++; continue; }

            var start = i;
            if (head[i] is '+' or '-') i++;
            while (i < head.Length && (char.IsDigit(head[i]) || head[i] == ':')) i++;
            if (i == start) return null;

            if (OffsetSeconds(head[start..i]) is not { } seconds) return null;
            offsets.Add(seconds);
        }

        if (offsets.Count == 0) return null;

        // POSIX lets the summer offset be left out, in which case it is one hour less than the
        // winter one. Cameras spell it out; we do not. Filling it in on both sides is what makes
        // "PST8PDT,rules" and "PST+8:00:00PDT07:00:00,rules" compare equal, which they are.
        var summer = offsets.Count > 1 ? offsets[1]
                   : rules is not null ? offsets[0] - 3600
                   : (int?)null;

        return new ParsedZone(offsets[0], summer, rules);
    }

    private static int? OffsetSeconds(string text)
    {
        var sign = text.StartsWith('-') ? -1 : 1;
        var digits = text.TrimStart('+', '-').Split(':');

        if (digits.Length == 0 || !int.TryParse(digits[0], out var hours)) return null;

        var minutes = digits.Length > 1 && int.TryParse(digits[1], out var m) ? m : 0;
        var seconds = digits.Length > 2 && int.TryParse(digits[2], out var s) ? s : 0;

        return sign * (hours * 3600 + minutes * 60 + seconds);
    }

    /// <summary>
    /// Transition rules, with the times reduced to seconds so <c>/2</c> and <c>/02:00:00</c> stop
    /// being different rules. A missing time means 02:00 in POSIX, which is what every zone this
    /// will meet uses anyway.
    /// </summary>
    private static string Normalise(string rules) =>
        string.Join(",", rules.Split(',').Select(rule =>
        {
            var slash = rule.IndexOf('/');
            var when = slash < 0 ? 2 * 3600 : OffsetSeconds(rule[(slash + 1)..]) ?? 2 * 3600;
            return $"{(slash < 0 ? rule : rule[..slash])}@{when}";
        }));

    // ---------------------------------------------------------------- timezones

    /// <summary>
    /// Windows time zones as the POSIX TZ string ONVIF asks for, which is the format every camera
    /// on this fleet already answers in - <c>CST-8</c>, <c>GMT-08:00PDT</c> and so on.
    ///
    /// <para>Two things about POSIX TZ that are easy to get backwards, and both would land the
    /// fleet sixteen hours out rather than eight. The offset is <b>west-positive</b>, the opposite
    /// sign to the UTC offset everyone else writes, so Pacific is <c>PST8</c> and not
    /// <c>PST-8</c>. And the second offset after the DST name is the <i>standard</i> form of that
    /// zone's summer offset, so it is one less rather than one more.</para>
    ///
    /// <para>The abbreviations are cosmetic - a camera displays them and nothing parses them - but
    /// this fleet's firmware is old enough that the modern numeric form (<c>&lt;-08&gt;8</c>) is
    /// not worth risking, so well-known zones get their real letters and anything else gets
    /// STD/DST.</para>
    /// </summary>
    public static string PosixTimeZone(TimeZoneInfo tz)
    {
        var (std, dst) = Abbreviations(tz.Id);
        var standard = Offset(-tz.BaseUtcOffset);

        if (!tz.SupportsDaylightSavingTime) return $"{std}{standard}";
        if (Transitions(tz, DateTime.UtcNow.Year) is not { } seasons) return $"{std}{standard}";

        // POSIX defaults the summer offset to one hour less than the winter one, which is what
        // every zone this is likely to meet actually does, so it is left out in that case. The
        // explicit form is legal and this fleet's own strings use it - but "PST8PDT" is the
        // spelling that fifteen-year-old firmware has certainly seen before, and "PST8PDT7" is
        // not.
        var explicitSummer = seasons.Delta == TimeSpan.FromHours(1)
            ? ""
            : Offset(-(tz.BaseUtcOffset + seasons.Delta));

        return $"{std}{standard}{dst}{explicitSummer},{seasons.Start},{seasons.End}";

        static string Offset(TimeSpan o) =>
            o.Minutes == 0 ? $"{(int)o.TotalHours}" : $"{(int)o.TotalHours}:{Math.Abs(o.Minutes):00}";
    }

    /// <summary>
    /// When a zone changes over, found by <b>watching the zone</b> rather than by reading how
    /// .NET happens to have represented its rules.
    ///
    /// <para>This used to take <c>AdjustmentRule.DaylightTransitionStart</c> and copy its month,
    /// week and day straight into the POSIX string, which works on Windows because the registry
    /// stores floating rules - "the second Sunday in March". It does not work on Linux: .NET
    /// builds its rules from the tz database, which lists <b>concrete dates per year</b>, so
    /// <c>IsFixedDateRule</c> is true and the guard above dropped the whole rule. Every camera on
    /// a Linux NVR would have been sent a bare <c>PST8</c>.</para>
    ///
    /// <para><b>That is not the cosmetic half.</b> A zone with no DST rule holds standard time all
    /// year, so from March to November every camera's own clock and its burnt-in overlay would sit
    /// an hour behind the property - on a fleet where twelve of fourteen already read an hour out
    /// for an unrelated firmware reason, and where reconciling those two numbers took a whole
    /// feature.</para>
    ///
    /// <para>Observing costs 365 offset lookups and two short binary searches, once, when a TZ
    /// string is written. It has no platform branch in it, which is the point: one implementation
    /// that both platforms are checked against, rather than a Windows path and a Linux path that
    /// can disagree about what a camera should be told.</para>
    /// </summary>
    private static (string Start, string End, TimeSpan Delta)? Transitions(TimeZoneInfo tz, int year)
    {
        var from = new DateTimeOffset(year, 1, 1, 0, 0, 0, TimeSpan.Zero);
        var until = from.AddYears(1);

        var flips = new List<DateTimeOffset>();
        var was = tz.IsDaylightSavingTime(from);

        for (var day = from.AddDays(1); day < until; day = day.AddDays(1))
        {
            if (tz.IsDaylightSavingTime(day) == was) continue;

            // Narrow the day down to the minute. The absolute-instant overload is used
            // throughout, so the ambiguous hour when the clocks go back is not ambiguous here.
            var before = day.AddDays(-1);
            var after = day;

            while (after - before > TimeSpan.FromMinutes(1))
            {
                var mid = before + (after - before) / 2;
                if (tz.IsDaylightSavingTime(mid) == was) before = mid; else after = mid;
            }

            flips.Add(after);
            was = !was;
        }

        // No DST this year, or something stranger than two changeovers - a zone that abolished
        // summer time mid-year, say. Neither is worth guessing at: the caller falls back to the
        // bare standard offset, which is at least true for part of the year and honest about
        // having no rule.
        if (flips.Count != 2) return null;

        // Southern-hemisphere zones change over in the other order within a calendar year, so
        // which is which is decided by what the clocks did rather than by position.
        var summerStartsFirst = tz.IsDaylightSavingTime(flips[0]);
        var start = summerStartsFirst ? flips[0] : flips[1];
        var end = summerStartsFirst ? flips[1] : flips[0];

        return (Rule(tz, start), Rule(tz, end), tz.GetUtcOffset(start) - tz.BaseUtcOffset);

        static string Rule(TimeZoneInfo tz, DateTimeOffset at)
        {
            // POSIX states a transition in the local time in force *just before* it - standard
            // time in spring and daylight time in autumn, which is 02:00 both times under the US
            // rules and is why they read M3.2.0/2 and M11.1.0/2.
            var local = at.UtcDateTime + tz.GetUtcOffset(at.AddMinutes(-1));

            // Which occurrence of that weekday it is. POSIX week 5 means "the last one in the
            // month" rather than a fifth week, which is how Europe's last-Sunday rules are said.
            var week = (local.Day - 1) / 7 + 1;
            if (local.Day + 7 > DateTime.DaysInMonth(local.Year, local.Month)) week = 5;

            return $"M{local.Month}.{week}.{(int)local.DayOfWeek}/{local.Hour}";
        }
    }

    /// <summary>
    /// The letters a camera puts on its own picture, per zone.
    ///
    /// <para><b>Keyed on both spellings of a zone id, because the two platforms use different
    /// ones.</b> <c>TimeZoneInfo.Local.Id</c> is <c>Pacific Standard Time</c> on Windows and
    /// <c>America/Los_Angeles</c> on Linux, and this table knew only the first - so on a Linux
    /// NVR every zone fell through to STD/DST and all fourteen cameras would have been sent
    /// <c>STD8DST,M3.2.0/2,M11.1.0/2</c>. The offsets and the transition rules would have been
    /// right, which is what makes it quiet: the clock would keep correct time and the burnt-in
    /// overlay would read STD.</para>
    ///
    /// <para>Cosmetic in the sense that nothing parses these letters - and this project spent a
    /// whole feature on what that overlay says, so cosmetic here is not the same as unimportant.
    /// Mapping through the framework is not an option either: <c>InvariantGlobalization</c> is on,
    /// which is what keeps a minimal container from needing ICU, and it takes the Windows-to-IANA
    /// conversion with it.</para>
    /// </summary>
    private static (string Std, string Dst) Abbreviations(string zoneId) => zoneId switch
    {
        "Pacific Standard Time" or "America/Los_Angeles" or "America/Vancouver" => ("PST", "PDT"),
        "Mountain Standard Time" or "America/Denver" or "America/Edmonton" => ("MST", "MDT"),
        "Central Standard Time" or "America/Chicago" or "America/Winnipeg" => ("CST", "CDT"),
        "Eastern Standard Time" or "America/New_York" or "America/Toronto" => ("EST", "EDT"),
        "Alaskan Standard Time" or "America/Anchorage" => ("AKST", "AKDT"),
        "Hawaiian Standard Time" or "Pacific/Honolulu" => ("HST", "HDT"),
        "GMT Standard Time" or "Europe/London" or "Europe/Dublin" => ("GMT", "BST"),
        "W. Europe Standard Time" or "Central Europe Standard Time"
            or "Romance Standard Time" or "Central European Standard Time"
            or "Europe/Berlin" or "Europe/Paris" or "Europe/Madrid" or "Europe/Rome"
            or "Europe/Amsterdam" or "Europe/Brussels" or "Europe/Vienna"
            or "Europe/Stockholm" or "Europe/Oslo" or "Europe/Copenhagen"
            or "Europe/Warsaw" or "Europe/Prague" or "Europe/Budapest" => ("CET", "CEST"),
        _ => ("STD", "DST")
    };
}

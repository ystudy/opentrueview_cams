namespace OpenTrueView.Probe;

public enum HealthState
{
    Ok,

    /// <summary>Worth saying, but the camera still records.</summary>
    Warn,

    /// <summary>This camera is not doing its job.</summary>
    Fail,

    /// <summary>Not applicable, or not asked for.</summary>
    Skipped
}

public sealed record HealthCheck(string Name, HealthState State, string Detail)
{
    /// <summary>What to do about it, when there is something to do.</summary>
    public string? Advice { get; init; }
}

public sealed record CameraHealthReport(string Camera, string Name, string Host, List<HealthCheck> Checks)
{
    /// <summary>The camera's MAC, when the config has one. Identity rather than address.</summary>
    public string? Mac { get; init; }

    public bool Healthy => Checks.All(c => c.State is not HealthState.Fail);
    public bool HasWarnings => Checks.Any(c => c.State is HealthState.Warn);

    /// <summary>
    /// The camera's own web interface. Carried here because most of the advice on this report ends
    /// in "change it in its own web UI" - six cameras will only take their encoder settings there,
    /// and the health page was telling people to go somewhere without saying where.
    ///
    /// <para>Built from the host by <see cref="CameraWeb"/> and never from a stored URL: one
    /// camera on this fleet hands out URIs with a working credential in them.</para>
    /// </summary>
    public string? WebUi => CameraWeb.UrlForHost(Host);
}

/// <summary>
/// Inspects a camera and reports what is actually true of it, rather than what the config says.
///
/// <para>Extracted so <c>config check</c> and the settings UI ask the same questions and get the
/// same answers. Two implementations of "is this camera healthy" would drift, and the one in the
/// UI would be the one people believed.</para>
///
/// <para><b>Everything here is measured over the wire.</b> That is the standing rule on this
/// fleet and it has been paid for three times - the codec, the dimensions, and the keyframe
/// interval were each reported correctly by ONVIF and contradicted by the bitstream. A health
/// page that reads back the camera's own claims would confidently show a 1s GOP on a camera
/// sending 4s, which is worse than showing nothing.</para>
/// </summary>
public static class CameraHealth
{
    /// <summary>
    /// How long the keyframe measurement watches for. Long enough for two keyframes at the
    /// slowest interval on this fleet (`.45` at ~4s), short enough that checking fourteen
    /// cameras is not a coffee break.
    /// </summary>
    public static readonly TimeSpan GopWindow = TimeSpan.FromSeconds(12);

    /// <param name="measureGop">
    /// Whether to open the stream and count keyframes. Off by default because it costs an RTSP
    /// session and twelve seconds per camera, and because it is the only check here that puts
    /// real load on a camera that is also recording.
    /// </param>
    public static async Task<CameraHealthReport> InspectAsync(
        OpenTrueViewConfig config, CameraConfig cam, bool measureGop = false, CancellationToken ct = default)
    {
        var checks = new List<HealthCheck>();
        var report = new CameraHealthReport(cam.Id, cam.Name, cam.Host, checks) { Mac = cam.Mac };

        var warnings = new List<string>();
        var pass = cam.Password.Reveal(warnings.Add);

        if (pass is null)
        {
            checks.Add(new HealthCheck("password", HealthState.Fail,
                warnings.FirstOrDefault() ?? "could not be read")
            {
                Advice = $"config passwd {cam.Id}"
            });

            return report;   // nothing else can be attempted without it
        }

        checks.Add(new HealthCheck("password", HealthState.Ok, cam.Password.Describe()));

        await CheckOnvifAsync(cam, pass, checks, ct);
        var wire = await CheckRtspAsync(cam, pass, checks, ct);

        checks.Add(cam.EventsUrl is null
            ? new HealthCheck("events", HealthState.Warn, "none advertised")
            {
                Advice = config.MotionSourcesFor(cam).Pixel
                    ? "pixel detection covers this camera instead"
                    : $"config set {cam.Id} motionMode pixel"
            }
            : new HealthCheck("events", HealthState.Ok, cam.EventsUrl));

        await CheckClockAsync(cam, pass, checks, ct);

        checks.Add(cam.View?.Uri is { Length: > 0 }
            ? new HealthCheck("substream", HealthState.Ok, cam.View.Summary)
            : new HealthCheck("substream", HealthState.Warn, "none")
            {
                Advice = "no continuous safety net and no pixel detection without one; try 'config rescan'"
            });

        if (measureGop && wire && cam.Record?.Uri is { Length: > 0 } uri)
            await CheckGopAsync(cam, uri, pass, checks, ct);
        else if (measureGop)
            checks.Add(new HealthCheck("keyframes", HealthState.Skipped, "the stream did not open"));

        return report;
    }

    /// <summary>
    /// How far this camera's clock is from ours, which is checked here because it is the one
    /// fault on this fleet that nothing else would ever surface.
    ///
    /// A camera years out streams perfectly, records perfectly, and passes every other check on
    /// this page. It only fails when someone tries to line its footage up against another
    /// camera's, months later, in the one situation where that matters. Three cameras here were
    /// between 3,130 and 7,748 days out and nothing in the system said a word about it.
    ///
    /// It is a warning rather than a failure: the recorder stamps triggers with our clock and
    /// never with the camera's, so nothing OpenTrueView writes is wrong because of this.
    /// </summary>
    private static async Task CheckClockAsync(
        CameraConfig cam, string pass, List<HealthCheck> checks, CancellationToken ct)
    {
        var url = cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host);
        var clock = await CameraClock.ReadAsync(url, cam.Username, pass, ct);

        // Every reading is worth keeping, because a reading is only ever about the moment it was
        // taken and footage outlives it by weeks. This is the most frequent reader of a camera
        // clock on the site - the health page calls it on every load - which makes it the one that
        // gives the history its resolution. ClockHistory coalesces the repeats.
        ClockHistory.Record(cam.Id, clock);

        if (!clock.Reachable)
        {
            checks.Add(new HealthCheck("clock", HealthState.Warn, "the camera did not report one"));
            return;
        }

        if (!clock.Aligned)
        {
            checks.Add(new HealthCheck("clock", HealthState.Warn,
                $"{clock.DriftText} out of step with this host ({clock.Mode})")
            {
                Advice = $"config time {cam.Id} --apply"
            });
            return;
        }

        // UTC being right is not the same as the picture being right, and a row that reported only
        // the first would call this whole fleet correct while twelve of fourteen overlays read an
        // hour behind. The firmware here applies a zone string that already carries the transition
        // rules *and* the ONVIF daylight-saving flag on top of it, so the face double-counts. It is
        // cosmetic against UTC - nothing OpenTrueView records is wrong because of it - but it is what
        // somebody reading a timestamp off the footage will believe.
        var face = clock.LocalDrift;

        if (face is { } f && f.Duration() > TimeSpan.FromMinutes(1))
            checks.Add(new HealthCheck("clock", HealthState.Ok,
                $"{clock.Mode}, {clock.DriftText} - but its own screen reads {f.TotalHours:+0.0;-0.0} h")
            {
                // Short on purpose. Twelve of the fourteen cameras here say this, and a sentence
                // repeated down a whole fleet check is a sentence nobody finishes reading.
                Advice = "recording and review are unaffected; the burnt-in overlay is not"
            });
        else
            checks.Add(new HealthCheck("clock", HealthState.Ok, $"{clock.Mode}, {clock.DriftText}"));
    }

    private static async Task CheckOnvifAsync(
        CameraConfig cam, string pass, List<HealthCheck> checks, CancellationToken ct)
    {
        try
        {
            var dev = new OnvifDevice(cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);
            var info = await dev.GetDeviceInformationAsync(ct);

            checks.Add(new HealthCheck("onvif", HealthState.Ok,
                $"{info.GetValueOrDefault("Manufacturer", "?")} {info.GetValueOrDefault("Model", "?")} " +
                $"fw {info.GetValueOrDefault("FirmwareVersion", "?")}"));
        }
        catch (Exception ex)
        {
            // Not a failure on its own: ONVIF is how a camera is configured, not how it records.
            // A camera whose ONVIF has fallen over still streams, and the recorder is built to
            // keep the safety net running when it does.
            checks.Add(new HealthCheck("onvif", HealthState.Warn, ex.Message.Trim())
            {
                Advice = "recording continues without it; camera-side motion events will not"
            });
        }
    }

    /// <returns>Whether the stream opened, so the caller knows if a GOP probe is worth trying.</returns>
    private static async Task<bool> CheckRtspAsync(
        CameraConfig cam, string pass, List<HealthCheck> checks, CancellationToken ct)
    {
        if (cam.Record?.Uri is not { Length: > 0 } uri)
        {
            checks.Add(new HealthCheck("rtsp", HealthState.Fail, "no record stream configured")
            {
                Advice = $"config rescan {cam.Id}"
            });
            return false;
        }

        try
        {
            using var client = new RtspClient(new Uri(uri), cam.Username, pass);
            await client.ConnectAsync(ct);

            var video = (await client.DescribeAsync(ct)).FirstOrDefault(m => m.IsVideo);

            // TEARDOWN, not just a closed socket. A Reolink replays sessions it still believes in
            // onto the next connection, and a health page that leaks one every refresh is how a
            // camera ends up sending several interleaved copies of itself to the recorder.
            await client.TeardownAsync(CancellationToken.None);

            if (video is null)
            {
                checks.Add(new HealthCheck("rtsp", HealthState.Fail, "no video media in the SDP"));
                return false;
            }

            var wire = video.Codec ?? "?";
            var declared = cam.Record.Codec ?? "?";

            if (Normalise(wire) == Normalise(declared))
            {
                checks.Add(new HealthCheck("rtsp", HealthState.Ok, $"SDP says {wire}"));
                return true;
            }

            // Media1 has no legal H265 value, so firmware reports an HEVC encoder as H264. Acting
            // on that routes HEVC into the H.264 depacketiser and produces clips that look fine
            // until something tries to decode them - months later, when they are needed.
            checks.Add(new HealthCheck("rtsp", HealthState.Fail,
                $"SDP says {wire}, config says {declared}")
            {
                Advice = $"config rescan {cam.Id} - recording this would produce clips that only fail on playback"
            });

            return true;
        }
        catch (Exception ex)
        {
            checks.Add(new HealthCheck("rtsp", HealthState.Fail, ex.Message.Trim()));
            return false;
        }
    }

    private static async Task CheckGopAsync(
        CameraConfig cam, string uri, string pass, List<HealthCheck> checks, CancellationToken ct)
    {
        try
        {
            var m = await GopProbe.MeasureAsync(new Uri(uri), cam.Username, pass, GopWindow, ct);

            if (!m.IsUsable)
            {
                checks.Add(new HealthCheck("keyframes", HealthState.Warn,
                    $"only {m.Keyframes} keyframe(s) in {GopWindow.TotalSeconds:0}s")
                {
                    Advice = "too few to measure - the interval may be longer than the window"
                });
                return;
            }

            var stored = cam.Record?.GopSeconds ?? 0;
            var detail = $"{m.AverageGop:0.00}s on the wire, {m.Fps:0.#} fps";

            // Reported before the plain overshoot warning, and deliberately: this is the more
            // dangerous finding and the more informative one. The config records what the camera
            // *accepted*; the camera is sending something else. `.45` does exactly this - reports
            // 1.0s over ONVIF, emits 4.00s - and a readback cannot tell that apart from success,
            // so the config would carry a 1s pre-roll assumption that is wrong by three seconds
            // with nothing looking broken.
            if (stored > 0 && Math.Abs(stored - m.AverageGop) > Math.Max(0.5, stored * 0.5))
            {
                checks.Add(new HealthCheck("keyframes", HealthState.Warn,
                    $"{detail} - the config says {stored:0.00}s")
                {
                    Advice = "this camera accepted a setting it never applied, so pre-roll will overshoot by up " +
                             $"to {m.MaxGop:0.0}s. It needs changing in its own web UI, or a reboot"
                });
                return;
            }

            // Pre-roll accuracy is bounded by the keyframe interval, because a clip cannot start
            // mid-GOP. Over ~1.5s the overshoot starts to matter; the whole 'set GOP to 1x frame
            // rate' exercise exists for this.
            if (m.AverageGop > 1.5)
            {
                checks.Add(new HealthCheck("keyframes", HealthState.Warn, detail)
                {
                    Advice = $"pre-roll will overshoot by up to {m.MaxGop:0.0}s - " +
                             $"config tune {cam.Id} --gop auto --apply --verify"
                });
                return;
            }

            checks.Add(new HealthCheck("keyframes", HealthState.Ok, detail));
        }
        catch (Exception ex)
        {
            checks.Add(new HealthCheck("keyframes", HealthState.Warn, ex.Message.Trim()));
        }
    }

    private static string Normalise(string codec) =>
        codec.Replace("HEVC", "H265", StringComparison.OrdinalIgnoreCase)
             .Replace(".", "").Replace("-", "").ToUpperInvariant();
}

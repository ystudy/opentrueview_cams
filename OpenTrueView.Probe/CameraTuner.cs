namespace OpenTrueView.Probe;

public sealed record TuneRequest
{
    /// <summary>Target the substream rather than the main stream.</summary>
    public bool Substream { get; init; }

    public int? Fps { get; init; }

    /// <summary>Keyframe interval in frames. Ignored when <see cref="GopAuto"/> is set.</summary>
    public int? Gop { get; init; }

    /// <summary>Resolve the keyframe interval to 1x this camera's frame rate.</summary>
    public bool GopAuto { get; init; }

    public int? Bitrate { get; init; }

    /// <summary>Without this it is a dry run, which is the default because this changes cameras.</summary>
    public bool Apply { get; init; }

    /// <summary>Open the stream afterwards and measure what it is really sending.</summary>
    public bool Verify { get; init; }

    public bool Empty => !GopAuto && Gop is null && Fps is null && Bitrate is null;
}

public enum TuneOutcome
{
    /// <summary>Dry run: what would change.</summary>
    Planned,

    /// <summary>Written, and the camera is doing it.</summary>
    Applied,

    /// <summary>The camera accepted the request and did not apply it.</summary>
    Ignored,

    /// <summary>Could not be attempted - no encoder token, no password, no such stream.</summary>
    Skipped,

    Failed
}

public sealed record TuneReport(string Camera, string Name, TuneOutcome Outcome)
{
    /// <summary>The profile as it was.</summary>
    public string? Before { get; init; }

    /// <summary>What the camera reports after the write.</summary>
    public string? After { get; init; }

    /// <summary>Human-readable description of each change, for a dry run.</summary>
    public List<string> Plan { get; init; } = [];

    /// <summary>What the stream was actually observed doing, when verification ran.</summary>
    public string? Wire { get; init; }

    public string? Problem { get; init; }
    public string? Advice { get; init; }
}

/// <summary>
/// Writes frame rate, keyframe interval and bitrate to a camera, and then finds out whether it
/// did what it was told.
///
/// <para><b>Why this is not a setting in <c>opentrueview.json</c>.</b> Frame rate and keyframe
/// interval are camera settings, not recorder settings, and the no-transcode rule forces that:
/// without decoding there is no way to drop frames from an H.264 or H.265 stream, because every
/// non-keyframe is a delta from its predecessor. So there is nothing for the recorder to do with
/// a frame-rate preference except pass it to the camera.</para>
///
/// <para><b>Three layers of not believing the camera</b>, each of which was paid for on this
/// fleet:</para>
/// <list type="number">
/// <item>The SOAP call can fault. Obvious, and the least common.</item>
/// <item>It can succeed and the camera can report the old value. All four Reolinks do this -
///       their encoder configuration is effectively read-only. Counting that as success would
///       leave the config claiming a keyframe interval the camera never took.</item>
/// <item>It can succeed, report the <i>new</i> value, and keep sending the old one. `.45` does
///       exactly this: reports 1.0s, emits 4.0s. A readback cannot tell this apart from success,
///       which is why <see cref="TuneRequest.Verify"/> exists and why it opens the stream.</item>
/// </list>
///
/// <para>Whatever happens, the config is updated to what the camera <i>reports</i>, so it stays an
/// account of the fleet rather than of our intentions.</para>
/// </summary>
public static class CameraTuner
{
    /// <summary>
    /// How long verification watches the stream. Long enough for several keyframes at the
    /// intervals this fleet runs, which is what makes an average meaningful.
    /// </summary>
    public static readonly TimeSpan VerifyWindow = TimeSpan.FromSeconds(20);

    /// <summary>How far from the requested interval counts as "not doing it".</summary>
    private const double WireTolerance = 0.15;

    /// <summary>
    /// Plans or applies one camera's encoder settings. Mutates <paramref name="config"/> with the
    /// profile the camera reports afterwards; does not save.
    /// </summary>
    public static async Task<TuneReport> ApplyAsync(
        OpenTrueViewConfig config, CameraConfig cam, TuneRequest request, CancellationToken ct = default)
    {
        var profile = request.Substream ? cam.View : cam.Record;

        if (profile is null)
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Skipped)
            {
                Problem = $"no {(request.Substream ? "sub" : "main")} stream configured"
            };

        if (profile.EncoderToken is null)
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Skipped)
            {
                Before = profile.Summary,
                Problem = "no encoder token stored",
                Advice = $"config rescan {cam.Id}"
            };

        // 'auto' resolves per camera, because the whole point is one second of *that* camera's
        // frames, and this fleet runs anywhere from 4 to 20 fps.
        var effectiveFps = request.Fps ?? (int)Math.Round(profile.Fps);
        var effectiveGop = request.GopAuto ? Math.Max(1, effectiveFps) : request.Gop;

        var plan = new List<string>();
        if (effectiveGop is { } g && g != profile.GovLength)
            plan.Add($"GOP {profile.GovLength} -> {g} ({(profile.Fps > 0 ? g / profile.Fps : 0):0.0}s)");
        if (request.Fps is { } f && Math.Abs(f - profile.Fps) > 0.01) plan.Add($"fps {profile.Fps:0.#} -> {f}");
        if (request.Bitrate is { } b && b != profile.Bitrate) plan.Add($"bitrate {profile.Bitrate} -> {b} kbps");

        if (!request.Apply)
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Planned)
            {
                Before = profile.Summary,
                Plan = plan
            };

        var warnings = new List<string>();
        var pass = cam.Password.Reveal(warnings.Add);

        if (pass is null)
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Skipped)
            {
                Before = profile.Summary,
                Problem = warnings.FirstOrDefault() ?? "no usable password",
                Advice = $"config passwd {cam.Id}"
            };

        try
        {
            var url = cam.DeviceServiceUrl ?? await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, ct);
            var dev = new OnvifDevice(url, cam.Username, pass);
            await dev.ResolveServicesAsync(ct);

            await dev.SetVideoEncoderAsync(profile.EncoderToken, request.Fps, effectiveGop, request.Bitrate, ct);

            // Read it back rather than assume. Cameras clamp values they dislike - a keyframe
            // interval below some floor, a bitrate above the sensor's ceiling - and accept the
            // request while doing something else.
            var after = ProfilePicker.Pick(await dev.GetProfilesAsync(ct));
            var updated = request.Substream ? after.View : after.Record;

            if (updated is null)
                return new TuneReport(cam.Id, cam.Name, TuneOutcome.Failed)
                {
                    Before = profile.Summary,
                    Problem = "the camera stopped reporting that profile after the write"
                };

            var asRef = ProfilePicker.ToRef(updated);

            // Store what the camera reports either way, so the config stays an account of the
            // fleet rather than of our intentions.
            Replace(config, request.Substream ? cam with { View = asRef } : cam with { Record = asRef });

            var honoured = effectiveGop is not { } want || asRef.GovLength == want;

            if (!honoured)
                return new TuneReport(cam.Id, cam.Name, TuneOutcome.Ignored)
                {
                    Before = profile.Summary,
                    After = asRef.Summary,
                    Problem = $"asked for GOP {effectiveGop}, the camera still reports {asRef.GovLength}",
                    Advice = "it accepted the request and did not apply it - change this one in its own web UI"
                };

            if (!request.Verify || asRef.Uri is not { Length: > 0 })
                return new TuneReport(cam.Id, cam.Name, TuneOutcome.Applied)
                {
                    Before = profile.Summary,
                    After = asRef.Summary,
                    Advice = request.Verify ? null : "ONVIF agreeing is not proof - verify on the wire"
                };

            return await VerifyAsync(cam, profile, asRef, pass, effectiveGop, ct);
        }
        catch (Exception ex)
        {
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Failed)
            {
                Before = profile.Summary,
                Problem = ex.Message.Trim()
            };
        }
    }

    private static async Task<TuneReport> VerifyAsync(
        CameraConfig cam, ProfileRef before, ProfileRef asRef, string pass, int? wantGop, CancellationToken ct)
    {
        try
        {
            var m = await GopProbe.MeasureAsync(new Uri(asRef.Uri), cam.Username, pass, VerifyWindow, ct);

            if (!m.IsUsable)
                return new TuneReport(cam.Id, cam.Name, TuneOutcome.Applied)
                {
                    Before = before.Summary,
                    After = asRef.Summary,
                    Problem = "too few keyframes to measure - the interval may be longer than the window"
                };

            var wire = $"{m.AverageGop:0.00}s average keyframe spacing ({m.Fps:0.#} fps, {m.Keyframes} keyframes)";
            var target = wantGop is { } g && m.Fps > 0 ? g / m.Fps : 0;

            // This is the case a readback cannot see, and the reason verification exists.
            if (target > 0 && Math.Abs(m.AverageGop - target) > target * WireTolerance)
                return new TuneReport(cam.Id, cam.Name, TuneOutcome.Ignored)
                {
                    Before = before.Summary,
                    After = asRef.Summary,
                    Wire = wire,
                    Problem = $"ONVIF reports {asRef.GopSeconds:0.0}s but the stream is sending {m.AverageGop:0.00}s",
                    Advice = "the camera stored the setting without applying it - it may need a reboot, " +
                             "or the change may only be possible in its own web UI"
                };

            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Applied)
            {
                Before = before.Summary,
                After = asRef.Summary,
                Wire = wire
            };
        }
        catch (Exception ex)
        {
            // The write is still done and the config still reflects the readback. Only the proof
            // is missing, so this is not a failure of the change itself.
            return new TuneReport(cam.Id, cam.Name, TuneOutcome.Applied)
            {
                Before = before.Summary,
                After = asRef.Summary,
                Problem = $"could not verify on the wire: {ex.Message.Trim()}"
            };
        }
    }

    private static void Replace(OpenTrueViewConfig config, CameraConfig cam)
    {
        var i = config.Cameras.FindIndex(c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) config.Cameras[i] = cam;
    }
}

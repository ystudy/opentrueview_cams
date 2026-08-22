using System.Net;

namespace OpenTrueView.Probe;

/// <summary>
/// The outcome of probing a host and turning it into a camera entry.
/// </summary>
/// <param name="Camera">Null when the host could not be made into a usable camera.</param>
/// <param name="Updated">True when an existing entry was refreshed rather than a new one created.</param>
/// <param name="Notes">
/// Installer-facing findings from <see cref="ProfilePicker"/> and from the probe itself - a GOP
/// that will wreck pre-roll, a substream too small to be useful, a camera with no event service.
/// These are the whole point of probing rather than asking: none of them is something an
/// installer should be expected to know, and all of them were found the hard way on this fleet.
/// </param>
public sealed record ProvisionResult(CameraConfig? Camera, bool Updated, List<string> Notes)
{
    public string? Failure { get; init; }
}

/// <summary>
/// Adding a camera: one host, one login, and everything else discovered and written down.
///
/// Extracted from <c>config add</c> so the settings page adds cameras exactly the same way. The
/// alternative - a UI that builds its own camera entries - would eventually pick a different
/// record profile than the CLI does, and the failure would surface months later as a camera that
/// recorded the wrong stream.
/// </summary>
public static class CameraProvision
{
    /// <summary>
    /// Probes a host and writes it into <paramref name="config"/>. Does <b>not</b> save; the
    /// caller decides, because both callers have their own validation to run first.
    ///
    /// Re-adding a camera that is already configured updates it in place and keeps its id, so
    /// re-probing after changing a camera's settings is safe rather than duplicating the fleet.
    /// </summary>
    public static async Task<ProvisionResult> AddAsync(
        OpenTrueViewConfig config, string host, string user, string pass,
        string? id = null, string? name = null, bool machineScope = false,
        bool allowPlaintext = false, CancellationToken ct = default)
    {
        var notes = new List<string>();

        var url = await OnvifDevice.ResolveDeviceUrlAsync(host, ct);
        var dev = new OnvifDevice(url, user, pass);

        var info = await dev.GetDeviceInformationAsync(ct);
        var model = info.GetValueOrDefault("Model", "").Trim();

        // Reolink answers GetDeviceInformation with Manufacturer="Manufacturer" - the field name,
        // not a value - which would otherwise become part of the camera's display name.
        var vendor = info.GetValueOrDefault("Manufacturer", "").Trim();
        if (vendor is "Manufacturer" or "N/A" or "Unknown") vendor = "";

        await dev.ResolveServicesAsync(ct);

        // Which camera this is, as distinct from where it is. Best-effort - a camera that will not
        // say must still be addable.
        var mac = await dev.GetMacAddressAsync(ct);

        var profiles = await dev.GetProfilesAsync(ct);
        var choice = ProfilePicker.Pick(profiles);

        if (choice.Record is null)
            return new ProvisionResult(null, false, notes)
            {
                Failure = "no profile carried an RTSP URL"
            };

        var existing = config.Find(host);

        // Keep the stored secret when re-probing an existing camera and no new password was
        // typed - re-encrypting an unchanged password gains nothing and would lose an env-var
        // reference the installer set up deliberately.
        var reusing = existing is not null && existing.Password.Reveal() == pass;
        var password = reusing
            ? existing!.Password
            : Secret.Protect(pass, machineScope, w => notes.Add(w), allowPlaintext);

        // A refusal, not a note. Adding the camera anyway would put its password in the clear in
        // opentrueview.json under a "warning" in a list beside nine encoder findings, which is how a
        // silent downgrade happens. Nothing is written; the remedy names itself.
        if (password is null)
            return new ProvisionResult(null, false, notes)
            {
                Failure = "its password could not be stored safely on this host"
            };

        var cam = new CameraConfig
        {
            Id = id ?? existing?.Id ?? MakeId(config, host, vendor, existing),
            Name = name ?? existing?.Name ?? (model.Length > 0 ? $"{vendor} {model}".Trim() : host),
            Host = host,
            Enabled = existing?.Enabled ?? true,
            DeviceServiceUrl = url,
            EventsUrl = dev.EventsUrl,

            // Kept from the previous entry when the camera declines this time, because a MAC does
            // not change and losing it to one refused call would be a silent downgrade.
            Mac = mac ?? existing?.Mac,
            Username = user,

            Password = password,

            Record = ProfilePicker.ToRef(choice.Record),
            View = choice.View is null ? null : ProfilePicker.ToRef(choice.View),

            // Anything the operator set by hand survives a re-probe. Losing a tuned pre-roll or a
            // pinned motionMode because someone re-scanned would be a nasty surprise.
            Tuning = existing?.Tuning,
            ObjectClasses = existing?.ObjectClasses,
            TriggerTopics = existing?.TriggerTopics
        };

        notes.AddRange(choice.Notes);

        if (dev.EventsUrl is null)
            notes.Add("no event service advertised - this camera needs the continuous substream " +
                      "or pixel detection to capture anything");

        var index = config.Cameras.FindIndex(c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));
        var updated = index >= 0;

        if (updated) config.Cameras[index] = cam;
        else config.Cameras.Add(cam);

        return new ProvisionResult(cam, updated, notes);
    }

    /// <summary>
    /// Ids want to be short, stable and typeable, because they end up in commands, folder names,
    /// clip ids and eventually database rows. The last octet is the thing installers already use
    /// to talk about these cameras, so lead with that.
    /// </summary>
    /// <summary>
    /// What audio the record stream offers, as one short line, or null if it offers none or
    /// would not say. Never throws: a camera is addable whether or not this works.
    /// </summary>
    internal static async Task<string?> DescribeAudioAsync(
        string? streamUri, string user, Secret password, CancellationToken ct)
    {
        if (streamUri is not { Length: > 0 } uri) return null;
        if (password.Reveal(_ => { }) is not { } pass) return null;

        try
        {
            using var probe = new RtspClient(new Uri(uri), user, pass);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(TimeSpan.FromSeconds(8));

            await probe.ConnectAsync(limit.Token);

            var audio = (await probe.DescribeAsync(limit.Token)).FirstOrDefault(m => m.IsAudio);
            return audio?.Summary;
        }
        catch
        {
            return null;
        }
    }

    public static string MakeId(OpenTrueViewConfig config, string host, string vendor, CameraConfig? existing)
    {
        if (existing is not null) return existing.Id;

        var stem = IPAddress.TryParse(host, out var ip)
            ? "cam-" + ip.ToString().Split('.')[^1]
            : "cam-" + new string(host.Where(char.IsLetterOrDigit).Take(10).ToArray()).ToLowerInvariant();

        if (config.Cameras.All(c => !string.Equals(c.Id, stem, StringComparison.OrdinalIgnoreCase)))
            return stem;

        var vendorSlug = new string(vendor.Where(char.IsLetterOrDigit).Take(6).ToArray()).ToLowerInvariant();
        var candidate = vendorSlug.Length > 0 ? $"{stem}-{vendorSlug}" : stem;

        for (var n = 2; config.Cameras.Any(c => string.Equals(c.Id, candidate, StringComparison.OrdinalIgnoreCase)); n++)
            candidate = $"{stem}-{n}";

        return candidate;
    }
}

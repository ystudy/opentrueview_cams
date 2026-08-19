using System.Net;

namespace CamWatch.Probe;

/// <summary>
/// The <c>config</c> verbs: everything an installer does between unboxing the cameras and
/// starting the recorder.
///
/// The design goal is that adding a camera is one command with an IP in it. Everything else -
/// which profile records, which profile feeds the wall, what the codec really is, whether the
/// GOP will wreck pre-roll - is discovered and written down, because every one of those was a
/// thing that had to be found out the hard way on this fleet and none of them is something an
/// installer should be expected to know.
/// </summary>
public static class ConfigCommands
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var flags = new Flags(args);
        var rest = flags.Positional;   // rest[0] is "config"

        return (rest.Count > 1 ? rest[1].ToLowerInvariant() : "list") switch
        {
            "init" => Init(flags),
            "path" => Path_(),
            "add" => await AddAsync(Need(rest, 2, "host"), Opt(rest, 3), Opt(rest, 4), flags, ct),
            "add-subnet" => await AddSubnetAsync(Need(rest, 2, "subnet"), Opt(rest, 3), Opt(rest, 4), flags, ct),
            "list" => List(),
            "show" => Show(Need(rest, 2, "camera")),
            "remove" or "rm" => Remove(Need(rest, 2, "camera")),
            "enable" => SetEnabled(Need(rest, 2, "camera"), true),
            "disable" => SetEnabled(Need(rest, 2, "camera"), false),
            "passwd" => Passwd(Need(rest, 2, "camera"), Opt(rest, 3), flags),
            "set" => Set(rest.Skip(2).ToList()),
            "rescan" => await RescanAsync(Opt(rest, 2) ?? "all", ct),
            "tune" => await TuneAsync(Opt(rest, 2) ?? "all", flags, ct),
            "check" => await CheckAsync(Opt(rest, 2), ct),
            var other => Unknown(other)
        };
    }

    private static int Unknown(string verb)
    {
        Console.Error.WriteLine($"Unknown config command '{verb}'.\n");
        Usage();
        return 2;
    }

    public static void Usage() => Console.WriteLine("""
          config init [--local]                 create a config file
          config path                           print which config file is in use
          config add <host> [user] [pass]       probe a camera and add it  [--name "Front gate"] [--id x] [--machine]
          config add-subnet <192.168.20> [u] [p]  scan a /24 and add every camera that answers
          config list                           one line per camera
          config show <camera>                  everything known about one camera
          config set <key> <value>              site setting, e.g. storage.retentionDays 45
          config set <camera> <key> <value>     per-camera setting, e.g. gate preRoll 15
          config passwd <camera> [pass]         re-enter a camera's password  [--machine]
          config enable|disable <camera>        take a camera in or out of service
          config remove <camera>                forget a camera
          config rescan [camera|all]            re-read profiles after changing camera settings
          config tune <camera|all> [--gop auto] [--fps N] [--bitrate N] [--stream main|sub]
                                                write frame rate / keyframe interval / bitrate
                                                to the camera itself  (--apply to act, --verify to
                                                confirm on the wire afterwards)
          config check [camera]                 validate the file, then actually connect
        """);

    // ------------------------------------------------------------------ init / path

    private static int Init(Flags flags)
    {
        var path = flags.Has("local")
            ? System.IO.Path.GetFullPath("camwatch.json")
            : Environment.GetEnvironmentVariable("CAMWATCH_CONFIG") is { Length: > 0 } p
                ? System.IO.Path.GetFullPath(p)
                : CamWatchConfig.InstalledPath;

        if (File.Exists(path))
        {
            Console.WriteLine($"Config already exists: {path}");
            Console.WriteLine("Nothing changed. Use 'config add <host>' to add cameras.");
            return 0;
        }

        var config = new CamWatchConfig();
        config.Save(path);

        Console.WriteLine($"Created {path}\n");
        Console.WriteLine($"  footage goes to    {config.Storage.Root}");
        Console.WriteLine($"  motion clips       main stream, kept {config.Storage.RetentionDays} days");
        Console.WriteLine($"    pre/post/merge   {config.Defaults.PreRollSeconds}s before the trigger, " +
                          $"{config.Defaults.PostRollSeconds}s after, " +
                          $"{config.Defaults.MergeWindowSeconds}s merge window");
        Console.WriteLine($"  continuous         substream, {config.Defaults.SegmentMinutes}m segments, " +
                          $"kept {config.Storage.ContinuousRetentionDays} days");
        Console.WriteLine($"  free-space floor   {config.Storage.MinFreeGb} GB " +
                          "(continuous stops below this; clips do not)");
        Console.WriteLine("""

            Next:
              config add 192.168.20.17          add one camera
              config add-subnet 192.168.20      find and add all of them
            """);
        return 0;
    }

    private static int Path_()
    {
        var path = CamWatchConfig.ResolvePath();
        Console.WriteLine(path);
        Console.WriteLine(File.Exists(path) ? "  (exists)" : "  (does not exist yet - run 'config init')");
        return File.Exists(path) ? 0 : 1;
    }

    // ------------------------------------------------------------------ add

    private static async Task<int> AddAsync(string host, string? user, string? pass, Flags flags, CancellationToken ct)
    {
        var config = LoadOrInit();
        var (u, p) = Credentials.Resolve(user, pass);

        var added = await ProbeAndBuildAsync(config, host, u, p, flags, ct);
        if (added is null) return 1;

        config.Save();
        Console.WriteLine($"\nSaved to {CamWatchConfig.ResolvePath()}");
        return 0;
    }

    /// <summary>
    /// Adds every camera on a subnet in one pass. The scanner's port heuristic is trusted only
    /// as far as "worth trying ONVIF against"; a host that fails to probe is reported and
    /// skipped rather than half-added, because a camera entry with no stream URL is worse than
    /// no entry at all - it looks configured.
    /// </summary>
    private static async Task<int> AddSubnetAsync(string subnet, string? user, string? pass, Flags flags, CancellationToken ct)
    {
        subnet = subnet.TrimEnd('.');
        if (subnet.Count(c => c == '.') != 2)
        {
            Console.Error.WriteLine("Give the first three octets, e.g. 192.168.20");
            return 2;
        }

        var config = LoadOrInit();
        var (u, p) = Credentials.Resolve(user, pass);

        Console.WriteLine($"Sweeping {subnet}.1-254 for camera ports...\n");
        var hits = await Scanner.SweepAsync(subnet, 1, 254, 400, ct);

        if (hits.Count == 0)
        {
            Console.WriteLine("Nothing answered. If the cameras are on another VLAN, run this from a host\n" +
                              "that can reach them - a sweep from the wrong side of the boundary finds nothing.");
            return 0;
        }

        Console.WriteLine($"{hits.Count} candidate(s). Probing each over ONVIF...\n");

        var ok = 0;
        var failed = new List<string>();

        foreach (var hit in hits)
        {
            var address = hit.Address.ToString();
            Console.WriteLine($"-- {address}");

            try
            {
                if (await ProbeAndBuildAsync(config, address, u, p, flags, ct) is not null) ok++;
                else failed.Add($"{address} (no usable stream)");
            }
            catch (Exception ex)
            {
                failed.Add($"{address} ({ex.Message.Trim()})");
                Console.WriteLine($"   skipped: {ex.Message.Trim()}");
            }

            Console.WriteLine();
        }

        config.Save();

        Console.WriteLine($"== Added {ok} camera(s), {failed.Count} skipped ==");
        foreach (var f in failed) Console.WriteLine($"  {f}");

        if (failed.Count > 0)
            Console.WriteLine("\nSkipped hosts are usually a different login. Add them individually:\n" +
                              "  config add <ip> <user> <pass>");

        Console.WriteLine($"\nSaved to {CamWatchConfig.ResolvePath()}. Review with 'config list', then 'config check'.");
        return 0;
    }

    /// <summary>
    /// The shared body of both add paths: probe, choose the two streams, write the entry.
    /// Re-adding a camera that is already configured updates it in place and keeps its id,
    /// so re-running add-subnet after fixing a camera's settings is safe rather than
    /// duplicating the fleet.
    /// </summary>
    private static async Task<CameraConfig?> ProbeAndBuildAsync(
        CamWatchConfig config, string host, string user, string pass, Flags flags, CancellationToken ct)
    {
        var url = await OnvifDevice.ResolveDeviceUrlAsync(host, ct);
        var dev = new OnvifDevice(url, user, pass);

        var info = await dev.GetDeviceInformationAsync(ct);
        var model = info.GetValueOrDefault("Model", "").Trim();

        // Reolink answers GetDeviceInformation with Manufacturer="Manufacturer" - the field
        // name, not a value - which would otherwise become part of the camera's display name.
        var vendor = info.GetValueOrDefault("Manufacturer", "").Trim();
        if (vendor is "Manufacturer" or "N/A" or "Unknown") vendor = "";

        await dev.ResolveServicesAsync(ct);
        var profiles = await dev.GetProfilesAsync(ct);
        var choice = ProfilePicker.Pick(profiles);

        if (choice.Record is null)
        {
            Console.WriteLine("   no profile carried an RTSP URL - not added");
            return null;
        }

        var existing = config.Find(host);
        var id = flags.Value("id") ?? existing?.Id ?? MakeId(config, host, vendor, existing);
        var name = flags.Value("name") ?? existing?.Name
                   ?? (model.Length > 0 ? $"{vendor} {model}".Trim() : host);

        var cam = new CameraConfig
        {
            Id = id,
            Name = name,
            Host = host,
            Enabled = existing?.Enabled ?? true,
            DeviceServiceUrl = url,
            EventsUrl = dev.EventsUrl,
            Username = user,
            // Keep the stored secret when re-probing an existing camera and no new password
            // was typed - re-encrypting an unchanged password gains nothing and would lose an
            // env-var reference the installer set up deliberately.
            Password = existing is not null && existing.Password.Reveal() == pass
                ? existing.Password
                : Secret.Protect(pass, flags.Has("machine"), w => Console.WriteLine($"   warning: {w}")),
            Record = ProfilePicker.ToRef(choice.Record),
            View = choice.View is null ? null : ProfilePicker.ToRef(choice.View),
            Tuning = existing?.Tuning,
            ObjectClasses = existing?.ObjectClasses
        };

        var index = config.Cameras.FindIndex(c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));
        if (index >= 0) config.Cameras[index] = cam;
        else config.Cameras.Add(cam);

        Console.WriteLine($"   {(index >= 0 ? "updated" : "added")} '{cam.Id}'  {cam.Name}");
        Console.WriteLine($"   record   {cam.Record!.Name}: {cam.Record.Summary}");
        Console.WriteLine($"   view     {(cam.View is null ? "(none)" : $"{cam.View.Name}: {cam.View.Summary}")}");
        Console.WriteLine($"   events   {dev.EventsUrl ?? "(none advertised - this camera cannot trigger clips)"}");
        Console.WriteLine($"   password {cam.Password.Describe()}");

        foreach (var note in choice.Notes) Console.WriteLine($"   note     {note}");

        if (dev.EventsUrl is null)
            Console.WriteLine("   note     with no event service, this camera needs the continuous substream " +
                              "recording or the ONNX tier to capture anything");

        return cam;
    }

    /// <summary>
    /// Ids want to be short, stable and typeable, because they end up in commands, folder
    /// names and eventually database rows. The last octet is the thing installers already use
    /// to talk about these cameras, so lead with that.
    /// </summary>
    private static string MakeId(CamWatchConfig config, string host, string vendor, CameraConfig? existing)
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

    // ------------------------------------------------------------------ list / show

    private static int List()
    {
        var config = CamWatchConfig.Load();

        if (config.Cameras.Count == 0)
        {
            Console.WriteLine("No cameras configured yet.\n  config add <host>\n  config add-subnet <192.168.20>");
            return 0;
        }

        Console.WriteLine($"{config.Cameras.Count} camera(s) in {CamWatchConfig.ResolvePath()}\n");
        Console.WriteLine($"  {"ID",-14} {"NAME",-24} {"HOST",-16} {"MAIN (clips)",-22} {"SUB (continuous)",-20} EVENTS");

        double contMbps = 0;

        foreach (var c in config.Cameras.OrderBy(c => c.Id))
        {
            var mark = c.Enabled ? " " : "-";
            var rec = c.Record is null ? "(none)" : $"{c.Record.Width}x{c.Record.Height} {c.Record.Codec}";

            var on = config.ContinuousEnabledFor(c);
            var view = c.View is null
                ? on ? "(no substream!)" : "(none)"
                : on ? $"{c.View.Width}x{c.View.Height}" : $"{c.View.Width}x{c.View.Height} off";

            var ev = c.EventsUrl is null ? "no" : "yes";

            if (c.Enabled && on && c.View is not null) contMbps += EstimateMbps(c.View);

            Console.WriteLine($"{mark} {c.Id,-14} {Trim(c.Name, 24),-24} {c.Host,-16} {rec,-22} {view,-20} {ev}");
        }

        var disabled = config.Cameras.Count(c => !c.Enabled);
        if (disabled > 0) Console.WriteLine($"\n  '-' marks {disabled} disabled camera(s).");

        if (contMbps > 0)
            Console.WriteLine($"\n  Continuous substream: {contMbps:0.0} Mbps written whatever happens, " +
                              $"~{contMbps * 86400 / 8 / 1000:0.0} GB/day, " +
                              $"~{contMbps * config.Storage.ContinuousRetentionDays * 86400 / 8 / 1e6:0.00} TB held " +
                              $"at {config.Storage.ContinuousRetentionDays} days.");

        var problems = config.Validate();
        if (problems.Count > 0)
        {
            Console.WriteLine("\nProblems:");
            foreach (var p in problems) Console.WriteLine($"  ! {p}");
        }

        return 0;
    }

    private static int Show(string which)
    {
        var config = CamWatchConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        var opts = config.ClipOptionsFor(cam, config.OutputDirectoryFor(cam, DateTime.Now));

        Console.WriteLine($"{cam.Id}   {cam.Name}");
        Console.WriteLine($"  host          {cam.Host}   {(cam.Enabled ? "enabled" : "DISABLED")}");
        Console.WriteLine($"  onvif         {cam.DeviceServiceUrl ?? "(unresolved)"}");
        Console.WriteLine($"  events        {cam.EventsUrl ?? "(none)"}");
        Console.WriteLine($"  login         {cam.Username}  {cam.Password.Describe()}");

        foreach (var (label, prof) in new[] { ("record", cam.Record), ("view", cam.View) })
        {
            Console.WriteLine($"\n  {label} stream");
            if (prof is null) { Console.WriteLine("    (none)"); continue; }
            Console.WriteLine($"    profile     {prof.Name}  token={prof.Token}");
            Console.WriteLine($"    format      {prof.Summary}");
            Console.WriteLine($"    rtsp        {prof.Uri}");
        }

        Console.WriteLine("\n  recording (site defaults, then this camera's overrides)");
        Console.WriteLine($"    pre-roll    {opts.PreRoll.TotalSeconds:0}s{Origin(cam.Tuning?.PreRollSeconds)}");
        Console.WriteLine($"    post-roll   {opts.PostRoll.TotalSeconds:0}s{Origin(cam.Tuning?.PostRollSeconds)}");
        Console.WriteLine($"    merge       {opts.MergeWindow.TotalSeconds:0}s{Origin(cam.Tuning?.MergeWindowSeconds)}");
        Console.WriteLine($"    max clip    {opts.MaxClipLength.TotalMinutes:0}m{Origin(cam.Tuning?.MaxClipMinutes)}");
        Console.WriteLine($"    triggers    {(cam.ObjectClasses is { Length: > 0 } cls ? string.Join(", ", cls) : "any motion event")}");
        Console.WriteLine($"    topics      {(cam.TriggerTopics is { Length: > 0 } tt ? string.Join(", ", tt) : "auto (built-in classification)")}");

        var (onvif, pixel) = config.MotionSourcesFor(cam);
        var mode = cam.Tuning?.MotionMode ?? config.Defaults.MotionMode ?? "auto";
        var sources = (onvif, pixel) switch
        {
            (true, true) => "the camera's own events and pixel detection",
            (true, false) => "the camera's own ONVIF events",
            (false, true) => $"pixel detection on the substream " +
                             $"(above {config.PixelMotionFor(cam).AreaThreshold:P2} of the frame)",
            _ => "nothing - this camera cannot trigger a clip"
        };

        Console.WriteLine($"    motion from {sources}{Origin(cam.Tuning?.MotionMode is null ? null : 1)}");
        if (mode == "auto" && onvif && cam.EventsUrl is not null)
            Console.WriteLine("                (auto trusts the event service exists; if it never fires, " +
                              $"set 'motionMode pixel')");
        Console.WriteLine($"    clips to    {opts.OutputDirectory}");

        Console.WriteLine("\n  continuous substream recording");

        if (!config.ContinuousEnabledFor(cam))
        {
            Console.WriteLine($"    off{Origin(cam.Tuning?.Continuous is null ? null : 1)}");
            Console.WriteLine("    ! motion-only recording eventually loses the one incident that mattered.");
        }
        else if (cam.View is null)
        {
            Console.WriteLine("    on, but this camera has no substream - it will be skipped rather than");
            Console.WriteLine("    record its main stream around the clock.");
        }
        else
        {
            var cont = config.ContinuousOptionsFor(cam, "");
            var perDay = EstimateMbps(cam.View) * 86400 / 8 / 1000;

            Console.WriteLine($"    stream      {cam.View.Summary}");
            Console.WriteLine($"    segments    {cont.SegmentLength.TotalMinutes:0.#} minutes each" +
                              $"{Origin(cam.Tuning?.SegmentMinutes)}");
            Console.WriteLine($"    kept for    {config.Storage.ContinuousRetentionDays} days");
            Console.WriteLine($"    costs       ~{perDay:0.0} GB/day, " +
                              $"~{perDay * config.Storage.ContinuousRetentionDays:0.0} GB held");
            Console.WriteLine($"    goes to     {config.ContinuousDirectoryFor(cam, DateTime.Now)}");
        }

        if (cam.Record is { GopSeconds: > 1.5 } r)
            Console.WriteLine($"\n  ! GOP is {r.GopSeconds:0.0}s, so a 10s pre-roll really reaches back up to " +
                              $"{10 + r.GopSeconds:0.0}s. Set the camera's I-frame interval to {Math.Round(r.Fps)}.");

        return 0;

        static string Origin(int? overridden) => overridden is null ? "" : "   (camera override)";
    }

    // ------------------------------------------------------------------ mutate

    private static int Remove(string which)
    {
        var config = CamWatchConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        config.Cameras.Remove(cam);
        config.Save();

        Console.WriteLine($"Removed '{cam.Id}' ({cam.Host}).");
        Console.WriteLine("Its recorded clips were left alone - delete them from disk if that is what you meant.");
        return 0;
    }

    private static int SetEnabled(string which, bool enabled)
    {
        var config = CamWatchConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        Replace(config, cam with { Enabled = enabled });
        config.Save();

        Console.WriteLine($"{cam.Id} is now {(enabled ? "enabled" : "disabled")}.");
        return 0;
    }

    private static int Passwd(string which, string? given, Flags flags)
    {
        var config = CamWatchConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        // The empty-password case is real: the four Reolinks ship with admin and no password,
        // and an empty CAM_PASS env var reads back as unset on Windows, so it has to be
        // possible to say "empty" by pressing Enter and mean it.
        var pass = given ?? Credentials.PromptMasked($"New password for {cam.Display} (Enter for none): ");

        var secret = flags.Has("env")
            ? Secret.FromEnv(flags.Value("env")!)
            : Secret.Protect(pass, flags.Has("machine"), w => Console.WriteLine($"warning: {w}"));

        Replace(config, cam with { Password = secret });
        config.Save();

        Console.WriteLine($"Updated {cam.Id}: password {secret.Describe()}");
        return 0;
    }

    /// <summary>
    /// <c>config set</c>, in both its forms. Two words is a site setting, three is a camera
    /// setting - which reads naturally and avoids a flag nobody would remember.
    /// </summary>
    private static int Set(List<string> words)
    {
        var config = CamWatchConfig.Load();

        switch (words.Count)
        {
            case 2:
                return SetSite(config, words[0], words[1]);

            case 3:
                var cam = config.Find(words[0]);
                return cam is null ? NotFound(config, words[0]) : SetCamera(config, cam, words[1], words[2]);

            default:
                Console.Error.WriteLine("""
                    Usage:
                      config set <key> <value>            site-wide
                      config set <camera> <key> <value>   one camera

                    Site keys:    storage.root
                                  storage.retentionDays            how long motion clips are kept
                                  storage.continuousRetentionDays  how long substream footage is kept
                                  storage.minFreeGb                continuous stops below this; clips do not
                                  defaults.preRoll  defaults.postRoll  defaults.mergeWindow
                                  defaults.maxClipMinutes
                                  defaults.continuous              keep the substream around the clock
                                  defaults.segmentMinutes          length of each continuous file

                    Camera keys:  name  host  username  enabled
                                  preRoll  postRoll  mergeWindow  maxClipMinutes
                                  continuous  segmentMinutes
                                  objectClasses   e.g. Human,Vehicle   ('any' to clear)
                                  triggerTopics   e.g. CrossLineDetection   ('auto' to clear)

                    A value of '-' returns a camera setting to the site default.
                    Camera frame rate, GOP and bitrate are not set here - they live on the
                    camera. Use 'config tune' to change them.
                    """);
                return 2;
        }
    }

    private static int SetSite(CamWatchConfig config, string key, string value)
    {
        CamWatchConfig updated;

        switch (key.ToLowerInvariant())
        {
            case "storage.root":
                updated = config with { Storage = config.Storage with { Root = System.IO.Path.GetFullPath(value) } };
                break;

            case "storage.retentiondays":
                updated = config with { Storage = config.Storage with { RetentionDays = Int(value) } };
                break;

            case "storage.continuousretentiondays":
                updated = config with { Storage = config.Storage with { ContinuousRetentionDays = Int(value) } };
                break;

            case "storage.minfreegb":
                updated = config with { Storage = config.Storage with { MinFreeGb = Int(value) } };
                break;

            case "defaults.preroll":
                updated = config with { Defaults = config.Defaults with { PreRollSeconds = Int(value) } };
                break;

            case "defaults.postroll":
                updated = config with { Defaults = config.Defaults with { PostRollSeconds = Int(value) } };
                break;

            case "defaults.mergewindow":
                updated = config with { Defaults = config.Defaults with { MergeWindowSeconds = Int(value) } };
                break;

            case "defaults.maxclipminutes":
                updated = config with { Defaults = config.Defaults with { MaxClipMinutes = Int(value) } };
                break;

            case "defaults.continuous":
                updated = config with { Defaults = config.Defaults with { Continuous = Bool(value) } };
                break;

            case "defaults.segmentminutes":
                updated = config with { Defaults = config.Defaults with { SegmentMinutes = Int(value) } };
                break;

            default:
                Console.Error.WriteLine($"Unknown setting '{key}'. Run 'config set' with no arguments for the list.");
                return 2;
        }

        var problems = updated.Validate();
        if (problems.Count > 0)
        {
            foreach (var p in problems) Console.Error.WriteLine($"! {p}");
            return 2;
        }

        updated.Save();
        Console.WriteLine($"{key} = {value}");

        if (key.Equals("defaults.preRoll", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine("Remember the GOP: a clip can only start on a keyframe, so the real reach back " +
                              "is this plus up to one GOP.");

        return 0;
    }

    private static int SetCamera(CamWatchConfig config, CameraConfig cam, string key, string value)
    {
        var tuning = cam.Tuning ?? new RecordingOverrides();
        CameraConfig updated;

        // "-" clears an override and returns the camera to the site default. Without it there
        // is no way back short of hand-editing the file.
        var clear = value == "-" || value.Equals("default", StringComparison.OrdinalIgnoreCase);

        switch (key.ToLowerInvariant())
        {
            case "name": updated = cam with { Name = value }; break;
            case "host": updated = cam with { Host = value }; break;
            case "username": updated = cam with { Username = value }; break;
            case "enabled": updated = cam with { Enabled = Bool(value) }; break;

            case "preroll":
                updated = cam with { Tuning = tuning with { PreRollSeconds = clear ? null : Int(value) } }; break;
            case "postroll":
                updated = cam with { Tuning = tuning with { PostRollSeconds = clear ? null : Int(value) } }; break;
            case "mergewindow":
                updated = cam with { Tuning = tuning with { MergeWindowSeconds = clear ? null : Int(value) } }; break;
            case "maxclipminutes":
                updated = cam with { Tuning = tuning with { MaxClipMinutes = clear ? null : Int(value) } }; break;
            case "continuous":
                updated = cam with { Tuning = tuning with { Continuous = clear ? null : Bool(value) } }; break;
            case "segmentminutes":
                updated = cam with { Tuning = tuning with { SegmentMinutes = clear ? null : Int(value) } }; break;
            case "motionmode":
                updated = cam with { Tuning = tuning with { MotionMode = clear ? null : value.ToLowerInvariant() } }; break;
            case "motionthreshold":
                updated = cam with { Tuning = tuning with { MotionThreshold = clear ? null : Dbl(value) } }; break;

            case "objectclasses":
                updated = cam with
                {
                    ObjectClasses = clear || value.Equals("any", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                };
                break;

            case "triggertopics":
                updated = cam with
                {
                    TriggerTopics = clear || value.Equals("auto", StringComparison.OrdinalIgnoreCase)
                        ? null
                        : value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                };
                break;

            default:
                Console.Error.WriteLine($"Unknown camera setting '{key}'. Run 'config set' with no arguments for the list.");
                return 2;
        }

        // An empty override block is noise in the file; drop it rather than persist `{}`.
        if (updated.Tuning is { IsEmpty: true }) updated = updated with { Tuning = null };

        Replace(config, updated);
        config.Save();

        Console.WriteLine($"{cam.Id}: {key} = {(clear ? "(site default)" : value)}");

        if (key.Equals("objectClasses", StringComparison.OrdinalIgnoreCase) && !clear)
            Console.WriteLine("Camera-side classification is uneven across this fleet - treat it as a cheap " +
                              "pre-filter, and check with 'events' that this camera really labels what you asked for.");

        return 0;
    }

    // ------------------------------------------------------------------ rescan / check

    /// <summary>
    /// Re-reads profiles for cameras already in the file. This is the command to run after
    /// going round the cameras' web UIs setting I-frame intervals - it is how the config finds
    /// out the GOP changed, and how the warnings go away.
    /// </summary>
    private static async Task<int> RescanAsync(string which, CancellationToken ct)
    {
        var config = CamWatchConfig.Load();

        var targets = which.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? config.Cameras.ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (targets.Count == 0) return NotFound(config, which);

        var changed = 0;

        foreach (var cam in targets)
        {
            Console.WriteLine($"-- {cam.Display}");

            var pass = cam.Password.Reveal(w => Console.WriteLine($"   password: {w}"));
            if (pass is null) { Console.WriteLine("   skipped - no usable password"); continue; }

            try
            {
                var url = cam.DeviceServiceUrl ?? await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, ct);
                var dev = new OnvifDevice(url, cam.Username, pass);
                await dev.ResolveServicesAsync(ct);

                var choice = ProfilePicker.Pick(await dev.GetProfilesAsync(ct));
                if (choice.Record is null) { Console.WriteLine("   no usable profile"); continue; }

                var before = cam.Record;
                var after = ProfilePicker.ToRef(choice.Record);

                Replace(config, cam with
                {
                    Record = after,
                    View = choice.View is null ? null : ProfilePicker.ToRef(choice.View),
                    EventsUrl = dev.EventsUrl ?? cam.EventsUrl,
                    DeviceServiceUrl = url
                });

                if (before is null || before.Summary != after.Summary)
                {
                    changed++;
                    Console.WriteLine($"   changed  {before?.Summary ?? "(none)"}");
                    Console.WriteLine($"        ->  {after.Summary}");
                }
                else
                {
                    Console.WriteLine($"   unchanged  {after.Summary}");
                }

                foreach (var note in choice.Notes) Console.WriteLine($"   note     {note}");
            }
            catch (Exception ex)
            {
                Console.WriteLine($"   failed: {ex.Message.Trim()}");
            }
        }

        config.Save();
        Console.WriteLine($"\n{changed} camera(s) changed.");
        return 0;
    }

    /// <summary>
    /// Writes encoder settings to the cameras themselves.
    ///
    /// Frame rate lives here rather than in <c>config set</c> for a reason worth stating
    /// plainly: CamWatch never transcodes, so it cannot reduce a stream's frame rate. Dropping
    /// frames from an H.264 or H.265 stream without decoding it corrupts everything after the
    /// dropped frame until the next keyframe. Frame rate, keyframe interval and bitrate are
    /// the camera's settings, and this pushes them over ONVIF so a fleet can be adjusted
    /// without logging into fourteen web UIs.
    ///
    /// <c>--gop auto</c> is the one to reach for first: it sets each camera's keyframe interval
    /// to one second's worth of frames, which is the single cheapest improvement to pre-roll
    /// accuracy available and which nothing in the surveyed fleet complied with.
    ///
    /// Defaults to a dry run, because this changes the cameras and not just our own file.
    /// </summary>
    private static async Task<int> TuneAsync(string which, Flags flags, CancellationToken ct)
    {
        var config = CamWatchConfig.Load();

        var targets = which.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (targets.Count == 0) return NotFound(config, which);

        var wantSub = flags.Value("stream")?.StartsWith("sub", StringComparison.OrdinalIgnoreCase) == true;
        var apply = flags.Has("apply");

        var gopAuto = flags.Value("gop")?.Equals("auto", StringComparison.OrdinalIgnoreCase) == true;
        var gop = gopAuto ? null : ParseFlagInt(flags, "gop");
        var fps = ParseFlagInt(flags, "fps");
        var bitrate = ParseFlagInt(flags, "bitrate");

        if (!gopAuto && gop is null && fps is null && bitrate is null)
        {
            Console.Error.WriteLine("""
                Nothing to change. Pass at least one of:
                  --gop auto        keyframe interval = 1x frame rate  (start here)
                  --gop N           keyframe interval in frames
                  --fps N           frames per second
                  --bitrate N       kbps
                  --stream sub      target the substream instead of the main stream
                  --apply           actually write it; without this it is a dry run
                """);
            return 2;
        }

        Console.WriteLine(apply
            ? $"Writing encoder settings to {targets.Count} camera(s), {(wantSub ? "substream" : "main stream")}:\n"
            : $"Dry run - nothing will be changed. Add --apply to write.\n");

        var changed = 0;
        var ignored = 0;
        var failed = 0;

        foreach (var cam in targets)
        {
            Console.WriteLine($"-- {cam.Display}");

            var profile = wantSub ? cam.View : cam.Record;

            if (profile is null)
            {
                Console.WriteLine($"   no {(wantSub ? "sub" : "main")} stream configured - skipped");
                continue;
            }

            if (profile.EncoderToken is null)
            {
                Console.WriteLine("   no encoder token stored - run 'config rescan " + cam.Id + "' first");
                continue;
            }

            // 'auto' resolves per camera, because the whole point is one second of that
            // camera's frames, and the fleet runs anywhere from 4 to 20 fps.
            var effectiveFps = fps ?? (int)Math.Round(profile.Fps);
            var effectiveGop = gopAuto ? Math.Max(1, effectiveFps) : gop;

            Console.WriteLine($"   now      {profile.Summary}");

            if (!apply)
            {
                var plan = new List<string>();
                if (effectiveGop is { } g && g != profile.GovLength)
                    plan.Add($"GOP {profile.GovLength} -> {g} ({(profile.Fps > 0 ? g / profile.Fps : 0):0.0}s)");
                if (fps is { } f && Math.Abs(f - profile.Fps) > 0.01) plan.Add($"fps {profile.Fps:0.#} -> {f}");
                if (bitrate is { } b && b != profile.Bitrate) plan.Add($"bitrate {profile.Bitrate} -> {b} kbps");

                Console.WriteLine(plan.Count == 0 ? "   would    (already as requested)" : "   would    " + string.Join(", ", plan));
                continue;
            }

            var pass = cam.Password.Reveal(w => Console.WriteLine($"   password: {w}"));
            if (pass is null) { Console.WriteLine("   skipped - no usable password"); failed++; continue; }

            try
            {
                var url = cam.DeviceServiceUrl ?? await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, ct);
                var dev = new OnvifDevice(url, cam.Username, pass);
                await dev.ResolveServicesAsync(ct);

                var result = await dev.SetVideoEncoderAsync(profile.EncoderToken, fps, effectiveGop, bitrate, ct);
                Console.WriteLine($"   wrote    {result}");

                // Read it back rather than assume. Cameras clamp values they dislike - a
                // keyframe interval below some floor, a bitrate above the sensor's ceiling -
                // and accept the request while doing something else.
                var after = ProfilePicker.Pick(await dev.GetProfilesAsync(ct));
                var updated = wantSub ? after.View : after.Record;

                if (updated is not null)
                {
                    var asRef = ProfilePicker.ToRef(updated);
                    Console.WriteLine($"   readback {asRef.Summary}");

                    // A camera that answers the SOAP call without a fault and then reports the
                    // old value has not done what was asked. Reolink does exactly this. Counting
                    // it as success would leave the config claiming a GOP the camera never took,
                    // which is worse than an outright failure because nothing would look wrong.
                    var honoured = effectiveGop is not { } want || asRef.GovLength == want;

                    if (!honoured)
                    {
                        ignored++;
                        Console.WriteLine($"   !        asked for GOP {effectiveGop}, camera still reports " +
                                          $"{asRef.GovLength}. It accepted the request and did not apply it - " +
                                          "change this one in the camera's own web UI.");
                    }
                    else
                    {
                        changed++;
                    }

                    // Store what the camera actually reports either way, so the config stays
                    // an account of the fleet rather than of our intentions.
                    Replace(config, wantSub ? cam with { View = asRef } : cam with { Record = asRef });

                    // ONVIF agreeing is not proof. Two cameras on this fleet reported the new
                    // keyframe interval while still emitting the old one, which a readback
                    // cannot distinguish from success.
                    if (honoured && flags.Has("verify") && asRef.Uri is { Length: > 0 })
                    {
                        Console.WriteLine("   verify   watching the stream...");

                        try
                        {
                            var m = await GopProbe.MeasureAsync(
                                new Uri(asRef.Uri), cam.Username, pass, TimeSpan.FromSeconds(20), ct);

                            if (!m.IsUsable)
                            {
                                Console.WriteLine("   !        too few keyframes to measure - try a longer look");
                            }
                            else
                            {
                                var target = effectiveGop is { } g && m.Fps > 0 ? g / m.Fps : 0;
                                var off = target > 0 && Math.Abs(m.AverageGop - target) > target * 0.15;

                                Console.WriteLine($"   on wire  {m.AverageGop:0.00}s average keyframe spacing " +
                                                  $"({m.Fps:0.#} fps, {m.Keyframes} keyframes)");

                                if (off)
                                {
                                    ignored++;
                                    changed--;
                                    Console.WriteLine($"   !        ONVIF reports {asRef.GopSeconds:0.0}s but the " +
                                                      $"stream is sending {m.AverageGop:0.00}s. The camera stored " +
                                                      "the setting\n            without applying it - it may need a " +
                                                      "reboot, or the change may only be possible in its web UI.");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            Console.WriteLine($"   !        could not verify on the wire: {ex.Message.Trim()}");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                failed++;
                Console.WriteLine($"   FAILED   {ex.Message.Trim()}");
            }
        }

        if (apply)
        {
            config.Save();
            Console.WriteLine($"\n{changed} camera(s) updated, {ignored} accepted-but-ignored, {failed} failed.");

            if (ignored > 0)
                Console.WriteLine("""
                    An 'accepted-but-ignored' camera returned no SOAP fault and then did not do it. Two shapes:
                      - it reports the old value back, so its ONVIF encoder config is read-only; or
                      - it reports the new value but keeps streaming the old one, so it stored the
                        setting without applying it and may need a reboot.
                    Either way the fix is that camera's own web UI. Add --verify to catch the second
                    kind - a readback alone cannot tell it from success.
                    """);

            if (changed > 0)
                Console.WriteLine("Restart 'run' to pick up the new settings - an open RTSP session keeps " +
                                  "streaming at whatever it negotiated.");
        }
        else
        {
            Console.WriteLine("\nRe-run with --apply to write these to the cameras.");
        }

        return failed + ignored > 0 ? 1 : 0;
    }

    private static int? ParseFlagInt(Flags flags, string name) =>
        flags.Value(name) is { } v && int.TryParse(v, out var n) ? n : null;

    /// <summary>
    /// Validates the file, then actually connects - because every interesting failure on this
    /// fleet was one the file could not have predicted.
    ///
    /// The codec comparison is the most valuable line here. Media1 has no legal H265 value, so
    /// firmware reports an HEVC encoder as H264; believing it routes HEVC into the H.264
    /// depacketiser and produces clips that look fine until something tries to decode them.
    /// The SDP is what the camera is about to send, so it is the only answer that counts.
    /// </summary>
    private static async Task<int> CheckAsync(string? which, CancellationToken ct)
    {
        var config = CamWatchConfig.Load();

        Console.WriteLine($"Config: {CamWatchConfig.ResolvePath()}");

        var problems = config.Validate();
        Console.WriteLine(problems.Count == 0
            ? "  file is valid\n"
            : $"  {problems.Count} problem(s):\n" + string.Join("\n", problems.Select(p => "    ! " + p)) + "\n");

        Console.WriteLine($"Storage root: {config.Storage.Root}");
        ReportFreeSpace(config);

        var targets = which is null
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (which is not null && targets.Count == 0) return NotFound(config, which);

        Console.WriteLine($"\nConnecting to {targets.Count} camera(s)...\n");

        var healthy = 0;

        foreach (var cam in targets)
        {
            Console.WriteLine($"-- {cam.Display}  {cam.Host}");
            var ok = true;

            var pass = cam.Password.Reveal(w => Console.WriteLine($"   ! password: {w}"));
            if (pass is null)
            {
                Console.WriteLine($"   ! run 'config passwd {cam.Id}'");
                continue;
            }

            // ONVIF
            try
            {
                var dev = new OnvifDevice(cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);
                var info = await dev.GetDeviceInformationAsync(ct);
                Console.WriteLine($"   onvif    ok  {info.GetValueOrDefault("Manufacturer", "?")} " +
                                  $"{info.GetValueOrDefault("Model", "?")}  fw {info.GetValueOrDefault("FirmwareVersion", "?")}");
            }
            catch (Exception ex)
            {
                ok = false;
                Console.WriteLine($"   onvif    FAILED  {ex.Message.Trim()}");
            }

            // RTSP - and, more to the point, what the wire format really is.
            if (cam.Record?.Uri is { Length: > 0 } uri)
            {
                try
                {
                    using var client = new RtspClient(new Uri(uri), cam.Username, pass);
                    await client.ConnectAsync(ct);

                    var video = (await client.DescribeAsync(ct)).FirstOrDefault(m => m.IsVideo);
                    await client.TeardownAsync(CancellationToken.None);

                    if (video is null)
                    {
                        ok = false;
                        Console.WriteLine("   rtsp     FAILED  no video media in the SDP");
                    }
                    else
                    {
                        var wire = video.Codec ?? "?";
                        var declared = cam.Record.Codec ?? "?";
                        var agrees = Normalise(wire) == Normalise(declared);

                        Console.WriteLine($"   rtsp     ok  SDP says {wire}" +
                                          (agrees ? "" : $"  <-- config says {declared}"));

                        if (!agrees)
                        {
                            ok = false;
                            Console.WriteLine("   !        the camera is not sending what ONVIF advertised. " +
                                              "Run 'config rescan' - recording this would produce clips that " +
                                              "only fail when something tries to decode them.");
                        }
                    }
                }
                catch (Exception ex)
                {
                    ok = false;
                    Console.WriteLine($"   rtsp     FAILED  {ex.Message.Trim()}");
                }
            }

            // Events are optional, so a camera without them is reported, not failed.
            Console.WriteLine(cam.EventsUrl is null
                ? "   events   none advertised - this camera cannot trigger motion clips"
                : $"   events   {cam.EventsUrl}");

            if (ok) healthy++;
            Console.WriteLine();
        }

        Console.WriteLine($"== {healthy}/{targets.Count} camera(s) reachable and consistent ==");
        return healthy == targets.Count && problems.Count == 0 ? 0 : 1;
    }

    private static void ReportFreeSpace(CamWatchConfig config)
    {
        try
        {
            var root = System.IO.Path.GetPathRoot(System.IO.Path.GetFullPath(config.Storage.Root));
            if (root is null) return;

            var drive = new DriveInfo(root);
            if (!drive.IsReady) return;

            var freeGb = drive.AvailableFreeSpace / 1024.0 / 1024 / 1024;

            // The two tiers are sized separately because they mean different things. The
            // continuous figure is a floor - it is written whatever happens, so if it does not
            // fit, nothing else matters. The clip figure is a ceiling only a camera triggering
            // non-stop would reach, and real sites land far below it.
            var enabled = config.Cameras.Where(c => c.Enabled).ToList();

            var contMbps = enabled.Where(c => config.ContinuousEnabledFor(c) && c.View is not null)
                .Sum(c => EstimateMbps(c.View));
            var clipMbps = enabled.Where(c => c.EventsUrl is not null).Sum(c => EstimateMbps(c.Record));

            var contTb = contMbps * config.Storage.ContinuousRetentionDays * 86400 / 8 / 1e6;
            var clipTb = clipMbps * config.Storage.RetentionDays * 86400 / 8 / 1e6;

            Console.WriteLine($"  free space   {freeGb:0.0} GB on {drive.Name}  (floor {config.Storage.MinFreeGb} GB)");
            Console.WriteLine($"  continuous   {contMbps:0.0} Mbps -> ~{contTb:0.00} TB held at " +
                              $"{config.Storage.ContinuousRetentionDays} days   (written whatever happens)");
            Console.WriteLine($"  clips        up to {clipMbps:0.0} Mbps -> ~{clipTb:0.00} TB at " +
                              $"{config.Storage.RetentionDays} days   (only if every camera triggered constantly)");

            if (contTb * 1024 > freeGb)
                Console.WriteLine("  !            the continuous tier alone does not fit. Lower " +
                                  "storage.continuousRetentionDays,\n" +
                                  "               turn it off on some cameras, or lower their substream bitrates " +
                                  "with 'config tune'.");
            else if ((contTb + clipTb) * 1024 > freeGb)
                Console.WriteLine("  .            the continuous tier fits; the clip ceiling on top of it does not. " +
                                  "Usually fine -\n               that ceiling assumes constant motion - but " +
                                  "retention will be doing real work.");
        }
        catch
        {
            // Free space is a courtesy, not a precondition; a UNC path or an unmounted volume
            // must not stop the rest of the check running.
        }
    }

    /// <summary>
    /// The camera's own configured bitrate when it reported one - that is the cap it will
    /// actually write to, so it beats any estimate. Falls back to a pixel-rate rule of thumb
    /// calibrated against the surveyed fleet, where 4K at 6 fps runs 4-8 Mbps.
    /// </summary>
    private static double EstimateMbps(ProfileRef? p)
    {
        if (p is null) return 0;
        if (p.Bitrate > 0) return p.Bitrate / 1000.0;
        if (p.Width <= 0 || p.Fps <= 0) return 0;

        var pixelsPerSecond = (double)p.Width * p.Height * p.Fps;
        var bitsPerPixel = p.Codec?.Contains("265") == true ? 0.06 : 0.10;
        return pixelsPerSecond * bitsPerPixel / 1e6;
    }

    // ------------------------------------------------------------------ plumbing

    private static CamWatchConfig LoadOrInit()
    {
        if (CamWatchConfig.Exists()) return CamWatchConfig.Load();

        var path = CamWatchConfig.ResolvePath();
        Console.WriteLine($"No config yet; creating {path}");

        var config = new CamWatchConfig();
        config.Save(path);
        return config;
    }

    private static void Replace(CamWatchConfig config, CameraConfig cam)
    {
        var i = config.Cameras.FindIndex(c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) config.Cameras[i] = cam;
        else config.Cameras.Add(cam);
    }

    private static int NotFound(CamWatchConfig config, string which)
    {
        Console.Error.WriteLine($"No camera matching '{which}'.");
        if (config.Cameras.Count > 0)
            Console.Error.WriteLine("Configured: " + string.Join(", ", config.Cameras.Select(c => c.Id)));
        return 1;
    }

    private static string Need(List<string> words, int index, string what) =>
        words.Count > index ? words[index] : throw new ArgumentException($"missing <{what}>");

    private static string? Opt(List<string> words, int index) => words.Count > index ? words[index] : null;

    private static int Int(string v) =>
        int.TryParse(v, out var n) ? n : throw new ArgumentException($"'{v}' is not a number");

    private static double Dbl(string v) =>
        double.TryParse(v, out var n) ? n : throw new ArgumentException($"'{v}' is not a number");

    private static bool Bool(string v) => v.ToLowerInvariant() is "1" or "true" or "yes" or "on";

    private static string Normalise(string codec) =>
        codec.ToUpperInvariant().Replace("HEVC", "H265").Replace(".", "").Replace("-", "");

    private static string Trim(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";

    /// <summary>
    /// Just enough flag parsing for <c>--name "Front gate"</c> and <c>--machine</c>. A real
    /// parser is a dependency, and this file needs six flags.
    /// </summary>
    private sealed class Flags
    {
        public List<string> Positional { get; } = [];
        private readonly Dictionary<string, string> _values = new(StringComparer.OrdinalIgnoreCase);

        public Flags(string[] args)
        {
            for (var i = 0; i < args.Length; i++)
            {
                if (!args[i].StartsWith("--")) { Positional.Add(args[i]); continue; }

                var name = args[i][2..];
                var takesValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");

                _values[name] = takesValue ? args[++i] : "";
            }
        }

        public bool Has(string name) => _values.ContainsKey(name);
        public string? Value(string name) => _values.TryGetValue(name, out var v) && v.Length > 0 ? v : null;
    }
}

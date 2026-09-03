
namespace OpenTrueView.Probe;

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
            "reset" => Reset(Need(rest, 2, "camera, 'defaults' or 'storage'"), flags),
            "order" => Order(rest.Skip(2).ToList()),
            "rescan" => await RescanAsync(Opt(rest, 2) ?? "all", ct),
            "tune" => await TuneAsync(Opt(rest, 2) ?? "all", flags, ct),
            "check" => await CheckAsync(Opt(rest, 2), flags, ct),
            "time" => await TimeAsync(Opt(rest, 2) ?? "all", flags, ct),
            "ai" => await AiCommands.RunAsync(args, ct),
            "ddns" => await DdnsCommands.RunAsync(args[2..], ct),
            var other => Unknown(other)
        };
    }

    private static int Unknown(string verb)
    {
        Console.Error.WriteLine($"Unknown config command '{verb}'.\n");
        Usage();
        return 2;
    }

    public static void Usage()
    {
        Console.WriteLine("""
          config init [--local]                 create a config file
          config path                           print which config file is in use
          config add <host> [user] [pass]       probe a camera and add it  [--name "Front gate"] [--id x] [--machine]
          config add-subnet <192.168.20> [u] [p]  scan a /24 and add every camera that answers
          config list                           one line per camera
          config show <camera>                  everything known about one camera
          config set <key> <value>              site setting, e.g. storage.retentionDays 45
          config set <camera> <key> <value>     per-camera setting, e.g. gate preRoll 15
          config set <camera> motionIgnore "x,y,w,h[;x,y,w,h]"
                                                parts of the picture pixel detection leaves
                                                alone, as fractions of the frame. Aim it with
                                                'motion <camera> --map'.  '-' clears it
          config reset <camera>                 empty a camera's overrides so it follows the
                                                site again. Its audio setting and its detection
                                                zone are kept - neither inherits from anything
          config reset defaults|storage         put the site defaults or the retention policy
                                                back to what OpenTrueView ships with. Both are a
                                                dry run until  --apply
          config passwd <camera> [pass]         re-enter a camera's password  [--machine]
                                                --env VAR names an environment variable to read it
                                                from, which is how to hold a password off Windows
                                                where there is no DPAPI  [--plaintext to mean it]
          config passwd <camera|all> --rescope machine|user
                                                move stored passwords between DPAPI scopes without
                                                retyping them. Machine scope is what a recorder
                                                starting at boot needs, because it runs as SYSTEM;
                                                it also means they open for anything on this host.
                                                A dry run until  --apply
          config enable|disable <camera>        take a camera in or out of service
          config order <camera> <n>             move a camera in the running order the pages use
          config remove <camera>                forget a camera
          config rescan [camera|all]            re-read profiles after changing camera settings
          config tune <camera|all> [--gop auto] [--fps N] [--bitrate N] [--stream main|sub]
                                                write frame rate / keyframe interval / bitrate
                                                to the camera itself  (--apply to act, --verify to
                                                confirm on the wire afterwards)
          config check [camera] [--wire]         validate the file, then actually connect
                                                --wire also measures keyframes on the stream itself
          config time [camera|all] [--apply]    read every camera's clock; point them at an NTP
                                                server  [--server host] [--tz POSIX-TZ]
                                                --manual sets the clock by hand instead, for
                                                cameras whose own NTP client is broken
          config time <camera> --history        every reading ever taken of that clock, which is
                                                what places footage against the camera's own time
                                                [--days n] [--at "yyyy-MM-dd HH:mm:ss"]
        """);

        AiCommands.Usage();

        Console.WriteLine("""
          config ddns                           is a dynamic-DNS hostname being kept pointed at
                                                this site, and is the record right now
          config ddns --host <name> --user <u>  set it up - the recorder then keeps the record
                                                current  [--url <endpoint>] for any dyndns2
                                                provider; Dynu's is the default
          config ddns --try                     send one update now, to prove the credential
          config ddns --off                     stop keeping it current
        """);
    }

    // ------------------------------------------------------------------ init / path

    private static int Init(Flags flags)
    {
        var path = flags.Has("local")
            ? System.IO.Path.GetFullPath("opentrueview.json")
            : Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG") is { Length: > 0 } p
                ? System.IO.Path.GetFullPath(p)
                : OpenTrueViewConfig.InstalledPath;

        if (File.Exists(path))
        {
            Console.WriteLine($"Config already exists: {path}");
            Console.WriteLine("Nothing changed. Use 'config add <host>' to add cameras.");
            return 0;
        }

        var config = new OpenTrueViewConfig();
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
        var path = OpenTrueViewConfig.ResolvePath();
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
        if (added?.Camera is not { } cam) return 1;

        config.Save();

        // After the save, never before: an entry recording something that did not reach disk is
        // worse than no entry. The settings page has written this since the log was built and
        // this command never has - see SiteEvents.
        SiteEvents.CameraAdded(Actor.AtTheConsole(), cam, added.Updated);

        Console.WriteLine($"\nSaved to {OpenTrueViewConfig.ResolvePath()}");
        WarnIfTheBootEntryCouldNotOpenThem(config, cam.Id);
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
        var addedIds = new List<string>();
        var added = new List<ProvisionResult>();
        var failed = new List<string>();

        foreach (var hit in hits)
        {
            var address = hit.Address.ToString();
            Console.WriteLine($"-- {address}");

            try
            {
                if (await ProbeAndBuildAsync(config, address, u, p, flags, ct) is { Camera: { } built } got)
                {
                    ok++;
                    addedIds.Add(built.Id);
                    added.Add(got);
                }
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

        // One entry per camera even though the save is one, because the log's unit is the camera:
        // "when did cam-31 arrive" is the question it will be asked, and a single line naming a
        // subnet cannot answer it. Written after the save for the same reason as `config add`.
        foreach (var got in added)
            SiteEvents.CameraAdded(Actor.AtTheConsole(), got.Camera!, got.Updated);

        Console.WriteLine($"== Added {ok} camera(s), {failed.Count} skipped ==");
        foreach (var f in failed) Console.WriteLine($"  {f}");

        if (failed.Count > 0)
            Console.WriteLine("\nSkipped hosts are usually a different login. Add them individually:\n" +
                              "  config add <ip> <user> <pass>");

        Console.WriteLine($"\nSaved to {OpenTrueViewConfig.ResolvePath()}. Review with 'config list', then 'config check'.");

        // Once for the whole sweep, not once per camera. See WarnIfTheBootEntryCouldNotOpenThem.
        WarnIfTheBootEntryCouldNotOpenThem(config, addedIds.ToArray());
        return 0;
    }


    /// <summary>
    /// Says so when a password has just been written in a scope the recorder's own start-up entry
    /// could not read.
    ///
    /// <para>Every path that writes one calls this, because writing one is the moment the answer
    /// can change - see <see cref="Autostart.PasswordScopeWarning"/> for why the question is asked
    /// here rather than left to whoever next runs <c>autostart</c>.</para>
    ///
    /// <para>Takes a list rather than a camera so that <c>add-subnet</c> says it <b>once</b>.
    /// Fourteen copies of the same six-line warning is the crying-wolf shape this file already
    /// rejects elsewhere, and the remedy for fourteen cameras is one command rather than fourteen.</para>
    ///
    /// <para>Rendered by <see cref="AutostartCommand"/>'s own renderer rather than by a second
    /// copy of it here: the message mixes paragraphs with a command that must survive intact, and
    /// the rule about which of those may be re-wrapped is exactly the sort of thing that is right
    /// in both copies until it is not.</para>
    /// </summary>
    private static void WarnIfTheBootEntryCouldNotOpenThem(OpenTrueViewConfig config, params string[] ids)
    {
        var userScoped = Autostart.UserScopedAmong(config, ids);

        var warning = Autostart.PasswordScopeWarning(
            userScoped,
            Autostart.OtherScopes(config, ids),
            Autostart.BootEntryHere());

        if (warning is not null) Console.WriteLine($"\n{AutostartCommand.Marked("!", warning)}\n");
    }

    /// <summary>
    /// The shared body of both add paths: probe, choose the two streams, write the entry.
    /// Re-adding a camera that is already configured updates it in place and keeps its id,
    /// so re-running add-subnet after fixing a camera's settings is safe rather than
    /// duplicating the fleet.
    ///
    /// <para>Returns the whole <see cref="ProvisionResult"/> rather than just the camera, because
    /// the audit entry needs to know whether this was an add or a refresh - and the one place that
    /// knows is here. Null is a host that could not be added.</para>
    /// </summary>
    private static async Task<ProvisionResult?> ProbeAndBuildAsync(
        OpenTrueViewConfig config, string host, string user, string pass, Flags flags, CancellationToken ct)
    {
        // The same code the settings page adds cameras with. A UI that built its own entries
        // would eventually pick a different record profile than this does, and that failure
        // surfaces months later as a camera that recorded the wrong stream.
        var result = await CameraProvision.AddAsync(
            config, host, user, pass, flags.Value("id"), flags.Value("name"), flags.Has("machine"),
            flags.Has("plaintext"), ct);

        if (result.Camera is not { } cam)
        {
            Console.WriteLine($"   {result.Failure} - not added");

            // The notes carry the remedy when the failure is a refused password, and they used to
            // be printed only on the success path - so the one failure that names its own fix was
            // the one that reported nothing but a sentence.
            foreach (var note in result.Notes) Console.WriteLine($"   {note}");
            return null;
        }

        Console.WriteLine($"   {(result.Updated ? "updated" : "added")} '{cam.Id}'  {cam.Name}");
        Console.WriteLine($"   record   {cam.Record!.Name}: {cam.Record.Summary}");
        Console.WriteLine($"   view     {(cam.View is null ? "(none)" : $"{cam.View.Name}: {cam.View.Summary}")}");
        Console.WriteLine($"   events   {cam.EventsUrl ?? "(none advertised - this camera cannot trigger clips)"}");
        Console.WriteLine($"   password {cam.Password.Describe()}");

        foreach (var note in result.Notes) Console.WriteLine($"   note     {note}");

        return result;
    }

    // ------------------------------------------------------------------ list / show

    private static int List()
    {
        var config = OpenTrueViewConfig.Load();

        if (config.Cameras.Count == 0)
        {
            Console.WriteLine("No cameras configured yet.\n  config add <host>\n  config add-subnet <192.168.20>");
            return 0;
        }

        Console.WriteLine($"{config.Cameras.Count} camera(s) in {OpenTrueViewConfig.ResolvePath()}\n");
Console.WriteLine($"   # {"ID",-14} {"NAME",-24} {"HOST",-16} {"MAIN (clips)",-22} {"SUB (continuous)",-20} EVENTS");

        double contMbps = 0;

        // Not sorted. The list order *is* the display order, everywhere - see OpenTrueViewConfig.Cameras.
        // This line used to order by id, which made the CLI disagree with all five other surfaces
        // the moment anybody renamed a camera or reached cam-10.
        var position = 0;

        foreach (var c in config.Cameras)
        {
            position++;
            var mark = c.Enabled ? " " : "-";
            var rec = c.Record is null ? "(none)" : $"{c.Record.Width}x{c.Record.Height} {c.Record.Codec}";

            var on = config.ContinuousEnabledFor(c);
            var view = c.View is null
                ? on ? "(no substream!)" : "(none)"
                : on ? $"{c.View.Width}x{c.View.Height}" : $"{c.View.Width}x{c.View.Height} off";

            var ev = c.EventsUrl is null ? "no" : "yes";

            if (c.Enabled && on && c.View is not null) contMbps += EstimateMbps(c.View);

            Console.WriteLine($"{mark}{position,2} {c.Id,-14} {Trim(c.Name, 24),-24} {c.Host,-16} {rec,-22} {view,-20} {ev}");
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
        var config = OpenTrueViewConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        var opts = config.ClipOptionsFor(cam, config.OutputDirectoryFor(cam, DateTime.Now));

        Console.WriteLine($"{cam.Id}   {cam.Name}");
        Console.WriteLine($"  host          {cam.Host}   {(cam.Enabled ? "enabled" : "DISABLED")}");
        if (cam.Mac is { Length: > 0 }) Console.WriteLine($"  mac           {cam.Mac}");
        Console.WriteLine($"  onvif         {cam.DeviceServiceUrl ?? "(unresolved)"}");

        // Where to go for the six things OpenTrueView cannot change on this fleet - encoder settings
        // on four Reolinks and .45, sensitivity on .26, a zone on .23, and the Reolinks' clocks.
        if (CameraWeb.UrlFor(cam) is { } ui) Console.WriteLine($"  its own UI    {ui}");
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

        if (cam.Tuning?.MotionIgnore is { Length: > 0 } zone)
        {
            var mask = Mask.Build(zone, 160, 90);
            Console.WriteLine($"    ignoring    {zone.Length} region(s), watching {mask.WatchedFraction:P0} " +
                              "of the picture   (camera override)");
            foreach (var region in zone)
                Console.WriteLine($"                {region.Format(),-24} {region.Describe()}");
        }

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

    /// <summary>
    /// Forgets a camera. Deliberately leaves its footage alone, and now says what that costs.
    ///
    /// <para>Two things outlive the entry and neither used to be mentioned here. <b>Retention
    /// stops sweeping that tree</b>, because it will only delete a directory whose camera is
    /// configured - the safe half of the alternative, which is deleting evidence as a side effect
    /// of tidying a list, and invisible on disk. And <b>a running recorder goes on recording
    /// it</b> until it is restarted, because the reload deliberately skips a plan whose camera has
    /// gone. Separately each is a decision; together they compound into a folder that grows and
    /// that nothing will ever expire, on a volume the drill says fills on day 15.</para>
    ///
    /// <para>So the old closing line - "delete them from disk if that is what you meant" - was
    /// also advice that cannot fully succeed while a recorder is up: it holds the clip it is
    /// writing open, so the delete fails on exactly the newest file.</para>
    /// </summary>
    private static int Remove(string which)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        // Read before the save, because the question is about the camera being removed and the
        // file is about to stop mentioning it.
        var still = RemovalNotice.For(cam.Id, RecorderHeartbeat.Read(), DateTimeOffset.UtcNow);
        var folder = Path.Combine(config.Storage.Root, cam.Id);

        config.Cameras.Remove(cam);
        config.Save();

        // The settings page has recorded this since the log was built and this command never has -
        // one of five slugs found in that state on 2026-08-23. See SiteEvents.
        SiteEvents.CameraRemoved(Actor.AtTheConsole(), cam);

        Console.WriteLine($"Removed '{cam.Id}' ({cam.Host}).");
        Console.WriteLine($"Its footage stays on disk at {folder}, and retention will no longer");
        Console.WriteLine("expire it - the camera it belongs to is no longer configured.");

        if (!still.StillRecording)
        {
            Console.WriteLine("Delete that folder by hand when you mean to.");
            return 0;
        }

        // "still has it open" rather than a tier list when the heartbeat reports neither, which
        // is a camera armed and writing nothing at this instant - still a camera the recorder is
        // holding, and still one a restart is needed to let go of.
        var writing = still.Writing.Count == 0
            ? "still has this camera open"
            : "is still writing " + string.Join(" and ", still.Writing) + " there";

        Console.WriteLine($"""

              ! The recorder that is running (pid {still.Pid})
                {writing}, and will until it is restarted.
                Adding and removing cameras is not something a running recorder can
                be told about, so everything it writes from now on lands in a folder
                nothing will ever sweep.

                Restart the recorder first, then delete that folder by hand if that
                is what you meant.
              """);

        return 0;
    }

    /// <summary>
    /// Moves a camera in the running order.
    ///
    /// <para>The order the fleet appears in was, until now, the order it was added - which for a
    /// property is an accident of the installer's afternoon rather than anything a person would
    /// choose. The wall, the archive, the review picker and the health page all read the same
    /// list, so moving one entry moves it everywhere; that is the whole point, and it is why the
    /// order lives in the config rather than in a page.</para>
    /// </summary>
    /// <summary>
    /// Put a camera, the site defaults, or the retention policy back where they started.
    ///
    /// <para><c>config set &lt;cam&gt; &lt;key&gt; -</c> has always cleared one override, and the
    /// comment beside it says why: without it there is no way back short of hand-editing the file.
    /// What was missing is the whole block - eight keys typed one at a time, each of which is a
    /// separate chance to forget one - and the settings page grew a button for it, so the CLI
    /// grows the same thing rather than the two surfaces being able to do different things.</para>
    ///
    /// <para><b>A dry run by default</b>, like <c>retention</c>, <c>config tune</c> and
    /// <c>export</c>. Two of the three targets can lose something: a camera's tuning is a set of
    /// decisions somebody made, and the retention clocks going down means the next sweep deletes
    /// footage that has not expired under the policy in force this morning. So it prints what it
    /// would do and <c>--apply</c> does it.</para>
    ///
    /// <para>What it deliberately does not touch is the same list the page leaves alone: audio,
    /// which is a legal decision and inherits from nothing; the detection zone, which describes
    /// one camera's view and whose silent removal would start recording the palm again; the
    /// trigger topics and object classes, which are what a camera says about itself; and the
    /// storage root, because there is no built-in answer to where a site's footage lives.</para>
    /// </summary>
    private static int Reset(string target, Flags flags)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();
        var apply = flags.Has("apply");
        var changes = new List<string>();
        OpenTrueViewConfig updated;

        if (target.Equals("defaults", StringComparison.OrdinalIgnoreCase))
        {
            var b = RecordingDefaults.Block;
            var d = config.Defaults;

            void Say(string what, object? was, object? now)
            {
                if (!Equals(was, now)) changes.Add($"  {what,-16}  {was?.ToString() ?? "unset",-8} -> {now}");
            }

            Say("preroll", d.PreRollSeconds, b.PreRollSeconds);
            Say("postroll", d.PostRollSeconds, b.PostRollSeconds);
            Say("mergewindow", d.MergeWindowSeconds, b.MergeWindowSeconds);
            Say("maxclipminutes", d.MaxClipMinutes, b.MaxClipMinutes);
            Say("segmentminutes", d.SegmentMinutes, b.SegmentMinutes);
            Say("continuous", d.Continuous, b.Continuous);

            updated = config with { Defaults = b };
            Console.WriteLine($"\nSite defaults -> the settings OpenTrueView ships with.\n");
        }
        else if (target.Equals("storage", StringComparison.OrdinalIgnoreCase))
        {
            var s = config.Storage;
            if (s.RetentionDays != StorageOptions.DefaultRetentionDays)
                changes.Add($"  {"clips",-16}  {s.RetentionDays,-8} -> {StorageOptions.DefaultRetentionDays} days");
            if (s.ContinuousRetentionDays != StorageOptions.DefaultContinuousRetentionDays)
                changes.Add($"  {"continuous",-16}  {s.ContinuousRetentionDays,-8} -> {StorageOptions.DefaultContinuousRetentionDays} days");
            if (s.MinFreeGb != StorageOptions.DefaultMinFreeGb)
                changes.Add($"  {"free floor",-16}  {s.MinFreeGb,-8} -> {StorageOptions.DefaultMinFreeGb} GB");

            updated = config with
            {
                Storage = s with
                {
                    RetentionDays = StorageOptions.DefaultRetentionDays,
                    ContinuousRetentionDays = StorageOptions.DefaultContinuousRetentionDays,
                    MinFreeGb = StorageOptions.DefaultMinFreeGb
                }
            };

            Console.WriteLine($"\nRetention policy -> the built-in one. The footage root is not touched:\n" +
                              $"  {s.Root}\n");

            // The half that is not a settings change. Said before the table rather than after it,
            // because it is the reason to read the table.
            if (StorageOptions.DefaultRetentionDays < s.RetentionDays)
                Console.WriteLine($"  ! The next retention sweep would delete every clip between " +
                                  $"{StorageOptions.DefaultRetentionDays} and {s.RetentionDays} days old.");
            if (StorageOptions.DefaultContinuousRetentionDays < s.ContinuousRetentionDays)
                Console.WriteLine($"  ! And every substream segment between " +
                                  $"{StorageOptions.DefaultContinuousRetentionDays} and {s.ContinuousRetentionDays} days old.");
            if (StorageOptions.DefaultRetentionDays < s.RetentionDays ||
                StorageOptions.DefaultContinuousRetentionDays < s.ContinuousRetentionDays)
                Console.WriteLine("    That footage does not come back.\n");
        }
        else
        {
            var cam = config.Find(target);
            if (cam is null)
            {
                Console.Error.WriteLine($"No camera '{target}'. Use a camera id, 'defaults' or 'storage'.");
                return 2;
            }

            var t = cam.Tuning;
            void Had(string what, object? was) { if (was is not null) changes.Add($"  {what,-16}  {was} -> inherit"); }

            Had("preroll", t?.PreRollSeconds);
            Had("postroll", t?.PostRollSeconds);
            Had("mergewindow", t?.MergeWindowSeconds);
            Had("maxclipminutes", t?.MaxClipMinutes);
            Had("segmentminutes", t?.SegmentMinutes);
            Had("continuous", t?.Continuous);
            Had("motionmode", t?.MotionMode);
            Had("motionthreshold", t?.MotionThreshold);

            // Emptied, not filled with the site's current numbers. The two look identical today
            // and are different futures: an emptied field follows a later change to the site
            // default and a copied one never does again.
            var newCam = cam with
            {
                Tuning = new RecordingOverrides
                {
                    RecordAudio = t?.RecordAudio,
                    MotionIgnore = t?.MotionIgnore
                }
            };

            // An empty override block is noise in the file, the same as it is after a 'set - '.
            if (newCam.Tuning is { IsEmpty: true }) newCam = newCam with { Tuning = null };

            Replace(config, newCam);
            updated = config;

            Console.WriteLine($"\n{cam.Display} -> the site defaults.\n");

            if (t?.MotionIgnore is { Length: > 0 } zone)
                Console.WriteLine($"  Keeping its detection zone ({zone.Length} region(s)) - that is a statement\n" +
                                  $"  about this camera's view, not a departure from a site default.\n");
            if (t?.RecordAudio is not null)
                Console.WriteLine("  Keeping its audio setting - audio inherits from nothing, by design.\n");
        }

        if (changes.Count == 0)
        {
            Console.WriteLine("  Already there - nothing to reset.\n");
            return 0;
        }

        foreach (var line in changes) Console.WriteLine(line);

        if (!apply)
        {
            Console.WriteLine($"\n  Dry run. Add --apply to write it.\n");
            return 0;
        }

        var problems = updated.Validate();
        if (problems.Count > 0)
        {
            foreach (var p in problems) Console.Error.WriteLine($"ERROR: {p}");
            return 1;
        }

        updated.Save();
        Console.WriteLine($"\n  Written to {OpenTrueViewConfig.ResolvePath()}");
        NoteIfRecording();
        return 0;
    }

    private static int Order(List<string> words)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();

        if (words.Count == 0)
        {
            Console.WriteLine($"\nThe running order in {OpenTrueViewConfig.ResolvePath()}:\n");

            var n = 0;
            foreach (var c in config.Cameras)
                Console.WriteLine($"  {++n,2}  {c.Id,-14}  {Trim(c.Name, 30)}");

            Console.WriteLine("""

                  This is the order the wall, the archive, the review picker and the health page
                  all show. To change it:

                    config order <camera> <n>      put that camera at position n

                """);
            return 0;
        }

        if (config.Find(words[0]) is not { } camera) return NotFound(config, words[0]);

        if (words.Count < 2 || !int.TryParse(words[1], out var position))
        {
            Console.Error.WriteLine($"Where to? 'config order {camera.Id} 1' puts it first, " +
                                    $"'config order {camera.Id} {config.Cameras.Count}' puts it last.");
            return 2;
        }

        var was = config.Cameras.IndexOf(camera) + 1;
        config.MoveCamera(camera, position).Save();

        var after = OpenTrueViewConfig.Load().Cameras;
        var now = after.FindIndex(c => c.Id == camera.Id) + 1;

        // Only when it actually moved. The page has the same guard and for the same reason: an
        // order that did not change is not a thing that was done to this site.
        if (was != now) SiteEvents.CamerasReordered(Actor.AtTheConsole(), after.Select(c => c.Id));

        Console.WriteLine(was == now
            ? $"'{camera.Id}' was already at {now}."
            : $"'{camera.Id}' moved from {was} to {now} of {config.Cameras.Count}.");

        Console.WriteLine("The wall, the archive, the review picker and the health page all follow this.");
        return 0;
    }

    /// <summary>
    /// <c>config enable</c> and <c>config disable</c>, which are the same edit as
    /// <c>config set &lt;camera&gt; enabled &lt;bool&gt;</c> and until 2026-08-24 behaved
    /// differently from it.
    ///
    /// <para>That path ends in <see cref="NoteIfRecording(string?, string?)"/> and this one ended
    /// in nothing, so <b>two spellings of one edit on one surface</b> disagreed about whether a
    /// running recorder had been told - the drift this project has now found between the console
    /// and the settings page three times, arriving between two verbs in the same file. This is the
    /// worse of the two to be silent on, because <c>disable</c> reads as an instruction that took
    /// effect rather than as a setting that was stored.</para>
    /// </summary>
    private static int SetEnabled(string which, bool enabled)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        // Only when it actually moved, the same guard 'config order' makes: disabling a camera
        // that is already disabled is not a thing that was done to this site, and an audit trail
        // that records it twice is one somebody learns to skim.
        if (cam.Enabled == enabled)
        {
            Console.WriteLine($"{cam.Id} is already {(enabled ? "enabled" : "disabled")}.");
            return 0;
        }

        var updated = cam with { Enabled = enabled };
        Replace(config, updated);
        config.Save();

        SiteEvents.CameraInService(Actor.AtTheConsole(), updated);

        Console.WriteLine($"{cam.Id} is now {(enabled ? "enabled" : "disabled")}.");

        // Said only on the way out, because it is the half nothing anywhere has ever mentioned and
        // it is the difference between this and 'config remove'. A removed camera's tree stops
        // being swept and sits there for ever; a disabled camera is still configured, so retention
        // keeps expiring footage that nothing will replace - and a fortnight later there is
        // nothing left to find.
        if (!enabled)
            Console.WriteLine(
                "Its footage stays on disk and retention goes on expiring it on the ordinary clock, " +
                $"\nso in {config.Storage.RetentionDays} day(s) there will be none of it left.");

        NoteIfRecording("enabled", cam.Id);
        return 0;
    }

    private static int Passwd(string which, string? given, Flags flags)
    {
        if (flags.Has("rescope")) return Rescope(which, flags);

        var config = OpenTrueViewConfig.Load();
        var cam = config.Find(which);
        if (cam is null) return NotFound(config, which);

        Secret? secret;

        if (flags.Has("env"))
        {
            // No prompt on this path: --env stores the *name* of a variable, so asking for the
            // password and then discarding it is a masked prompt that teaches the operator their
            // typing mattered when it did not. This is the documented way to hold a password off
            // Windows, so it is the path that has to be pleasant.
            secret = Secret.FromEnv(flags.Value("env")!);
        }
        else
        {
            // The empty-password case is real: the four Reolinks ship with admin and no password,
            // and an empty CAM_PASS env var reads back as unset on Windows, so it has to be
            // possible to say "empty" by pressing Enter and mean it.
            var pass = given ?? Credentials.PromptMasked($"New password for {cam.Display} (Enter for none): ");

            // Null means it would have had to be written in the clear and nobody said so. Nothing
            // is saved in that case: the config keeps whatever it had, which is the direction that
            // can be undone.
            secret = Secret.Protect(pass, flags.Has("machine"),
                w => Console.WriteLine($"warning: {w}"), flags.Has("plaintext"));

            if (secret is null)
            {
                Console.Error.WriteLine($"\nERROR: {cam.Id}'s password was not changed.");
                return 1;
            }
        }

        // The lock is taken AFTER the prompt rather than around it. A masked prompt is a person
        // typing, and holding a cross-process lock for as long as somebody takes to choose a
        // password would stall the settings page and every other console on the site.
        //
        // So what lands is the secret alone, spliced into a config re-read under the lock -
        // anything else edited while the prompt was open survives, which writing the whole config
        // read before the prompt would silently have undone.
        var stored = ConfigWriter.Update<OpenTrueViewConfig?>(fresh =>
        {
            if (fresh.Find(cam.Id) is not { } current) return (null, null);

            Replace(fresh, current with { Password = secret });
            return (fresh, fresh);
        });

        if (stored is null)
        {
            Console.Error.WriteLine(
                $"\nERROR: '{cam.Id}' was removed while that password was being entered, " +
                "so nothing was changed.");
            return 1;
        }

        Console.WriteLine($"Updated {cam.Id}: password {secret.Describe()}");
        WarnIfTheBootEntryCouldNotOpenThem(stored, cam.Id);
        return 0;
    }

    /// <summary>
    /// Moves a stored password between DPAPI scopes without anybody typing it again.
    ///
    /// <para><b>Why this had to exist.</b> A recorder that starts at boot runs as SYSTEM, before
    /// anybody logs in, and a <c>dpapi-user</c> secret only opens for the account that wrote it -
    /// so on a fleet like this one, arming the boot entry means moving fourteen passwords to
    /// machine scope first. The only way to do that with <c>config passwd --machine</c> is to
    /// type all fourteen in again, which is both tedious and the wrong shape: it puts a password
    /// back through a keyboard, a shell history and a person's memory in order to change how it
    /// is wrapped.</para>
    ///
    /// <para><b>The plaintext never leaves this process.</b> It is decrypted under the scope it
    /// has, re-encrypted under the scope asked for, and written back. It is never prompted for,
    /// never printed and never passed as an argument - which is more than can be said for typing
    /// it again.</para>
    ///
    /// <para><b>It is a real widening and it is reported as one.</b> A machine-scoped secret opens
    /// for anything running on this host, not only for the recorder. That is the trade the boot
    /// entry costs, so this is a dry run until <c>--apply</c> and it says what it is about to do
    /// per camera - and it goes both ways, because a site that changes its mind should not have to
    /// find fourteen passwords to change it back.</para>
    /// </summary>
    private static int Rescope(string which, Flags flags)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();

        var toMachine = flags.Value("rescope") switch
        {
            "machine" => true,
            "user" => false,
            var other => throw new ArgumentException(
                $"--rescope takes 'machine' or 'user', not '{other ?? "(nothing)"}'.")
        };

        if (!OperatingSystem.IsWindows())
        {
            Console.Error.WriteLine(
                "\nDPAPI scopes are a Windows idea. Off Windows a password is held in an\n" +
                "environment variable - 'config passwd <camera> --env VAR'.\n");
            return 1;
        }

        var targets = which is "all"
            ? config.Cameras.ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (targets.Count == 0) return NotFound(config, which);

        var want = toMachine ? "dpapi-machine" : "dpapi-user";
        var apply = flags.Has("apply");

        var changed = 0;
        var skipped = 0;
        var failed = 0;

        Console.WriteLine();

        foreach (var cam in targets)
        {
            var enc = cam.Password.Enc;

            if (enc == want)
            {
                Console.WriteLine($"  {cam.Id,-8} already {want}");
                skipped++;
                continue;
            }

            // env is a deliberate arrangement and plain is either an empty password or somebody
            // who said they meant it. Neither is a DPAPI blob and neither is this command's to
            // reinterpret - quietly encrypting a vault-injected variable would break the install
            // that chose it.
            if (enc is "env" or "plain")
            {
                Console.WriteLine($"  {cam.Id,-8} left alone - {cam.Password.Describe()}");
                skipped++;
                continue;
            }

            // The one thing that must not happen is losing a secret nobody can retype. If it will
            // not open, nothing is written for that camera and the run carries on.
            var plain = cam.Password.Reveal(w => Console.Error.WriteLine($"  {cam.Id,-8} {w}"));

            if (plain is null)
            {
                Console.WriteLine($"  {cam.Id,-8} NOT CHANGED - could not be read under this account");
                failed++;
                continue;
            }

            var moved = Secret.Protect(plain, toMachine, w => Console.Error.WriteLine($"  {cam.Id,-8} {w}"));

            if (moved is null)
            {
                Console.WriteLine($"  {cam.Id,-8} NOT CHANGED - re-encryption refused");
                failed++;
                continue;
            }

            Console.WriteLine($"  {cam.Id,-8} {enc} -> {want}");
            changed++;

            if (!apply) continue;

            Replace(config, cam with { Password = moved });

            EventLog.Write(EventLog.CameraPasswordSet, Actor.AtTheConsole(), cam.Id,
                $"re-scoped from {enc} to {want} - the password itself is unchanged");
        }

        if (apply && changed > 0) config.Save();

        Console.WriteLine();
        Console.WriteLine($"  {changed} to change, {skipped} already right or not DPAPI, {failed} refused.");

        if (failed > 0)
            Console.WriteLine(
                "\n  A password that will not open here cannot be re-wrapped. Re-enter those with\n" +
                "  'config passwd <camera>' as the account that saved them.");

        if (changed == 0) { Console.WriteLine(); return failed > 0 ? 1 : 0; }

        if (!apply)
        {
            Console.WriteLine($"""

                  Nothing written. Add --apply to do it.

                  {(toMachine
                      ? "Machine scope means these passwords open for anything running on this host,\n" +
                        "  not only for the recorder. That is what a recorder starting at boot needs,\n" +
                        "  because it runs as SYSTEM before anybody has logged in."
                      : "User scope means these passwords open only for the account that writes them\n" +
                        "  now. A recorder starting at boot runs as SYSTEM and will not be able to\n" +
                        "  read them - check 'autostart' afterwards.")}
                """);
        }
        else
        {
            Console.WriteLine($"""

                  Written. The password values are unchanged - only how they are wrapped.

                  A running recorder already holds what it read at start-up, so nothing needs
                  restarting for this. {(toMachine ? "'autostart --install' will now accept the boot entry." : "")}
                """);
        }

        Console.WriteLine();
        return failed > 0 ? 1 : 0;
    }

    /// <summary>
    /// <c>config set</c>, in both its forms. Two words is a site setting, three is a camera
    /// setting - which reads naturally and avoids a flag nobody would remember.
    /// </summary>
    private static int Set(List<string> words)
    {
        // Held for the whole of this verb, so the load and the save cannot be split by a
        // settings-page save landing between them. Without it this is refused rather than
        // losing anything - which is safe, and is not the same as right.
        using var _lock = ConfigWriter.Hold();

        var config = OpenTrueViewConfig.Load();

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
                                  recordAudio     record this camera's sound as well as its
                                                  picture. Off unless set, per camera, and no
                                                  site default - several states are two-party
                                                  consent, so it is a decision per camera
                                  listenAudio     let somebody listen to this camera live. Off
                                                  unless set, per camera, no site default - and
                                                  separate from recordAudio, because listening
                                                  keeps nothing and recording keeps everything
                                  talkAudio       let somebody talk through this camera's
                                                  speaker. Off unless set, per camera, no site
                                                  default - the only setting that puts sound INTO
                                                  the property. 'audio' says which cameras can
                                  ptzControl      let somebody move this camera. Off unless set,
                                                  per camera, no site default - the other setting
                                                  that acts on the property rather than watching
                                                  it. 'ptz' says which cameras have a motor
                                  ptzPower        1-10, how hard a nudge pushes this camera.
                                                  5 is the built-in and is what every move did
                                                  before this setting existed; 1 is the
                                                  gentlest. '-' returns it to 5
                                  objectClasses   e.g. Human,Vehicle   ('any' to clear)
                                  triggerTopics   e.g. CrossLineDetection   ('auto' to clear)
                                  aiMode          off | observe | gate. What the outside
                                                  classifier does here. Off unless set, per
                                                  camera, and no site default - 'gate' is the
                                                  only setting that can stop a clip being
                                                  recorded. See 'config ai'

                    A value of '-' returns a camera setting to the site default.
                    Camera frame rate, GOP and bitrate are not set here - they live on the
                    camera. Use 'config tune' to change them.
                    """);
                return 2;
        }
    }

    private static int SetSite(OpenTrueViewConfig config, string key, string value)
    {
        OpenTrueViewConfig updated;

        // The table is the vocabulary, not just an annotation on it. Checking it here means a
        // case added to the switch below is unreachable until LiveTunable knows what that key
        // does to a running recorder - which is the only way three surfaces stay in step without
        // somebody remembering to keep them there. See LiveTunable.
        if (!LiveTunable.Keys.ContainsKey(key)) return UnknownKey(key);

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

        SiteEvents.StorageChanged(Actor.AtTheConsole(), config, updated);

        if (key.Equals("defaults.preRoll", StringComparison.OrdinalIgnoreCase))
            Console.WriteLine("Remember the GOP: a clip can only start on a keyframe, so the real reach back " +
                              "is this plus up to one GOP.");

        // The site path never said this, which is the mirror of the per-camera path saying it
        // about everything: 'config set defaults.postroll' changes the floor under every clip on
        // the fleet and reported nothing at all about the recorder already running. Both faults
        // came from placing the warning by hand instead of deriving it.
        NoteIfRecording(key);

        return 0;
    }

    // The two storage events moved to SiteEvents.StorageChanged on 2026-08-24: this method
    // hardcoded Actor.AtTheConsole(), so the settings page grew its own copy of the wording -
    // which had already drifted, dropping the direction clauses. One writer, both surfaces, now.

    /// <summary>
    /// Says so when a setting has been written to a file a running recorder has already read.
    ///
    /// The recorder loads the config once, at start-up, and never again - which is right, but it
    /// means "saved" and "in force" are different states and nothing has ever distinguished them.
    /// It matters most for the settings somebody tunes iteratively, which is why it arrived with
    /// detection zones: adjust one, watch the recorder behave exactly as before, conclude the
    /// feature is broken.
    ///
    /// Unsure counts as not running - sending somebody to interrupt recording for no reason is
    /// the worse mistake on an NVR.
    /// </summary>
    /// <param name="key">
    /// The setting that changed, or <c>null</c> when several changed at once - which is what
    /// <c>config reset</c> does, and there the honest answer is the cautious one.
    /// </param>
    /// <param name="camera">
    /// The camera this was set on, or null for a site-wide key. It is needed for the one setting
    /// whose live answer differs per camera - see <see cref="SettingEffect.PerCamera"/> - and
    /// every per-camera call site already has it.
    /// </param>
    internal static void NoteIfRecording(string? key = null, string? camera = null) =>
        NoteIfRecording([key ?? SettingChanges.Unclassified], camera);

    /// <summary>
    /// The same, for a save that moved several keys at once - the object-detector block, where
    /// every field is posted together the way a camera card's are.
    ///
    /// <para>An <b>empty</b> list is silence, and that is the point of taking a list rather than a
    /// flag: a save that changed nothing should say nothing, where the single-key form has to
    /// round an unknown to the cautious answer.</para>
    /// </summary>
    internal static void NoteIfRecording(IReadOnlyList<string> changed, string? camera = null)
    {
        if (changed.Count == 0) return;

        try
        {
            // The judgement - which of the four things to say - is LiveNotice's, shared with the
            // settings page so the two surfaces cannot come to disagree about what a save did.
            // Only the wording is here, because the remedies differ: a console says "restart it",
            // a browser links to the panel that would.
            //
            // A null key is 'config reset', which moves several at once. The single-key overload
            // turns that into one unclassified key rather than into nothing, so it rounds to the
            // cautious answer instead of to silence.
            var notice = LiveNotice.For(
                changed, RecorderHeartbeat.Read(), DateTimeOffset.UtcNow, camera);

            if (notice.Silent) return;

            if (notice.ShouldReload)
            {
                RecorderControl.RequestReload();

                // When it lands is part of what was asked, not a footnote. A retention clock is
                // in force and will not be swept against for half an hour; a clip timing waits
                // for the open clip to close. Saying only "picked up" invites somebody to watch
                // for a change that is correctly not going to happen yet.
                var when = notice.Lands.Count == 0
                    ? "No restart needed"
                    : "No restart needed; it takes effect " + string.Join(" and ", notice.Lands);

                Console.WriteLine($"\n  The running recorder (pid {notice.Pid}) has been asked to pick this up.\n" +
                                  $"  {when}. It says what it applied in its own log.");
                return;
            }

            var why = notice.OlderRecorder
                ? "    started with, and it is an older build that cannot be told about this one."
                : "    started with. Restart it for this to take effect.";

            Console.WriteLine($"\n  ! A recorder is running (pid {notice.Pid}) and is still using the settings it\n{why}");

            // Said only when a key that is live on most cameras is not live on this one, which on
            // this fleet is never. Without it the message above is true and misleading: the same
            // edit on the camera beside it is instant, and somebody meeting the exception has no
            // way to tell an exception from a broken feature.
            foreach (var because in notice.RestartWhy)
                Console.WriteLine($"    On this camera, because {because}.");
        }
        catch { /* a liveness hint must never be the thing that fails a save */ }
    }

    /// <summary>
    /// One spelling of "that is not a setting", used by both the site and the per-camera path.
    ///
    /// <para>It lists the keys from <see cref="LiveTunable.Keys"/> rather than from a sentence
    /// somebody maintains, so the list cannot come to disagree with what is actually accepted.</para>
    /// </summary>
    private static int UnknownKey(string key)
    {
        Console.Error.WriteLine($"Unknown setting '{key}'.");
        Console.Error.WriteLine("  settings: " + string.Join(", ", LiveTunable.Keys.Keys.OrderBy(k => k)));
        return 2;
    }

    private static int SetCamera(OpenTrueViewConfig config, CameraConfig cam, string key, string value)
    {
        var tuning = cam.Tuning ?? new RecordingOverrides();
        CameraConfig updated;

        // "-" clears an override and returns the camera to the site default. Without it there
        // is no way back short of hand-editing the file.
        var clear = value == "-" || value.Equals("default", StringComparison.OrdinalIgnoreCase);

        // As in SetSite: the table is the vocabulary. A case below is unreachable until
        // LiveTunable says what it does to a running recorder.
        if (!LiveTunable.Keys.ContainsKey(key)) return UnknownKey(key);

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
            case "recordaudio":
                updated = cam with { Tuning = tuning with { RecordAudio = clear ? null : Bool(value) } }; break;

            case "listenaudio":
                updated = cam with { Tuning = tuning with { ListenAudio = clear ? null : Bool(value) } }; break;

            case "talkaudio":
                updated = cam with { Tuning = tuning with { TalkAudio = clear ? null : Bool(value) } }; break;

            case "ptzcontrol":
                updated = cam with { Tuning = tuning with { PtzControl = clear ? null : Bool(value) } }; break;

            case "ptzpower":
            {
                if (clear)
                {
                    updated = cam with { Tuning = tuning with { PtzPower = null } };
                    break;
                }

                // Refused rather than clamped, unlike every read of this value. A stored 40 is a
                // config that has to keep working, so PtzPowerFor clamps it; a typed 40 is
                // somebody who has misunderstood the scale, and quietly saving 10 would teach them
                // the scale runs further than it does.
                if (!int.TryParse(value, out var power) ||
                    power < PtzPower.Lowest || power > PtzPower.Highest)
                {
                    Console.Error.WriteLine(
                        $"Movement power is {PtzPower.Lowest} to {PtzPower.Highest} - " +
                        $"{PtzPower.Lowest} is the gentlest nudge and {PtzPower.Highest} is full speed. " +
                        $"'-' returns this camera to the built-in {RecordingDefaults.PtzPower}.");
                    return 2;
                }

                updated = cam with { Tuning = tuning with { PtzPower = power } };
                break;
            }
            case "segmentminutes":
                updated = cam with { Tuning = tuning with { SegmentMinutes = clear ? null : Int(value) } }; break;
            case "motionmode":
                updated = cam with { Tuning = tuning with { MotionMode = clear ? null : value.ToLowerInvariant() } }; break;
            case "motionthreshold":
                updated = cam with { Tuning = tuning with { MotionThreshold = clear ? null : Dbl(value) } }; break;

            case "motionignore":
            {
                if (clear || value.Equals("none", StringComparison.OrdinalIgnoreCase))
                {
                    updated = cam with { Tuning = tuning with { MotionIgnore = null } };
                    break;
                }

                var problems = new List<string>();
                var regions = Mask.Parse(value, problems);

                // One unreadable rectangle refuses the whole edit rather than saving the rest.
                // A zone that silently ignores less than it was told to is the failure this
                // feature exists to prevent, one level up.
                if (problems.Count > 0)
                {
                    foreach (var p in problems) Console.Error.WriteLine($"! {p}");
                    return 2;
                }

                if (regions.Count == 0)
                {
                    Console.Error.WriteLine("No regions in that. Use '-' or 'none' to clear the zone.");
                    return 2;
                }

                var mask = Mask.Build(regions, 160, 90);
                if (mask.WatchedPixels == 0)
                {
                    Console.Error.WriteLine(
                        $"That zone covers the whole picture, so {cam.Id} would never detect motion again. " +
                        "Use 'motionMode off' if that is what you mean - it says so out loud.");
                    return 2;
                }

                updated = cam with { Tuning = tuning with { MotionIgnore = regions.ToArray() } };

                Console.WriteLine($"{cam.Id} ignores {regions.Count} region(s), " +
                                  $"leaving {mask.WatchedFraction:P0} of the picture watched:");
                foreach (var r in regions) Console.WriteLine($"    {r.Format(),-28} {r.Describe()}");

                if (mask.WatchedFraction < 0.10)
                    Console.WriteLine("  ! that is very little of the picture - check it with " +
                                      $"'motion {cam.Id} --map'");

                Console.WriteLine("\n  The threshold still means the same thing: a fraction of the whole picture, " +
                                  "\n  not of what is left, so nothing outside the zone changes behaviour.");

                Replace(config, updated);
                config.Save();
                NoteIfRecording(key, cam.Id);
                return 0;
            }

            case "aimode":
            {
                if (clear || value.Equals("off", StringComparison.OrdinalIgnoreCase))
                {
                    updated = cam with { Tuning = tuning with { AiMode = null } };
                    break;
                }

                var mode = value.ToLowerInvariant();

                // Refused here rather than in Validate. Refusing an edit is free; refusing to
                // start the recorder over an optional tier is the failure this tier exists to
                // avoid, so a typo has to be caught at the moment it is typed or not at all.
                if (!OpenTrueViewConfig.AiMode.Known(mode))
                {
                    Console.Error.WriteLine(
                        $"'{value}' is not a mode. It is one of {string.Join(", ", OpenTrueViewConfig.AiMode.All)}:\n" +
                        "  observe   the detector runs and changes no decision. What it saw is written\n" +
                        "            into each clip's sidecar\n" +
                        "  gate      motion only cuts a clip when the detector saw something wanted");
                    return 2;
                }

                updated = cam with { Tuning = tuning with { AiMode = mode } };

                if (config.Ai is not { Configured: true })
                    Console.WriteLine(
                        "  ! No detector is configured, so this does nothing yet. OpenTrueView ships no model and\n" +
                        $"    no inference runtime - see 'config ai' for what to install and how to point at it.");

                // gate is the only setting in OpenTrueView that can cause a clip not to be recorded,
                // so arriving at it without having watched the detector on this camera is worth
                // saying out loud once. Not refused: it is a legitimate thing to mean.
                else if (mode == OpenTrueViewConfig.AiMode.Gate)
                    Console.WriteLine(
                        $"  ! {cam.Id} will now record only what the detector recognises. Nothing else about\n" +
                        "    this camera will look different, including when the detector is wrong.\n" +
                        $"    'observe' first is the cheaper way round - it writes what it saw into every\n" +
                        "    clip's sidecar and changes no decision, so a week of them says whether to trust it.");

                break;
            }

            case "clockmanual":
                updated = cam with { ClockManual = clear ? null : Bool(value) }; break;
            case "clockreadonly":
                updated = cam with { ClockReadOnly = clear ? null : Bool(value) }; break;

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

        // The one key here that decides whether a camera is recorded at all, so the one key here
        // that is worth an audit entry. It is written by the same method 'config disable' and the
        // settings page call, rather than by a sentence spelled out three times - the two spellings
        // of this edit on this surface are exactly where a wording would drift first.
        if (key.Equals("enabled", StringComparison.OrdinalIgnoreCase) && cam.Enabled != updated.Enabled)
            SiteEvents.CameraInService(Actor.AtTheConsole(), updated);

        Console.WriteLine($"{cam.Id}: {key} = {(clear ? "(site default)" : value)}");

        NoteIfRecording(key, cam.Id);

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
        var config = OpenTrueViewConfig.Load();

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

                // Picked up here as well as on add, so the fourteen cameras configured before this
                // existed get one without being re-added. Kept when the camera declines: a MAC
                // does not change, and losing it to one refused call would be a silent downgrade.
                var mac = await dev.GetMacAddressAsync(ct) ?? cam.Mac;

                // Asked on the wire for the same reason the MAC is, and kept when the camera
                // will not say. This is a second place that builds a camera entry - config add
                // is the other - and the two are already one drift away from disagreeing about
                // what a camera is. Worth collapsing into CameraProvision the next time either
                // is touched for anything larger than a field.
                var audio = await CameraProvision.DescribeAudioAsync(
                                choice.Record.StreamUri, cam.Username, cam.Password, ct) ?? cam.Audio;

                var view = choice.View is null ? null : ProfilePicker.ToRef(choice.View);

                var updated = cam with
                {
                    Record = after,
                    View = view,
                    EventsUrl = dev.EventsUrl ?? cam.EventsUrl,
                    DeviceServiceUrl = url,
                    Mac = mac,
                    Audio = audio
                };
                Replace(config, updated);

                // Written whenever a stored profile moved, and not when it did not - the
                // judgement is the writer's, and a no-op rescan leaves no entry. Absent until
                // 2026-08-24, when a rescan carried this site's first encoder change into the
                // live config with no trace - see SiteEvents.CameraRescanned.
                SiteEvents.CameraRescanned(Actor.AtTheConsole(), cam, updated);

                var recordMoved = before is null || before.Summary != after.Summary;
                var viewMoved = cam.View?.Summary != view?.Summary;

                if (recordMoved || viewMoved)
                {
                    changed++;
                    if (recordMoved)
                    {
                        Console.WriteLine($"   changed  {before?.Summary ?? "(none)"}");
                        Console.WriteLine($"        ->  {after.Summary}");
                    }
                    if (viewMoved)
                    {
                        Console.WriteLine($"   substream  {cam.View?.Summary ?? "(none)"}");
                        Console.WriteLine($"          ->  {view?.Summary ?? "(none)"}");
                    }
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
    /// plainly: OpenTrueView never transcodes, so it cannot reduce a stream's frame rate. Dropping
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

    // ------------------------------------------------------------------ time

    /// <summary>
    /// Reads every camera's clock, and optionally points them all at an NTP server this host has
    /// just been shown to answer on.
    ///
    /// The survey that motivated it is in CLAUDE.md: three cameras years out, and two that were
    /// merely wrong sitting 93 minutes apart, which makes an incident recorded on both
    /// unreconstructable. Dry run by default, because it changes the cameras and not our own file.
    /// </summary>
    private static async Task<int> TimeAsync(string which, Flags flags, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        var targets = which.Equals("all", StringComparison.OrdinalIgnoreCase)
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (targets.Count == 0) return NotFound(config, which);

        if (flags.Has("history")) return History(targets, flags);

        var apply = flags.Has("apply");
        var manual = flags.Has("manual");
        var zone = flags.Value("tz") ?? CameraClock.PosixTimeZone(TimeZoneInfo.Local);
        var server = flags.Value("server")
                  ?? CameraClock.LocalAddressFacing(targets[0].Host)
                  ?? "";

        Console.WriteLine($"Host clock     {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        Console.WriteLine($"Timezone       {TimeZoneInfo.Local.Id} -> {zone}");

        // Checked before anything is written, because a camera cannot tell you its time source is
        // unreachable - it stays wrong and says nothing. Two cameras on this fleet have been in
        // NTP mode and 74 seconds out for as long as anyone has looked, which is what that
        // failure looks like from the outside.
        if (server is { Length: > 0 } && !manual)
        {
            var answer = await CameraClock.ProbeNtpAsync(server, ct: ct);

            Console.WriteLine(answer is { } offset
                ? $"NTP server     {server} answered, {offset.TotalSeconds:+0.000;-0.000} s from this host"
                : $"NTP server     {server} did NOT answer on UDP/123");

            if (answer is null && apply)
            {
                Console.Error.WriteLine(
                    "\nRefusing to point cameras at a time server that is not answering.\n\n" +
                    NtpServerAdvice() + "\n\n" +
                    "Scope the firewall rule to the camera subnet. This host has working internet\n" +
                    "egress, so an unscoped UDP/123 allow turns it into a public NTP reflector.\n\n" +
                    "Pass --server <host> to use a different time source.");
                return 1;
            }
        }

        Console.WriteLine(apply
            ? manual
                ? $"\nSetting the clock by hand on {targets.Count} camera(s), leaving them in Manual:\n"
                : $"\nPointing {targets.Count} camera(s) at {server}:\n"
            : "\nDry run - nothing will be changed. Add --apply to write.\n");

        Console.WriteLine("  camera    host             mode     UTC drift    on its face  timezone");
        Console.WriteLine("  --------  ---------------  -------  -----------  -----------  ------------------");

        var dst = flags.Value("dst") switch
        {
            "on" or "true" => true,
            "off" or "false" => false,
            _ => (bool?)null
        };

        var request = new ClockRequest
        {
            NtpServer = server, TimeZone = zone, Apply = apply,
            DaylightSavings = dst, Manual = manual
        };

        var applied = 0;
        var ignored = 0;
        var readOnly = 0;
        var unreadable = 0;
        var adrift = 0;

        foreach (var cam in targets)
        {
            var report = await CameraClock.ApplyAsync(config, cam, request, ct);
            var before = report.Before;

            // Both sides of an apply, and in order. A correction is a step, and the pair of
            // readings either side of it is exactly what tells a reviewer months later that the
            // footage before it and the footage after it are on different clocks.
            ClockHistory.Record(cam.Id, before);
            if (report.After.Reachable) ClockHistory.Record(cam.Id, report.After);

            Console.WriteLine($"  {cam.Id,-8}  {cam.Host,-15}  {before.Mode,-7}  {before.DriftText,-11}  " +
                              $"{LocalText(before),-11}  {Short(before.TimeZone)}");

            if (!before.Reachable) unreadable++;
            else if (!before.Aligned) adrift++;

            foreach (var step in report.Plan) Console.WriteLine($"         {step}");

            switch (report.Outcome)
            {
                case ClockOutcome.Applied:
                    applied++;
                    Console.WriteLine($"    ok   now {report.After.Mode}, TZ {report.After.TimeZone ?? "unset"}");
                    break;

                case ClockOutcome.Ignored:
                    ignored++;
                    Console.WriteLine($"    .    {report.Problem} - still {report.After.Mode}, " +
                                      $"TZ {report.After.TimeZone ?? "unset"}");
                    break;

                case ClockOutcome.AlreadyRight:
                    Console.WriteLine("    ok   already in step, on the right server, in the right zone");
                    break;

                case ClockOutcome.ReadOnly:
                    readOnly++;
                    Console.WriteLine(report.Problem is null
                        ? "    ok   in step; its clock cannot be set over ONVIF, and does not need to be"
                        : $"    !    {report.Problem}");
                    break;

                case ClockOutcome.Failed or ClockOutcome.Skipped:
                    Console.WriteLine($"    !    {report.Problem}");
                    break;
            }

            if (report.Advice is { } advice) Console.WriteLine($"         {advice}");
            if (report.Problem is { } p && report.Outcome == ClockOutcome.Planned)
                Console.WriteLine($"    !    {p}");
        }

        Console.WriteLine();

        if (unreadable > 0)
            Console.WriteLine($"  {unreadable} camera(s) did not report a clock at all.");

        if (!apply)
        {
            Console.WriteLine($"  {adrift} of {targets.Count} camera(s) are more than " +
                              $"{ClockReading.Acceptable.TotalSeconds:0} s out of step with this host.");
            Console.WriteLine("  Add --apply to point them at the NTP server above.");
            return 0;
        }

        Console.WriteLine($"  {applied} updated, {ignored} accepted-but-ignored" +
                          (readOnly > 0 ? $", {readOnly} with a clock that cannot be set from here." : "."));

        // The settings taking is not the same as the clocks being right, and only one of those is
        // worth anything. Same rule as the encoder: ONVIF is a statement of intent, and the only
        // proof is measuring again afterwards.
        if (applied > 0 && !manual)
            Console.WriteLine("\n  Re-run 'config time' in a few minutes. The drift column closing is the\n" +
                              "  proof; the readback above is only what the cameras claim.");

        if (manual)
            Console.WriteLine("\n  A camera in Manual drifts. Re-running 'config time <camera> --apply --manual'\n" +
                              "  re-seeds anything more than " +
                              $"{ClockReading.Acceptable.TotalSeconds:0} s out, which is what a scheduled task is for.");

        // A camera already known to discard clock writes is not a failure of this run, and must
        // not be reported as one: a scheduled task that always exits non-zero is a failure signal
        // nobody reads. An *unpinned* camera that ignored a write still is one - that is a fact
        // about the fleet somebody has yet to write down.
        return ignored > 0 ? 1 : 0;

        // The factory strings run to fifty characters of transition rules that are identical on
        // every camera of a given make. What differs, and what anyone reading this column is
        // looking for, is the zone at the front of it.
        static string Short(string? tz) => tz is null ? "unset" : tz.Split(',')[0];

        // What the camera's own screen says, against what the wall says. A camera whose UTC is
        // wrong but whose face is right has synced and then applied its zone backwards, which is
        // a different fault from one that never synced and wants the opposite fix.
        static string LocalText(ClockReading r) => r.LocalDrift is { } d
            ? d.Duration() < TimeSpan.FromSeconds(60) ? "right" : $"{d.TotalHours:+0.0;-0.0} h"
            : "-";
    }

    /// <summary>
    /// Every reading ever taken of these cameras' clocks, and - with --at - what that means for
    /// footage from a particular moment.
    ///
    /// <para>This exists because a clock reading is only ever about the instant it was taken, and
    /// footage outlives it. Three cameras on this fleet were years out until 2026-08-20; a clip
    /// from the day before carries an overlay reading 2018, and today's "under 1 s" says nothing
    /// whatsoever about it.</para>
    /// </summary>
    private static int History(List<CameraConfig> targets, Flags flags)
    {
        var days = ParseFlagInt(flags, "days");
        var at = flags.Value("at") is { Length: > 0 } text
            ? DateTimeOffset.TryParse(text, out var parsed) ? parsed : (DateTimeOffset?)null
            : null;

        if (flags.Value("at") is { Length: > 0 } given && at is null)
        {
            Console.Error.WriteLine($"Could not read \"{given}\" as a date and time. " +
                                    "Try  --at \"2026-08-19 22:14:00\"");
            return 1;
        }

        Console.WriteLine($"Clock readings   {ClockHistory.ResolvePath()}\n");

        var any = false;

        foreach (var cam in targets)
        {
            var samples = ClockHistory.Read(cam.Id, days);

            Console.WriteLine($"  {cam.Id}  {cam.Name}");

            if (samples.Count == 0)
            {
                Console.WriteLine("    no readings recorded yet - 'config time' and 'config check' both write one\n");
                continue;
            }

            any = true;

            Console.WriteLine("    taken                 mode     UTC drift    on its face");

            foreach (var s in samples)
                Console.WriteLine($"    {s.At:yyyy-MM-dd HH:mm:ss}  {s.Mode,-7}  {DriftText(s.DriftSpan),11}" +
                                  $"  {(s.FaceSpan is { } f ? DriftText(f) : "-"),11}");

            if (at is { } moment)
            {
                var estimate = ClockHistory.EstimateAt(samples, moment);

                Console.WriteLine();

                if (!estimate.Known)
                    Console.WriteLine($"    at {moment:yyyy-MM-dd HH:mm:ss} nothing is recorded about this camera's clock");
                else
                {
                    // The face first, because it is the number somebody is holding this command up
                    // against: the one burnt into the picture they are looking at.
                    if (estimate.Face is { } face)
                        Console.WriteLine($"    footage from {moment:yyyy-MM-dd HH:mm:ss} carries an overlay reading " +
                                          $"{moment.Add(face):yyyy-MM-dd HH:mm:ss}  ({DriftText(face)})");

                    Console.WriteLine($"    against other cameras it was {DriftText(estimate.Drift!.Value)} out on UTC");
                }

                Console.WriteLine($"    {estimate.Confidence}");
            }

            Console.WriteLine();
        }

        if (!any)
            Console.WriteLine("  Nothing recorded yet. Every 'config check' and every load of the health page\n" +
                              "  writes one reading per camera, coalesced to one an hour while it does not move.");

        return 0;

        // Same vocabulary as ClockReading.DriftText, which is deliberately not reused: that one
        // renders a live reading and this one renders a stored sample, and they are the same
        // sentence only because this fleet has not yet made them differ.
        static string DriftText(TimeSpan d) => d.Duration() switch
        {
            { TotalSeconds: < 1 } => "under 1 s",
            { TotalMinutes: < 2 } => $"{d.TotalSeconds:+0.0;-0.0} s",
            { TotalHours: < 2 } => $"{d.TotalMinutes:+0.0;-0.0} min",
            { TotalDays: < 2 } => $"{d.TotalHours:+0.0;-0.0} h",
            _ => $"{d.TotalDays:+0;-0} days"
        };
    }

    private static async Task<int> TuneAsync(string which, Flags flags, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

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
        var written = new List<TuneReport>();

        var request = new TuneRequest
        {
            Substream = wantSub,
            Fps = fps,
            Gop = gop,
            GopAuto = gopAuto,
            Bitrate = bitrate,
            Apply = apply,
            Verify = flags.Has("verify")
        };

        foreach (var cam in targets)
        {
            Console.WriteLine($"-- {cam.Display}");

            // The same code the settings page tunes with. This is the third thing to be shared
            // that way - probing, health and now the encoder - and for the same reason: a second
            // implementation would eventually disagree about whether a camera had done what it
            // was told, which is precisely the question this exists to answer.
            var report = await CameraTuner.ApplyAsync(config, cam, request, ct);

            if (report.Before is { } before) Console.WriteLine($"   now      {before}");

            switch (report.Outcome)
            {
                case TuneOutcome.Planned:
                    Console.WriteLine(report.Plan.Count == 0
                        ? "   would    (already as requested)"
                        : "   would    " + string.Join(", ", report.Plan));
                    break;

                case TuneOutcome.Applied:
                    changed++;
                    Console.WriteLine($"   readback {report.After}");
                    if (report.Wire is { } w) Console.WriteLine($"   on wire  {w}");
                    break;

                case TuneOutcome.Ignored:
                    ignored++;
                    if (report.After is { } a) Console.WriteLine($"   readback {a}");
                    if (report.Wire is { } w2) Console.WriteLine($"   on wire  {w2}");
                    break;

                case TuneOutcome.Failed:
                    failed++;
                    break;
            }

            if (report.Problem is { } p) Console.WriteLine($"   !        {p}");
            if (report.Advice is { } advice) Console.WriteLine($"            {advice}");

            // A dry run is by definition not something that was done to the fleet, and a skipped
            // camera is not either. Both are excluded here rather than in the writer, because the
            // same distinction is the settings page's and it makes it at its own call site.
            if (apply && report.Outcome is not TuneOutcome.Skipped) written.Add(report);

            Console.WriteLine();
        }


        if (apply)
        {
            config.Save();

            // After the save, and one per camera. The settings page has recorded these since the
            // log was built and this command never has - see SiteEvents, which also fixes the
            // page's own version of the note.
            foreach (var report in written) SiteEvents.CameraTuned(Actor.AtTheConsole(), report);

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
    private static async Task<int> CheckAsync(string? which, Flags flags, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        Console.WriteLine($"Config: {OpenTrueViewConfig.ResolvePath()}");

        var problems = config.Validate();
        Console.WriteLine(problems.Count == 0
            ? "  file is valid\n"
            : $"  {problems.Count} problem(s):\n" + string.Join("\n", problems.Select(p => "    ! " + p)) + "\n");

        Console.WriteLine($"Storage root: {config.Storage.Root}");
        ReportFreeSpace(config);

        var ffmpegOk = ReportFfmpeg(config);

        var targets = which is null
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : config.Find(which) is { } one ? [one] : [];

        if (which is not null && targets.Count == 0) return NotFound(config, which);

        // --wire opens each stream and counts keyframes. Off by default because it costs an RTSP
        // session and twelve seconds per camera against cameras that are also recording.
        var measureGop = flags.Has("wire");

        Console.WriteLine($"\nConnecting to {targets.Count} camera(s)" +
                          (measureGop ? ", measuring keyframes on the wire" : "") + "...\n");

        var healthy = 0;

        foreach (var cam in targets)
        {
            Console.WriteLine($"-- {cam.Display}  {cam.Host}");

            // The same inspection the settings page runs. Two implementations of "is this camera
            // healthy" would drift, and the one in the UI is the one people would believe.
            var report = await CameraHealth.InspectAsync(config, cam, measureGop, ct);

            foreach (var check in report.Checks)
            {
                var mark = check.State switch
                {
                    HealthState.Ok => "ok  ",
                    HealthState.Warn => ".   ",
                    HealthState.Fail => "FAIL",
                    _ => "-   "
                };

                Console.WriteLine($"   {check.Name,-10} {mark}  {check.Detail}");
                if (check.Advice is { } advice) Console.WriteLine($"   {"",-10}       {advice}");
            }

            if (report.Healthy) healthy++;
            Console.WriteLine();
        }

        Console.WriteLine($"== {healthy}/{targets.Count} camera(s) reachable and consistent ==");
        return healthy == targets.Count && problems.Count == 0 && ffmpegOk ? 0 : 1;
    }

    /// <summary>
    /// The one binary the recorder cannot work without - checked here because until 2026-08-22
    /// this command connected to every camera on the wire and never asked whether FFmpeg existed.
    /// It did not, for six hours, and six cameras recorded nothing.
    ///
    /// <para><b>It asks about two accounts, and that is the entire point.</b> Whoever runs this
    /// runs it at a console. On the host where that outage happened, FFmpeg was on that account's
    /// user <c>PATH</c> and on no other, so a check that asked only "can I start it" would have
    /// answered <i>yes</i> every time while the site was dead. See <see cref="Ffmpeg"/>.</para>
    ///
    /// <para><b>Only-here is a failure when something really does run as a service, and a note
    /// otherwise.</b> A developer running <c>dotnet run</c> against a repository is not broken,
    /// and a check that failed on every such box is a check people learn to skip - which is the
    /// same argument this project already makes for not marking a down ONVIF service red. So the
    /// severity comes from <see cref="Autostart"/>: if there is an armed entry running as an
    /// account that gets none of this user's environment, the site is broken right now and this
    /// says so. An entry that cannot be read from here settles nothing and does not escalate,
    /// the same way an unreadable heartbeat counts as "no recorder running".</para>
    /// </summary>
    private static bool ReportFfmpeg(OpenTrueViewConfig config)
    {
        var probe = Ffmpeg.Probe();

        var entries = new[] { Autostart.Role.Recorder, Autostart.Role.Web }
            .Select(Autostart.Report)
            .Where(r => r.Installed && r.Armed && r.RunsAs is { Length: > 0 })
            .ToList();

        var asService = entries
            .Where(r => !string.Equals(r.RunsAs, Environment.UserName, StringComparison.OrdinalIgnoreCase)
                        && !(r.RunsAs ?? "").EndsWith("\\" + Environment.UserName, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var consequences = Ffmpeg.Consequences(config);

        if (!probe.Resolvable)
        {
            Console.WriteLine($"\nFFmpeg: FAIL  could not be started - {probe.Failure}");
            Console.WriteLine($"              {Ffmpeg.WhatItIsFor}");
            if (probe.Path is { } near)
                Console.WriteLine($"              There is a copy at {near} that would not start.");
            foreach (var line in consequences) Console.WriteLine($"              {line}");
            return false;
        }

        var where = probe.Path is { } p ? $"  {p}" : "";
        var build = probe.Version is { } v ? $"  {v}" : "";

        if (!probe.OnlyForMe)
        {
            Console.WriteLine($"\nFFmpeg: ok  {where}{build}");

            if (probe.ForAService == true)
                Console.WriteLine($"              on {probe.ServiceLooksIn}, so a service finds it too");

            // Two installs, and the recorder runs the other one. Worth saying plainly: the line
            // above names the copy *this console* would start, and a verdict about the recorder
            // sitting next to a binary the recorder never runs is the wrong number in the right
            // place - which is the shape of most of the faults in this project's history.
            if (probe.DifferentCopies)
                Console.WriteLine($"              a service would run a different copy: {probe.ServicePath}");

            return true;
        }

        // Resolvable here and nowhere a service would look. This is the shape of the outage.
        var mark = asService.Count > 0 ? "FAIL" : ".   ";
        Console.WriteLine($"\nFFmpeg: {mark}{where}{build}");
        Console.WriteLine("              you can start it and a service cannot: it is not on " +
                          $"{probe.ServiceLooksIn}.");

        foreach (var r in asService)
            Console.WriteLine($"              '{r.Command}' starts {r.Trigger} as {r.RunsAs}, " +
                              "which gets none of your environment.");

        if (asService.Count > 0)
            foreach (var line in consequences) Console.WriteLine($"              {line}");
        else
            Console.WriteLine("              Nothing here is installed to run as another account, so " +
                              "this is not biting yet.");

        Console.WriteLine("              Copy it somewhere every account can reach rather than " +
                          "pointing the machine PATH into a user profile:");
        Console.WriteLine("                  a service that depends on a user's AppData breaks " +
                          "when that profile is touched.");

        return asService.Count == 0;
    }

    private static void ReportFreeSpace(OpenTrueViewConfig config)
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

            // Whether anything writes the substream at all, which changes what these two lines
            // mean rather than only what they add up to. "Written whatever happens" is the point
            // of a floor and is nonsense beside a zero, and crediting a tier that is not written
            // with fitting is the same shape of wrong: a statement that is true and is read as
            // being about this site.
            var keepsSubstream = enabled.Any(config.ContinuousEnabledFor);

            Console.WriteLine($"  free space   {freeGb:0.0} GB on {drive.Name}  (floor {config.Storage.MinFreeGb} GB)");
            Console.WriteLine($"  continuous   {contMbps:0.0} Mbps -> ~{contTb:0.00} TB held at " +
                              $"{config.Storage.ContinuousRetentionDays} days   " +
                              (keepsSubstream
                                  ? "(written whatever happens)"
                                  : "(no camera keeps the substream, so nothing writes this)"));
            Console.WriteLine($"  clips        up to {clipMbps:0.0} Mbps -> ~{clipTb:0.00} TB at " +
                              $"{config.Storage.RetentionDays} days   (only if every camera triggered constantly)");

            if (contTb * 1024 > freeGb)
                Console.WriteLine("  !            the continuous tier alone does not fit. Lower " +
                                  "storage.continuousRetentionDays,\n" +
                                  "               turn it off on some cameras, or lower their substream bitrates " +
                                  "with 'config tune'.");
            else if ((contTb + clipTb) * 1024 > freeGb)
                Console.WriteLine(keepsSubstream
                    ? "  .            the continuous tier fits; the clip ceiling on top of it does not. " +
                      "Usually fine -\n               that ceiling assumes constant motion - but " +
                      "retention will be doing real work."
                    : "  .            the clip ceiling does not fit. Usually fine - that ceiling assumes " +
                      "constant\n               motion - but retention will be doing real work, and with no " +
                      "substream tier\n               to shed first, everything it deletes early is a clip.");

            // And what it has actually cost, which beats both of the figures above the moment
            // there is any of it. A floor nobody undershoots and a ceiling nobody reaches do not
            // bracket anything: the first soak measured 210 GB/day against a 23.8 TB ceiling.
            var use = StorageUsage.Measure(config);

            if (use.Reliable)
            {
                var held = use.HeldAtPolicyGb(config.Storage.RetentionDays, config.Storage.ContinuousRetentionDays);

                Console.WriteLine();
                Console.WriteLine($"  measured     {use.GbPerDay:0.0} GB/day over {use.RecordedHours:0.#}h of recording " +
                                  $"({use.ClipGbPerDay:0.0} clips + {use.ContinuousGbPerDay:0.0} continuous)");

                // Which clock, because the two are not equally good and the weaker one reads high
                // on a fleet that is quiet at night. Said rather than hidden: a rate quoted to two
                // significant figures with no note of how the denominator was got is how this
                // number came to be six times too big for two days without anybody noticing.
                if (use.MeasuredFrom == RecordedFrom.ClipSpan)
                    Console.WriteLine("               recording time is measured from the clips themselves, because the " +
                                      "substream\n               is not kept. Hours no camera saw anything count as not " +
                                      "recording, so this\n               reads high on a site that is quiet overnight.");
                Console.WriteLine($"               {use.TotalBytes / 1e9:0.0} GB on disk now -> ~{held / 1000:0.00} TB " +
                                  $"held at the current policy");

                if (held > freeGb + use.TotalBytes / 1e9)
                    Console.WriteLine($"  !            at this rate the policy does not fit: the disk fills in about " +
                                      $"{use.DaysUntilFull:0.#} days and\n               retention starts deleting " +
                                      "early. Lower storage.retentionDays, cut post-roll, or add space.");

                // Where it is going, because it is never spread evenly and lowering retention
                // fixes none of it. On this fleet two cameras were most of the night's storage -
                // one watching a light on a timer, one whose own detector fires at nothing - and
                // finding that out took an hour by hand.
                if (use.Cameras.Count > 1)
                {
                    Console.WriteLine("\n  heaviest     camera        share    clips   mean clip   continuous");
                    Console.WriteLine("               ------------  -------  ------  ----------  ----------");

                    foreach (var c in use.Cameras.Take(5))
                        Console.WriteLine(
                            $"               {c.Camera,-12}  {100.0 * c.Bytes / Math.Max(1, use.TotalBytes),6:0.0}%  " +
                            $"{c.Clips,6}  {c.MeanClipMb,7:0.0} MB  {c.ContinuousBytes / 1e9,7:0.00} GB");

                    Console.WriteLine($"               {use.Cameras.Count} camera(s) have written anything. " +
                                      "'clips' is where a site's storage goes;");
                    Console.WriteLine("               a camera far above the others is usually a detector to tune, "
                                      + "not a policy to cut.");
                }
            }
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

    /// <summary>
    /// How to make <i>this host</i> answer NTP for the cameras, in the dialect of whatever is
    /// installed on it.
    ///
    /// <para>This is advice text rather than code, and wrong advice is worse than none - which is
    /// why it was worth rewriting for the Linux port rather than leaving `w32tm`, `reg add` and
    /// `netsh` printed on every platform. Somebody following instructions for the wrong operating
    /// system ends up with cameras still years out and no idea why.</para>
    ///
    /// <para><b>The trap on Linux is systemd-timesyncd</b>, which every modern distribution has
    /// running and which looks exactly like the answer. It is an SNTP <i>client</i> and cannot
    /// serve time to anything - so a host with only timesyncd needs chrony installed, and being
    /// told to "check timesyncd" would be an afternoon lost to a daemon that was never going to
    /// answer. Chrony also serves nothing until an <c>allow</c> line names a subnet, which is the
    /// same shape as the Windows provider shipping disabled.</para>
    /// </summary>
    internal static string NtpServerAdvice()
    {
        var firewall = HostFirewall.AllowCommand(123, "udp", name: "NTP for cameras");

        if (OperatingSystem.IsWindows())
            return """
                   On Windows client SKUs the NTP server provider ships disabled and there is no
                   inbound UDP/123 rule, so both need setting - from an elevated prompt:

                     reg add HKLM\SYSTEM\CurrentControlSet\Services\W32Time\TimeProviders\NtpServer /v Enabled /t REG_DWORD /d 1 /f
                     reg add HKLM\SYSTEM\CurrentControlSet\Services\W32Time\Config /v AnnounceFlags /t REG_DWORD /d 5 /f
                     net stop w32time && net start w32time
                   """ + "\n  " + firewall;

        if (Located("chronyc") || Located("chronyd"))
            return "chrony is installed here, and it serves time to nobody until a subnet is\n" +
                   "allowed - the same shape as the Windows provider shipping disabled. Add to\n" +
                   "/etc/chrony/chrony.conf (or /etc/chrony.conf), then restart it:\n\n" +
                   "  allow 192.168.20.0/24\n" +
                   "  sudo systemctl restart chronyd\n\n" +
                   "  Check the config does not also carry 'port 0', which some distributions ship\n" +
                   "  to make chrony client-only and which silently outranks the allow.\n\n  " +
                   firewall;

        if (Located("ntpd") || Located("ntpq"))
            return "ntpd is installed here. Add to /etc/ntp.conf, then restart it:\n\n" +
                   "  restrict 192.168.20.0 mask 255.255.255.0 nomodify notrap\n" +
                   "  sudo systemctl restart ntp\n\n  " + firewall;

        // The one that looks like the answer and is not.
        if (Located("timedatectl"))
            return "This host has systemd-timesyncd and no NTP server. **timesyncd is an SNTP\n" +
                   "client and cannot serve time**, so nothing configured there will ever answer\n" +
                   "these cameras. Install chrony and allow the camera subnet:\n\n" +
                   "  sudo apt install chrony     (or dnf install chrony)\n" +
                   "  echo 'allow 192.168.20.0/24' | sudo tee -a /etc/chrony/chrony.conf\n" +
                   "  sudo systemctl restart chronyd\n\n  " + firewall;

        return "No NTP server was found on this host. Install chrony and allow the camera subnet:\n\n" +
               "  sudo apt install chrony     (or dnf install chrony)\n" +
               "  echo 'allow 192.168.20.0/24' | sudo tee -a /etc/chrony/chrony.conf\n" +
               "  sudo systemctl restart chronyd\n\n  " + firewall;

        // From the filesystem rather than by running anything, for the reason HostFirewall gives:
        // chronyd and ntpd live in sbin, which is not on a service user's PATH.
        static bool Located(string name) => HostFirewall.Located(name) is not null;
    }

    // ------------------------------------------------------------------ plumbing

    private static OpenTrueViewConfig LoadOrInit()
    {
        if (OpenTrueViewConfig.Exists()) return OpenTrueViewConfig.Load();

        var path = OpenTrueViewConfig.ResolvePath();
        Console.WriteLine($"No config yet; creating {path}");

        var config = new OpenTrueViewConfig();
        config.Save(path);
        return config;
    }

    private static void Replace(OpenTrueViewConfig config, CameraConfig cam)
    {
        var i = config.Cameras.FindIndex(c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));
        if (i >= 0) config.Cameras[i] = cam;
        else config.Cameras.Add(cam);
    }

    private static int NotFound(OpenTrueViewConfig config, string which)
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

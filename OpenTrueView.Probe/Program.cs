using OpenTrueView.Probe;

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; cts.Cancel(); };

try
{
    return args switch
    {
        ["discover", ..] => await DiscoverAsync(SecondsArg(args, 1) ?? 5),
        ["scan", var subnet, ..] => await ScanAsync(subnet),
        ["find", ..] => await FindCommand.RunAsync(args, cts.Token),
        ["selftest", ..] => SelfTest.Run(),
        ["probe", var host, ..] => await ProbeAsync(host, Arg(args, 2), Arg(args, 3)),
        ["events", var host, ..] => await EventsAsync(host, Arg(args, 2), Arg(args, 3), SecondsArg(args, 4) ?? 120),
        ["stream", var target, ..] => await StreamAsync(target, SecondsArg(args, 2) ?? 15,
                                                        Arg(args, 3) != "nokeepalive",
                                                        args.Contains("--audio")),
        ["record", var target, ..] => await RecordAsync(target, SecondsArg(args, 2) ?? 20, Arg(args, 3)),
        ["watch", var host, ..] => await WatchAsync(host, SecondsArg(args, 2) ?? 300, Arg(args, 3)),
        ["motion", var target, ..] => await MotionAsync(target, SecondsArg(args, 2) ?? 60, args),
        ["detect", var target, ..] => await AiCommands.WatchAsync(target, SecondsArg(args, 2) ?? 60, cts.Token),
        ["config", ..] => await ConfigCommands.RunAsync(args, cts.Token),
        ["run", ..] => await RunCommand.RunAsync(args, cts.Token),
        ["retention", ..] when args.Contains("--drill") => Drill_(args),
        ["retention", ..] => Retention_(args.Contains("--apply")),
        ["clips", ..] => Clips_(args),
        ["reindex", ..] => ReindexCommand.Run(args, cts.Token),
        ["triggers", ..] => Triggers_(args),
        ["audio", ..] => await AudioCommand.RunAsync(args, cts.Token),
        ["ptz", ..] => await PtzCommand.RunAsync(args, cts.Token),
        ["hold", ..] => Hold_(args),
        ["users", ..] => UserCommands.Run(args),
        ["cert", ..] => CertCommand.Run(args),
        ["setup-code", ..] => SetupCode.Command(args),
        ["log", ..] => LogCommand.Run(args),
        ["machine", ..] => await MachineCommand.RunAsync(args, cts.Token),
        ["autostart", ..] => AutostartCommand.Run(args),
        ["export", ..] => await ExportCommand.RunAsync(args, cts.Token),
        _ => Usage()
    };
}
catch (OperationCanceledException)
{
    Console.WriteLine("\nCancelled.");
    return 130;
}
catch (Exception ex)
{
    Console.Error.WriteLine($"\nERROR: {ex.Message}");
    if (ex.InnerException is not null) Console.Error.WriteLine($"       {ex.InnerException.Message}");
    return 1;
}

int Usage()
{
    Console.WriteLine("""
        Open True View - self-hosted NVR                          opentrueview.com

        Setting up
        """);

    ConfigCommands.Usage();

    Console.WriteLine("""

        Recording
          run [camera...] [--for secs]         record the configured fleet, supervised, until Ctrl+C
                                               motion clips off the main stream + continuous substream
              [--wait-for-cameras]             with no cameras yet, wait for setup instead of exiting
          retention [--apply]                  show what the retention policy would delete (or do it)
          retention --drill [days] [--disk gb]  run the policy against a backdated tree and watch it work
          clips [camera] [--days n] [--all]    browse the clip archive, newest first
          reindex [camera] [--days n]          find clips still in the fragmented form - a power
                                               cut, or recorded before indexing existed - and
                                               rewrite them with their index  [--apply]
          triggers [camera] [--days n]        what has been cutting the clips, per camera
          hold [clip-id] [reason]              stop retention deleting a clip  [--release] [--list]
          export <clip-id|camera from to>    cut footage out to hand to somebody  [--write]
          autostart [--install|--remove]      does the recorder come back after a reboot  [--at-logon]

        What the fleet can actually do, asked of the cameras
          audio [camera] [--sdp]               what each camera will send us, and what it will accept
          ptz   [camera]                       what each camera says it can move - pan, tilt, zoom
          ptz   <camera> --move <left|right|up|down|in|out> [--for secs] [--speed 0..1]
                                               MOVES a camera and stops it. Off per camera:
                                               'config set <camera> ptzControl true'
          ptz   <camera> --goto <preset>       send it back to one of its OWN saved positions.
                                               The only call that lands anywhere definite - a
                                               timed nudge does not come back where it started

        Who can use the web app
        """);

    UserCommands.Usage();
    CertCommand.Usage();
    LogCommand.Usage();
    MachineCommand.Usage();

    Console.WriteLine("""

        Inspecting one camera (no config needed)
          find     [seconds]                   every camera on this machine's subnets, asked five ways at
                                               once and swept - and which are already added
          discover [seconds]                   find ONVIF cameras via multicast (no credentials needed)
          scan     <192.168.10>                TCP sweep a /24 for camera ports (works when multicast is blocked)
          probe    <camera|host> [user] [pass]  dump device info, MAC, profiles, stream URLs, event topics
          events   <host> [user] [pass] [secs] watch live events; walk in front of the camera
          stream   <camera|rtsp-url> [secs] [--main] [nokeepalive]
                                               live video: frames, GOP, and the camera's RTP clock
          record   <rtsp-url> [secs] [out.mp4]  record a fragmented MP4 clip to disk
          watch    <camera|host> [secs] [outdir]  motion-triggered clips from one camera
          selftest                             PreRollBuffer checks + pre-roll accuracy table

        <host> is an IP, or a full http://.../onvif/device_service URL. Once a camera is in the
        config, its id works anywhere a host does, and its stored credentials are used.
        Otherwise credentials come from the CAM_USER / CAM_PASS env vars, or a prompt.
        """);
    return 2;
}

/// <summary>
/// Retention is destructive, so the default is to say what it would do and change nothing.
/// Nobody should discover the policy is set to 3 days by looking at an empty disk.
/// </summary>
int Clips_(string[] args)
{
    var config = OpenTrueViewConfig.Load();

    var camera = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;
    var days = SecondsArg(args, Array.IndexOf(args, "--days") + 1) ?? 7;
    var limit = args.Contains("--all") ? 0 : 200;

    if (camera is not null && config.Find(camera) is null)
    {
        Console.Error.WriteLine($"No camera '{camera}'. Try 'config list'.");
        return 1;
    }

    var from = DateOnly.FromDateTime(DateTime.Now.AddDays(-days + 1));
    var clips = ClipIndex.Query(config, camera is null ? null : config.Find(camera)!.Id, from, limit: limit);

    Console.WriteLine($"{config.Storage.Root}   {(camera is null ? "all cameras" : camera)}, " +
                      $"last {days} day(s)\n");

    if (clips.Count == 0)
    {
        Console.WriteLine("  no clips");
        return 0;
    }

    var width = clips.Max(c => c.Camera.Length);

    foreach (var group in clips.GroupBy(c => c.Started.ToLocalTime().Date).OrderByDescending(g => g.Key))
    {
        Console.WriteLine($"  {group.Key:ddd dd MMM yyyy}");

        foreach (var c in group)
            Console.WriteLine(
                $"    {c.Started.ToLocalTime():HH:mm:ss}  {c.Camera.PadRight(width)}  " +
                $"{Duration(c),8}  {c.Bytes / 1024.0 / 1024,7:0.0} MB  " +
                $"{(c.Width > 0 ? $"{c.Width}x{c.Height}" : "?"),-10}  " +
                $"{(c.Trigger ?? "motion"),-10}" +
                // The distinction is worth showing: an entry read off the bare file has no
                // trigger, no duration and no dimensions, and that is a fact about the archive
                // rather than about the clip.
                (c.FromSidecar ? "" : "  (no index entry)"));

        Console.WriteLine();
    }

    var bytes = clips.Sum(c => c.Bytes);
    var thin = clips.Count(c => !c.FromSidecar);

    Console.WriteLine($"  {clips.Count} clip(s), {bytes / 1024.0 / 1024 / 1024:0.00} GB" +
                      (thin > 0 ? $", {thin} without an index entry" : "") +
                      (limit > 0 && clips.Count == limit ? "  (truncated - add --all)" : ""));

    return 0;

    static string Duration(ClipEntry c) =>
        c.Seconds <= 0 ? "?" : c.Seconds >= 60
            ? $"{(int)(c.Seconds / 60)}m{c.Seconds % 60:00}s"
            : $"{c.Seconds:0.0}s";
}

/// <summary>
/// What has been cutting this site's clips, per camera. A query over the sidecars rather than a
/// counter on the recorder - see <see cref="TriggerStats"/> for why that is the whole of what the
/// "trigger counts" backlog line should be, and what it deliberately still cannot answer.
/// </summary>
int Triggers_(string[] args)
{
    var config = OpenTrueViewConfig.Load();

    var camera = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;
    var days = SecondsArg(args, Array.IndexOf(args, "--days") + 1) ?? 7;

    if (camera is not null && config.Find(camera) is null)
    {
        Console.Error.WriteLine($"No camera '{camera}'. Try 'config list'.");
        return 1;
    }

    var from = DateOnly.FromDateTime(DateTime.Now.AddDays(-days + 1));

    // Unlimited: this is a summary, and a summary computed from the newest two hundred clips
    // would silently describe the busiest camera's afternoon as the whole fleet's week.
    var clips = ClipIndex.Query(config, camera is null ? null : config.Find(camera)!.Id, from, limit: 0);

    Console.WriteLine($"{config.Storage.Root}   {(camera is null ? "all cameras" : camera)}, " +
                      $"last {days} day(s)\n");

    if (clips.Count == 0)
    {
        Console.WriteLine("  no clips");
        return 0;
    }

    var rows = TriggerStats.Summarise(config, clips);

    Console.WriteLine("  camera    clips  per hour   its own    pixel   none   mean clip   mean size");
    Console.WriteLine("  --------  -----  --------  --------  -------  -----  ----------  ----------");

    foreach (var r in rows)
        Console.WriteLine(
            $"  {r.Camera,-8}  {r.Clips,5}  {r.PerHour,8:0.0}  {r.ByCamera,8}  {r.ByPixel,7}  " +
            $"{(r.Unrecorded > 0 ? r.Unrecorded.ToString() : "-"),5}  " +
            $"{Mins(r.MeanSeconds),10}  {r.MeanBytes / 1024.0 / 1024,7:0.0} MB");

    Console.WriteLine($"\n  {TriggerStats.Caveat}");

    // The topics, and the reason they are worth printing: a camera reporting a name the classifier
    // does not recognise records nothing at all, and after the fact this is the only place that
    // would show. `config set <cam> triggerTopics <fragment>` is the fix.
    var topics = rows.SelectMany(r => r.Topics)
        .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
        .Select(g => (Name: g.Key, Count: g.Sum(t => t.Count)))
        .OrderByDescending(t => t.Count)
        .ToList();

    if (topics.Count > 0)
    {
        Console.WriteLine("\n  what cut them\n");

        foreach (var (name, count) in topics)
            Console.WriteLine($"    {count,6}  {name}" +
                              (name == "pixel" ? "   OpenTrueView's own differencer" : ""));
    }

    // Per hour of the day, for one camera. This is the shape that found dusk during the soak -
    // the fleet wrote twice its usual clips between 19:40 and 21:00, and no total showed it.
    if (camera is not null)
    {
        var hours = TriggerStats.ByHour(clips);
        var most = Math.Max(1, hours.Max());

        Console.WriteLine("\n  by hour of the day\n");

        for (var h = 0; h < 24; h++)
        {
            if (hours[h] == 0) continue;

            Console.WriteLine($"    {h:00}:00  {hours[h],4}  " +
                              new string('#', Math.Max(1, hours[h] * 40 / most)));
        }
    }
    else
    {
        Console.WriteLine("\n  Name one camera for its hour-by-hour shape, which is where a light on a " +
                          "timer\n  or a detector set too sensitively shows up.");
    }

    Console.WriteLine();
    return 0;

    static string Mins(double seconds) =>
        seconds >= 60 ? $"{(int)(seconds / 60)}m{seconds % 60:00}s" : $"{seconds:0.0}s";
}

int Retention_(bool apply)
{
    var config = OpenTrueViewConfig.Load();

    Console.WriteLine($"Storage root   {config.Storage.Root}");
    Console.WriteLine($"Clips kept     {config.Storage.RetentionDays} days");
    Console.WriteLine($"Continuous     {config.Storage.ContinuousRetentionDays} days");
    Console.WriteLine($"Free floor     {config.Storage.MinFreeGb} GB");

    if (Retention.FreeBytes(config.Storage.Root) is { } free)
        Console.WriteLine($"Free now       {free / 1024.0 / 1024 / 1024:0.0} GB");

    Console.WriteLine(apply ? "\nApplying:\n" : "\nDry run - nothing will be deleted. Add --apply to act.\n");

    var result = Retention.Sweep(config, dryRun: !apply);

    if (result.Notes.Count == 0) Console.WriteLine("  nothing to remove");
    foreach (var note in result.Notes) Console.WriteLine($"  {note}");

    if (apply && result.DirectoriesRemoved > 0)
        Console.WriteLine($"\nRemoved {result.DirectoriesRemoved} day-folder(s), " +
                          $"{result.BytesFreed / 1024.0 / 1024 / 1024:0.0} GB.");

    return 0;
}


/// <summary>
/// Runs the real retention policy against a tree of backdated day folders and prints what it
/// did, day by day.
///
/// The policy has never deleted anything on this site - the oldest footage is a day old against
/// a thirty-day rule - so "it has run hundreds of times without incident" is not evidence of
/// anything. This is the cheapest honest way to find out, before a real fortnight finds out.
/// </summary>
int Drill_(string[] args)
{
    var config = OpenTrueViewConfig.Load();

    var days = args.Skip(1)
                   .Select(a => int.TryParse(a, out var v) ? v : 0)
                   .FirstOrDefault(v => v > 0);

    if (days == 0) days = config.Storage.RetentionDays + 15;   // far enough past the cutoff to settle

    var diskIndex = Array.IndexOf(args, "--disk");
    var diskGb = diskIndex >= 0 && diskIndex + 1 < args.Length && double.TryParse(args[diskIndex + 1], out var gb)
        ? gb
        : (Retention.FreeBytes(config.Storage.Root) ?? 1000L * 1024 * 1024 * 1024) / 1024.0 / 1024 / 1024;

    // How many cameras there are and how many keep the substream, from the drill itself so there
    // is one answer rather than two. The second is the fact the whole thing turns on: the space
    // pass sheds that tier first, so a fleet with none has nothing expendable to lose and reaches
    // straight for evidence. It is a per-camera override - on this fleet ten cameras carried one
    // for months - so it is resolved per camera and never off the site default.
    var (cameras, keeping) = RetentionDrill.FleetShape(config);

    // What this site actually writes, rather than what the soak measured. The soak was recording a
    // fleet that kept its substream and this one stopped on 2026-08-21, so quoting it here would
    // answer the storage question with the old model's numbers - which is the mistake that made
    // the headline rate six times too large for two days. Fall back to it only for a site with
    // nothing on disk yet, and say which was used either way.
    var use = StorageUsage.Measure(config);
    var measured = use.Reliable && use.ClipGbPerDay > 0;

    var clipPerCamera = measured
        ? use.ClipGbPerDay / Math.Max(1, cameras)
        : RetentionDrill.ClipsGbPerCameraDay;

    // The substream rate is per camera that keeps it, and it is zero when none does - whatever is
    // on disk. Measured continuous on a fleet that keeps none is footage from before the model
    // changed, still inside the measurement window and expiring on its own clock; carrying it
    // forward would model a tier that will never be written again.
    var contPerCamera = keeping == 0
        ? 0
        : measured && use.ContinuousGbPerDay > 0
            ? use.ContinuousGbPerDay / keeping
            : RetentionDrill.ContinuousGbPerCameraDay;

    var perDay = cameras * clipPerCamera + keeping * contPerCamera;

    var rateSource = measured
        ? $"measured over {use.RecordedHours:0.#}h of recording"
        : "as measured by the soak - nothing on disk here to measure";

    var tier = keeping == 0
        ? "no camera keeps its substream, so there is no expendable tier"
        : $"{keeping} of them keep the substream";

    Console.WriteLine($"""
        Retention drill - the real policy against a tree of backdated day folders

          Fleet          {cameras} cameras writing {perDay:0.0} GB/day, {rateSource}
          Tiers          {tier}
          Modelled disk  {diskGb:0} GB, floor {config.Storage.MinFreeGb} GB
          Policy         clips {config.Storage.RetentionDays} days, continuous {config.Storage.ContinuousRetentionDays} days
          Simulating     {days} days, one sweep per day

        Footage is written at one byte per megabyte, so both sides of every comparison the sweep
        makes are scaled alike and this costs a few MB and a second rather than several terabytes.
        """);

    // Which clock the rate was got with, because the two are not equally good and the weaker one
    // reads high on a site that is quiet at night. The storage panel says this for the same
    // reason: a rate quoted with no note of how its denominator was got is how one came to be six
    // times too big without anybody noticing.
    if (measured && use.MeasuredFrom == RecordedFrom.ClipSpan)
        Console.WriteLine("""

        The rate is per 24h of recording, and recording time is measured from the clips
        themselves because the substream is not kept. Hours no camera saw anything count as
        not recording, so on a site that is quiet overnight this drill fills up too fast
        rather than too slowly.
        """);

    if (keeping == 0 && use.ContinuousGbPerDay > 0)
        Console.WriteLine($"""

        There is {use.ContinuousGbPerDay:0.0} GB/day of substream footage in the measured window and it is history
        rather than a rate: no camera keeps the substream now, so those segments are from
        before that changed and expire on the {config.Storage.ContinuousRetentionDays}-day substream clock. It is not modelled
        here, because it is not going to be written again.
        """);

    Console.WriteLine("""

          date        held        clips  cont  oldest  removed      free
          ----------  ----------  -----  ----  ------  -------  --------
        """);

    var floorReported = false;
    DrillResult? result = null;

    try
    {
        result = RetentionDrill.Run(config, days, diskGb, clipPerCamera, contPerCamera, onDay: day =>
        {
            Console.WriteLine($"  {day.Date:yyyy-MM-dd}  {Gb(day.BytesHeld),7:0.0} GB  " +
                              $"{day.ClipDays,5}  {day.ContinuousDays,4}  {day.OldestAgeDays,5}d  " +
                              $"{day.Removed,7}  {Gb(day.FreeBytes),5:0} GB");

            foreach (var note in day.Notes)
            {
                var floor = note.Contains("free-space floor");

                // The floor note repeats every day once the volume is full, and forty copies of
                // it would bury the table it is annotating. Say it the day it starts.
                if (floor && floorReported) continue;
                if (!floor && !note.Contains("could not delete")) continue;

                floorReported |= floor;
                Console.WriteLine($"              ! {note}");
            }
        });

        var last = result.Days[^1];
        var settled = result.SteadyFrom;

        Console.WriteLine();
        Console.WriteLine($"  Oldest footage held   {last.OldestAgeDays} days, against a {config.Storage.RetentionDays}-day clip policy");
        Console.WriteLine($"  Clip days held        {last.ClipDays}");

        Console.WriteLine(result.HasSubstreamTier
            ? $"  Continuous days held  {last.ContinuousDays}, against {config.Storage.ContinuousRetentionDays}"
            : "  Continuous days held  none written - this fleet does not keep the substream");

        if (settled is not null && settled.Date != last.Date)
            Console.WriteLine($"  Stopped growing on    {settled.Date:yyyy-MM-dd}, and held there for the rest of the run");

        Console.WriteLine();

        if (result.FirstSqueeze is { } squeeze)
        {
            var day = (squeeze.Date - result.Days[0].Date).Days + 1;

            Console.WriteLine($"""
                  The volume ran out on day {day} of {days} and the space pass took over, oldest
                  first and never today. That is retention failing safe rather than retention
                  working - what it deletes from there on has not expired.
                """);

            // What the space pass had to take. On a two-tier site that is the safety net, which is
            // the expendable tier by design; on a motion-first one there is no such tier, so the
            // first thing it reaches for is a day folder of motion clips. Same sweep, same
            // ordering, and a materially different thing to tell somebody.
            Console.WriteLine(result.HasSubstreamTier
                ? $"""

                  So the policy in force is {last.ClipDays} days of clips and {last.ContinuousDays} of continuous, against the
                  {config.Storage.RetentionDays} and {config.Storage.ContinuousRetentionDays} written down. The substream tier goes first and goes almost
                  entirely: it is the expendable one by design, but a safety net that survives
                  a day is not much of a safety net. Shorten the written retention to something
                  that fits, quieten whatever is triggering, or find the space.
                """
                : $"""

                  So the policy in force is {last.ClipDays} days of clips, against the {config.Storage.RetentionDays} written down -
                  and every day of that difference is deleted early. This fleet keeps no
                  substream, so the space pass has no expendable tier to shed first: the
                  oldest thing it can reach for is a day folder of motion clips, which is
                  the evidence. Shorten the written retention to something that fits,
                  quieten whatever is triggering, or find the space - because the disk
                  filling is not a degraded safety net here, it is lost footage.
                """);

            // What would fit, at the same rate the drill is writing at rather than at the soak's.
            // The whole difficulty of this decision has been that it was made against a ceiling
            // nobody reaches and a floor everyone exceeds; a number is more use than either.
            var clipRate = cameras * clipPerCamera;
            var contRate = keeping * contPerCamera;
            var budget = diskGb - config.Storage.MinFreeGb - contRate * config.Storage.ContinuousRetentionDays;
            var fits = (int)Math.Floor(budget / Math.Max(0.001, clipRate));

            // Reserving room for the substream tier is right when there is one and is an invented
            // deduction when there is not - on this volume it was holding back about 270 GB for
            // footage nothing writes, so it understated what fits on top of overstating the rate.
            Console.WriteLine(fits >= 1
                ? result.HasSubstreamTier
                    ? $"\n  {fits} days of clips alongside the {config.Storage.ContinuousRetentionDays} of continuous would fit this volume with " +
                      $"nothing\n  deleted early. Re-run with --disk to price a bigger one."
                    : $"\n  {fits} days of clips would fit this volume with nothing deleted early. Re-run with\n" +
                      $"  --disk to price a bigger one."
                : $"\n  {config.Storage.ContinuousRetentionDays} days of continuous alone wants {contRate * config.Storage.ContinuousRetentionDays:0} GB of a {diskGb:0} GB volume, so the " +
                  $"clip\n  policy has nowhere to go. The substream retention is what has to move first.");
        }
        else
        {
            Console.WriteLine($"  The policy fits: {Gb(last.BytesHeld):0} GB held at steady state, " +
                              $"{Gb(last.FreeBytes):0} GB still free.");
        }

        return 0;
    }
    finally
    {
        if (result is not null)
            try { Directory.Delete(result.Root, recursive: true); } catch { }
    }

    static double Gb(long bytes) => bytes / 1024.0 / 1024 / 1024;
}


/// <summary>
/// Legal hold: footage retention must not touch, whatever the policy says and however full the
/// disk gets. The id is the same handle the archive and the review timeline already use, so a
/// clip can be found in one place and protected from another.
/// </summary>
int Hold_(string[] args)
{
    var config = OpenTrueViewConfig.Load();
    var ids = args.Skip(1).Where(a => !a.StartsWith('-')).ToList();

    if (args.Contains("--list") || ids.Count == 0)
    {
        var held = Holds.List(config);

        if (held.Count == 0)
        {
            Console.WriteLine("Nothing is on legal hold.\n");
            Console.WriteLine("  hold <clip-id> [reason]     protect one clip or segment from retention");
            Console.WriteLine("  hold --release <clip-id>    let it expire normally again");
            Console.WriteLine("\nClip ids come from 'clips'; segment ids from the review timeline.");
            return 0;
        }

        Console.WriteLine($"{held.Count} item(s) on legal hold, " +
                          $"{held.Sum(h => h.Bytes) / 1024.0 / 1024 / 1024:0.00} GB:\n");

        foreach (var hold in held)
            Console.WriteLine($"  {hold.Id}\n      {hold.Summary}");

        Console.WriteLine("\nRetention will keep the day folders these sit in, and delete the rest of");
        Console.WriteLine("their contents as normal.");
        return 0;
    }

    var release = args.Contains("--release");
    var reason = string.Join(' ', args.Skip(1).Where(a => !a.StartsWith('-')).Skip(1));

    var failed = 0;

    foreach (var id in release ? ids : ids.Take(1))
    {
        if (Holds.PathFor(config, id) is not { } path)
        {
            Console.Error.WriteLine($"No clip or segment with the id '{id}'.");
            Console.Error.WriteLine("Ids look like cam-22/2026-08-19/192_168_20_22-20260819-134345.mp4");
            failed++;
            continue;
        }

        if (release)
        {
            // Read it first: after the marker is gone, who placed it and why is unrecoverable,
            // and that is the entry somebody would most want a year from now.
            var releasing = Holds.Read(Holds.MarkerFor(path));

            if (Holds.Release(path))
            {
                Console.WriteLine($"Released {id}. It expires on the normal policy from now on.");
                EventLog.Write(EventLog.HoldReleased, Actor.AtTheConsole(), id, releasing?.Summary);
            }
            else
            {
                Console.WriteLine($"{id} was not on hold.");
            }

            continue;
        }

        var hold = Holds.Place(path, reason is { Length: > 0 } ? reason : null,
            by: Actor.AtTheConsole().Describe);

        EventLog.Write(EventLog.HoldPlaced, Actor.AtTheConsole(), id, hold.Reason);

        Console.WriteLine($"Held {id}");
        Console.WriteLine($"  {hold.Summary}");
        Console.WriteLine($"  marker  {Path.GetFileName(Holds.MarkerFor(path))}");
        Console.WriteLine("\nRetention will now keep this file, its index entry and its thumbnail, and");
        Console.WriteLine("will keep the day folder they sit in rather than deleting it whole.");
    }

    return failed > 0 ? 1 : 0;
}

int? SecondsArg(string[] a, int index) =>
    a.Length > index && int.TryParse(a[index], out var v) ? v : null;

string? Arg(string[] a, int index) => a.Length > index ? a[index] : null;

async Task<int> DiscoverAsync(int seconds)
{
    Console.WriteLine($"WS-Discovery, listening {seconds}s...\n");
    var devices = await Discovery.ProbeAsync(TimeSpan.FromSeconds(seconds), cts.Token);

    if (devices.Count == 0)
    {
        Console.WriteLine("""

            No cameras answered. Things worth checking:
              - Windows Firewall is blocking the inbound UDP reply (this is the usual cause)
              - the cameras are on a different VLAN/subnet, so multicast never reaches them
              - ONVIF/discovery is disabled in the camera's own settings

            If you know a camera's IP you can skip discovery entirely and run 'probe' directly.
            """);
        return 0;
    }

    Console.WriteLine($"Found {devices.Count} device(s):\n");
    foreach (var d in devices)
    {
        Console.WriteLine($"  {d.Address}");
        if (d.Name is not null) Console.WriteLine($"    name      {d.Name}");
        if (d.Model is not null) Console.WriteLine($"    hardware  {d.Model}");
        foreach (var x in d.XAddrs) Console.WriteLine($"    service   {x}");
        Console.WriteLine();
    }
    return 0;
}

async Task<int> ScanAsync(string subnet)
{
    subnet = subnet.TrimEnd('.');
    if (subnet.Count(c => c == '.') != 2)
    {
        Console.Error.WriteLine("Give the first three octets, e.g. 192.168.10");
        return 2;
    }

    Console.WriteLine($"Sweeping {subnet}.1-254 for camera ports...\n");
    var hits = await Scanner.SweepAsync(subnet, 1, 254, 400, cts.Token);

    if (hits.Count == 0)
    {
        Console.WriteLine("Nothing with an RTSP or vendor port open on this subnet.");
        return 0;
    }

    Console.WriteLine($"{hits.Count} candidate(s):\n");
    foreach (var h in hits)
        Console.WriteLine($"  {h.Address,-16} ports {string.Join(",", h.OpenPorts),-28} {h.Guess}");

    Console.WriteLine("\nNext: probe <ip> <user> <pass>");
    return 0;
}

async Task<int> ProbeAsync(string host, string? userArg, string? passArg)
{
    string user, pass, url;

    // A configured camera's id works here too, the way this file has claimed since `config add`
    // was written and the way `stream` had to be taught on 2026-08-20. It was the same gap: the
    // tool for asking a camera what it is wanted its credentials typed in, on a fleet whose
    // credentials are in DPAPI precisely so nobody has to know them - and half of what `probe`
    // reports needs authentication, so without this it quietly reports less than it could.
    if (OpenTrueViewConfig.Exists() && OpenTrueViewConfig.Load().Find(host) is { } cam)
    {
        if (cam.Password.Reveal(w => Console.Error.WriteLine($"password: {w}")) is not { } stored)
        {
            Console.Error.WriteLine($"Could not read {cam.Id}'s password. Run 'config passwd {cam.Id}'.");
            return 1;
        }

        (user, pass) = (cam.Username ?? "admin", stored);
        url = cam.DeviceServiceUrl ?? await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, cts.Token);
        Console.WriteLine($"{cam.Display}   [configured camera]");
    }
    else
    {
        (user, pass) = Credentials.Resolve(userArg, passArg);
        url = await OnvifDevice.ResolveDeviceUrlAsync(host, cts.Token);
    }

    Console.WriteLine($"Device service: {url}\n");

    var dev = new OnvifDevice(url, user, pass);

    Console.WriteLine("== Device ==");
    foreach (var (k, v) in await dev.GetDeviceInformationAsync(cts.Token))
        Console.WriteLine($"  {k,-16} {v}");

    // Which camera this is, as opposed to where it is. Four units on this fleet answer to the
    // same model string, so the address is the only thing telling them apart until now.
    if (await dev.GetMacAddressAsync(cts.Token) is { } mac)
        Console.WriteLine($"  {"MAC",-16} {mac}");

    await dev.ResolveServicesAsync(cts.Token);
    Console.WriteLine($"\n  media service   {dev.MediaUrl ?? "(none)"}");
    Console.WriteLine($"  media2 service  {dev.Media2Url ?? "(none)"}");
    Console.WriteLine($"  events service  {dev.EventsUrl ?? "(none)"}");

    Console.WriteLine("\n== Stream profiles ==");
    var profiles = await dev.GetProfilesAsync(cts.Token);
    foreach (var p in profiles)
    {
        var gop = p.GovLength > 0 && p.FrameRate > 0
            ? $"{p.GovLength} frames (~{p.GovLength / p.FrameRate:0.0}s)"
            : p.GovLength > 0 ? $"{p.GovLength} frames" : "(not reported)";

        // Both codecs are supported (see CLAUDE.md), but which one a camera uses decides
        // which depacketiser and which fMP4 sample entry the recorder needs, so it is worth
        // calling out rather than leaving to be read off the profile list.
        var codec = p.Encoding is null or "" ? "(not reported)" : p.Encoding;
        var codecFlag = p.Encoding is { } e && e.Contains("265", StringComparison.OrdinalIgnoreCase)
            ? "   <-- HEVC path: FU 49 / AP 48, IDR 16-21, hvc1/hvcC"
            : "";

        // A GOP longer than one second of frames costs pre-roll accuracy one-for-one.
        var govFlag = p.GovLength > 0 && p.FrameRate > 0 && p.GovLength > p.FrameRate * 1.5
            ? $"   <-- {p.GovLength / p.FrameRate:0.0}s GOP; set to {Math.Round(p.FrameRate)} for ~1s pre-roll"
            : "";

        Console.WriteLine($"\n  [{p.Name}]  token={p.Token}");
        Console.WriteLine($"    codec       {codec}{codecFlag}");
        Console.WriteLine($"    resolution  {p.Width}x{p.Height} @ {p.FrameRate:0.#} fps");
        Console.WriteLine($"    bitrate     {(p.Bitrate > 0 ? p.Bitrate + " kbps" : "(not reported)")}");
        Console.WriteLine($"    keyframes   {gop}{govFlag}");
        Console.WriteLine($"    rtsp        {p.StreamUri ?? "(none)"}");
        if (p.SnapshotUri is not null) Console.WriteLine($"    snapshot    {p.SnapshotUri}");
    }

    Console.WriteLine("\n== Event topics ==");
    try
    {
        var topics = await dev.GetEventTopicsAsync(cts.Token);
        if (topics.Count == 0)
        {
            Console.WriteLine("  (camera reported no topic set)");
        }
        else
        {
            foreach (var t in topics.OrderBy(t => t)) Console.WriteLine($"  {t}");

            var smart = topics.Where(t => new[]
                { "Human", "Person", "Pedestrian", "Vehicle", "Car", "Face", "Object", "Classif", "Smart", "Intrusion", "LineDetector", "FieldDetector" }
                .Any(w => t.Contains(w, StringComparison.OrdinalIgnoreCase))).ToList();

            Console.WriteLine(smart.Count > 0
                ? $"\n  >> {smart.Count} topic(s) look like smart/object detection:\n" +
                  string.Join("\n", smart.Select(s => "     " + s))
                : "\n  >> No object-classification topics advertised. Basic motion only, or the\n" +
                  "     camera hides smart events behind its vendor API rather than ONVIF.");
        }
    }
    catch (Exception ex)
    {
        Console.WriteLine($"  (failed: {ex.Message})");
    }

    Console.WriteLine();
    return 0;
}

async Task<int> EventsAsync(string host, string? userArg, string? passArg, int seconds)
{
    var (user, pass) = Credentials.Resolve(userArg, passArg);
    var url = await OnvifDevice.ResolveDeviceUrlAsync(host, cts.Token);
    var dev = new OnvifDevice(url, user, pass);
    await dev.ResolveServicesAsync(cts.Token);

    if (dev.EventsUrl is null)
    {
        Console.Error.WriteLine("Camera exposes no ONVIF events service.");
        return 1;
    }

    var monitor = new EventMonitor(dev.EventsUrl, user, pass);
    var pullPoint = await monitor.SubscribeAsync(TimeSpan.FromSeconds(120), cts.Token);
    Console.WriteLine($"Subscribed: {pullPoint}");
    Console.WriteLine($"Watching for {seconds}s. Walk in front of the camera, drive past it, wave.");
    Console.WriteLine("Ctrl+C to stop early.\n");

    var deadline = DateTime.UtcNow.AddSeconds(seconds);
    var nextRenew = DateTime.UtcNow.AddSeconds(60);
    var count = 0;

    try
    {
        while (DateTime.UtcNow < deadline && !cts.IsCancellationRequested)
        {
            if (DateTime.UtcNow >= nextRenew)
            {
                await monitor.RenewAsync(TimeSpan.FromSeconds(120), cts.Token);
                nextRenew = DateTime.UtcNow.AddSeconds(60);
            }

            var events = await monitor.PullAsync(TimeSpan.FromSeconds(15), 50, cts.Token);

            foreach (var e in events)
            {
                count++;
                var state = e.IsActive switch { true => "START", false => "stop ", _ => "     " };
                var cls = e.ObjectClass is { } c ? $"  <{c}>" : "";

                // Whether this topic would actually cut a clip is the thing people are here to
                // find out. Most of what a PullPoint subscription carries is camera status, and
                // it is not obvious from the topic name which is which.
                var verdict = e.IsInitialState ? "  [initial state, never a trigger]"
                    : EventTopics.IsRecordable(e.Topic) ? ""
                    : "  [not a trigger]";

                Console.WriteLine($"{e.Utc.ToLocalTime():HH:mm:ss.fff}  {state}  {ShortTopic(e.Topic)}{cls}{verdict}");

                foreach (var (k, v) in e.Data)
                    Console.WriteLine($"                          {k} = {Clip(v)}");
            }
        }
    }
    finally
    {
        await monitor.UnsubscribeAsync(CancellationToken.None);
    }

    Console.WriteLine($"\n{count} event(s) in {seconds}s.");
    Console.WriteLine("Topics marked [not a trigger] are camera status, not detection. If one of them\n" +
                      "really is this camera's detector: config set <camera> triggerTopics <fragment>");
    if (count == 0)
        Console.WriteLine("Nothing fired - motion detection may be disabled in the camera's own settings,\n" +
                          "or its zones/schedule exclude the area you were moving in.");
    return 0;
}

string ShortTopic(string topic) =>
    topic.Contains(':') ? topic[(topic.IndexOf(':') + 1)..] : topic;

string Clip(string v) => v.Length <= 90 ? v : v[..90] + "...";

/// <summary>
/// Pulls live video off a camera and runs it through the depacketiser, so the RTSP client
/// and both codec paths can be verified against real hardware rather than a fixture.
/// The GOP it measures is the *observed* keyframe spacing, which is the number that actually
/// governs pre-roll accuracy - ONVIF's GovLength is only the camera's intention.
/// </summary>
async Task<int> StreamAsync(string target, int seconds, bool keepalive, bool withAudio = false)
{
    string user, pass;
    Uri url;

    // A configured camera's id works here, the way it does everywhere else. It did not until
    // 2026-08-20, which meant the one instrument for asking "what is this camera actually
    // sending" needed its credentials typed in - and on this fleet they are in DPAPI precisely so
    // that nobody has to know them. It defaults to the substream, because that is the one the
    // continuous tier records and the one worth interrogating; --main asks for the other.
    if (OpenTrueViewConfig.Exists() && OpenTrueViewConfig.Load() is { } config && config.Find(target) is { } cam)
    {
        var wanted = args.Contains("--main") ? cam.Record : cam.View;

        if (wanted?.Uri is not { Length: > 0 } uri)
        {
            Console.Error.WriteLine($"{cam.Id} has no {(args.Contains("--main") ? "record" : "view")} stream in the config.");
            return 1;
        }

        if (cam.Password.Reveal(w => Console.Error.WriteLine($"password: {w}")) is not { } stored)
        {
            Console.Error.WriteLine($"Could not read {cam.Id}'s password. Run 'config passwd {cam.Id}'.");
            return 1;
        }

        (user, pass, url) = (cam.Username ?? "admin", stored, new Uri(uri));
        Console.WriteLine($"{cam.Display}   {wanted.Width}x{wanted.Height} {wanted.Codec}   [configured camera]");
    }
    else
    {
        (user, pass) = Credentials.Resolve(null, null);

        url = target.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)
            ? new Uri(target)
            : new Uri($"rtsp://{target}:554/");
    }

    Console.WriteLine($"RTSP {url}");
    Console.WriteLine($"Streaming for {seconds}s. Ctrl+C to stop early.\n");

    using var client = new RtspClient(url, user, pass, keepalive);
    await client.ConnectAsync(cts.Token);

    var media = await client.DescribeAsync(cts.Token);
    var video = media.FirstOrDefault(m => m.IsVideo);

    if (video is null)
    {
        Console.Error.WriteLine("No video media section in the SDP.");
        return 1;
    }

    Console.WriteLine($"  codec       {video.Codec} @ {video.ClockRate} Hz  (payload type {video.PayloadType})");
    Console.WriteLine($"  control     {video.Control ?? "(session)"}");
    Console.WriteLine($"  sdp params  {video.ParameterSets.Count} set(s) out of band");

    // Everything else the camera offered on this stream, which until 2026-08-21 was parsed and
    // then silently dropped. It matters for one question in particular: audio is a backlog item
    // and a two-party-consent exposure, and whether these cameras actually *offer* an audio track
    // on RTSP is not answerable from the ONVIF AudioEncoderConfiguration - which several of them
    // populate fully while sending no audio media section at all. Same standing rule as the
    // codec: ONVIF is a statement of intent and the SDP is what is about to arrive.
    foreach (var other in media.Where(m => !m.IsVideo))
        Console.WriteLine($"  also offers {other.Kind} {other.Codec ?? "?"} @ {other.ClockRate} Hz  " +
                          $"(payload type {other.PayloadType}) - not recorded");

    if (media.Count == 1)
        Console.WriteLine("  also offers nothing else - video only on this stream");

    DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
    {
        "H264" => new H264Depacketiser(),
        "H265" or "HEVC" => new H265Depacketiser(),
        var other => throw new RtspException($"Unsupported codec '{other}'. Only H264 and H265 are handled.")
    };
    depack.SeedParameterSets(video.ParameterSets);

    await client.SetupAsync(video, cts.Token);

    // The audio track, when there is one and it was asked for. Set up second so video keeps
    // channel 0 and nothing about the existing path moves.
    var audioMedia = media.FirstOrDefault(m => m.IsAudio);
    AudioDepacketiser? audioDepack = null;
    var audioChannel = -1;

    if (withAudio && audioMedia is not null)
    {
        audioDepack = AudioDepacketiser.For(audioMedia);

        if (audioDepack is null)
        {
            Console.WriteLine($"  audio       {audioMedia.Codec} is not a format this can read - not requested");
        }
        else
        {
            await client.SetupAsync(audioMedia, cts.Token, channel: 2);
            audioChannel = client.Interleaved[audioMedia];
            Console.WriteLine($"  audio       {audioDepack.Kind} {audioDepack.ClockRate} Hz, " +
                              $"{audioDepack.Channels} ch, interleaved channel {audioChannel}");
        }
    }
    else if (withAudio)
    {
        Console.WriteLine("  audio       this stream offers none");
    }

    Console.WriteLine($"  session     {client.SessionId}  (camera timeout {client.SessionTimeout.TotalSeconds:0}s)");
    Console.WriteLine($"  keepalive   {(keepalive ? client.KeepaliveMethod + $" every {Math.Max(5, client.SessionTimeout.TotalSeconds / 2):0}s" : "DISABLED")}");
    await client.PlayAsync(cts.Token);
    Console.WriteLine("  playing\n");

    var buffer = new PreRollBuffer(TimeSpan.FromSeconds(20));

    var packets = 0;
    var frames = 0;
    var keyframes = 0;
    long bytes = 0;
    DateTimeOffset? firstFrame = null;
    DateTimeOffset? lastKey = null;
    var gaps = new List<double>();

    // The RTP clock, tracked separately from arrival time on purpose.
    //
    // Everything this tool reported until now was measured from when a frame *arrived*, which is
    // exactly the thing the recorder deliberately does not use: sample durations come from RTP
    // timestamps, so that network jitter is never baked into a file as real timing. The
    // consequence is that a camera whose RTP clock has stopped advancing looks perfectly healthy
    // here - right frame rate, right GOP, right bitrate - and writes files in which every sample
    // has zero duration. Which is what cam-20 and cam-32 are doing.
    uint? firstRtp = null, lastRtp = null;
    var rtpSteps = new List<long>();

    var audioPackets = 0;
    var audioUnits = 0;
    long audioBytes = 0;
    long audioSamples = 0;
    uint? audioFirstRtp = null, audioLastRtp = null;
    var audioSizes = new List<int>();

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
    deadline.CancelAfter(TimeSpan.FromSeconds(seconds));

    try
    {
        await foreach (var packet in client.ReadPacketsAsync(deadline.Token))
        {
            packets++;
            var now = DateTimeOffset.UtcNow;

            if (packet.Channel == audioChannel && audioDepack is not null)
            {
                foreach (var au in audioDepack.Push(packet.Payload, packet.Timestamp, now))
                {
                    audioUnits++;
                    audioBytes += au.Data.Length;
                    audioSamples += au.Samples;
                    audioFirstRtp ??= au.RtpTimestamp;
                    audioLastRtp = au.RtpTimestamp;
                    audioSizes.Add(au.Data.Length);
                }

                audioPackets++;
                continue;
            }

            if (packet.Channel != 0) continue;

            if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, now) is not { } frame) continue;

            frames++;
            bytes += frame.Size;
            firstFrame ??= frame.Utc;
            buffer.Add(frame);

            firstRtp ??= frame.RtpTimestamp;
            if (lastRtp is { } previous) rtpSteps.Add((long)frame.RtpTimestamp - previous);
            lastRtp = frame.RtpTimestamp;

            if (!frame.IsKeyframe) continue;

            keyframes++;
            if (lastKey is { } prev) gaps.Add((frame.Utc - prev).TotalSeconds);
            lastKey = frame.Utc;
        }
    }
    catch (OperationCanceledException) { /* the deadline, not a failure */ }
    catch (RtspException ex) { Console.Error.WriteLine($"\nstream ended: {ex.Message}"); }
    finally
    {
        await client.TeardownAsync(CancellationToken.None);
    }

    var elapsed = firstFrame is { } f && frames > 0 ? (DateTimeOffset.UtcNow - f).TotalSeconds : seconds;

    Console.WriteLine("== Received ==");
    Console.WriteLine($"  rtp packets   {packets}");
    Console.WriteLine($"  frames        {frames}   ({frames / Math.Max(elapsed, 0.001):0.0} fps)");
    Console.WriteLine($"  keyframes     {keyframes}");
    Console.WriteLine($"  video bytes   {bytes / 1024.0 / 1024.0:0.00} MB   ({bytes * 8 / Math.Max(elapsed, 0.001) / 1_000_000:0.00} Mbps)");
    Console.WriteLine($"  param sets    {depack.ParameterSets.Count} (SDP + in-band, de-duplicated)");
    Console.WriteLine($"  keepalives    {client.KeepalivesSent} sent");

    if (gaps.Count > 0)
    {
        Console.WriteLine($"\n  observed GOP  {gaps.Average():0.00}s avg, {gaps.Min():0.00}s min, {gaps.Max():0.00}s max");
        Console.WriteLine($"  gap sequence  {string.Join("  ", gaps.Select(g => g.ToString("0.00")))}");
        Console.WriteLine($"  worst-case pre-roll overshoot is one GOP: ~{gaps.Max():0.0}s");
    }
    else if (keyframes <= 1)
    {
        Console.WriteLine("\n  Not enough keyframes to measure a GOP - try a longer run.");
    }

    // What the recorder would actually write into a file. Reported whether or not it looks wrong,
    // because the failure it exists to catch is one where every other number on this page is right.
    if (video.ClockRate > 0 && rtpSteps.Count > 0)
    {
        var advanced = (long)(lastRtp!.Value - firstRtp!.Value);
        var span = advanced / (double)video.ClockRate;
        var stalled = rtpSteps.Count(s => s == 0);

        if (audioDepack is not null)
        {
            Console.WriteLine("\n== Audio ==\n");

            var audioSpan = audioFirstRtp is { } af && audioLastRtp is { } al
                ? (al - af) / (double)audioDepack.ClockRate : 0;

            Console.WriteLine($"  format      {audioDepack.Kind} {audioDepack.ClockRate} Hz, {audioDepack.Channels} ch");
            Console.WriteLine($"  packets     {audioPackets}  ->  {audioUnits} access unit(s)");
            Console.WriteLine($"  bytes       {audioBytes:N0}  ({audioBytes * 8.0 / Math.Max(1, audioSpan) / 1000:0.#} kbps)");

            // The check that matters, and the only one that catches a misread payload. Samples
            // divided by the declared rate must equal the wall clock the packets arrived over -
            // if the AU headers were read wrongly, or the rate taken from the payload type
            // instead of the rtpmap, this is where it shows as a factor of two or worse.
            var bySamples = audioSamples / (double)audioDepack.ClockRate;

            Console.WriteLine($"  duration    {bySamples:0.00}s of samples against " +
                              $"{audioSpan:0.00}s of RTP clock");

            if (audioUnits > 0 && audioSpan > 1)
            {
                var ratio = bySamples / audioSpan;
                Console.WriteLine(Math.Abs(ratio - 1) < 0.05
                    ? $"  .           the two agree ({ratio:0.000}x) - the payload is being read correctly"
                    : $"  !           they disagree by {ratio:0.00}x - the payload is being misread, or the "
                      + "rate is wrong");
            }

            if (audioSizes.Count > 0)
            {
                audioSizes.Sort();
                Console.WriteLine($"  unit size   {audioSizes[0]} to {audioSizes[^1]} bytes, " +
                                  $"median {audioSizes[audioSizes.Count / 2]}");
            }

            if (audioUnits == 0)
                Console.WriteLine("  !           the track was set up and produced nothing - the camera " +
                                  "advertises audio it does not send");
        }

        Console.WriteLine($"\n== RTP clock ==  (what gets written into the file as timing)\n");
        Console.WriteLine($"  advanced      {advanced} ticks at {video.ClockRate} Hz = {span:0.00}s");
        Console.WriteLine($"  against       {elapsed:0.00}s of arrivals");
        Console.WriteLine($"  step          {rtpSteps.Average():0} ticks median-ish " +
                          $"({rtpSteps.Average() / video.ClockRate:0.000}s between frames)");

        if (stalled > 0)
            Console.WriteLine($"  !  {stalled} of {rtpSteps.Count} frames did not advance the clock at all");

        if (rtpSteps.Any(s => s < 0))
            Console.WriteLine($"  !  {rtpSteps.Count(s => s < 0)} frames went backwards");

        // A camera whose RTP clock is frozen records perfectly and plays back as nothing.
        if (span < elapsed * 0.5)
        {
            Console.WriteLine($"\n  This camera's RTP clock is not keeping up with real time. Every sample");
            Console.WriteLine($"  duration written from it will be wrong, and if the clock is stopped");
            Console.WriteLine($"  outright the file will have no timing at all - it will hold the frames");
            Console.WriteLine($"  and report a duration of zero. Power-cycle the camera and re-measure.");
        }
        else if (Math.Abs(span - elapsed) < elapsed * 0.1)
        {
            Console.WriteLine($"\n  Tracking real time to within 10%, which is what it should do.");
        }
    }

    Console.WriteLine($"\n  pre-roll buffer holds {buffer.Count} frames, {buffer.Bytes / 1024.0 / 1024.0:0.0} MB, {buffer.Span.TotalSeconds:0.0}s");

    if (frames == 0)
    {
        Console.Error.WriteLine("\nNo frames assembled. The transport connected but nothing decoded -\n" +
                                "check the codec above is one we handle.");
        return 1;
    }

    return 0;
}

/// <summary>
/// Records a live stream to a fragmented MP4, exercising the whole chain end to end:
/// RTSP -> depacketiser -> PreRollBuffer -> fMP4 on disk.
///
/// Fragments are cut on keyframe boundaries, because that is the only place a fragment can
/// legally begin, and it is also what makes a truncated file play up to its last whole GOP.
/// </summary>
async Task<int> RecordAsync(string target, int seconds, string? outPath)
{
    var (user, pass) = Credentials.Resolve(null, null);

    var url = target.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)
        ? new Uri(target)
        : new Uri($"rtsp://{target}:554/");

    var path = outPath ?? $"opentrueview-{DateTime.Now:yyyyMMdd-HHmmss}.mp4";

    using var client = new RtspClient(url, user, pass);
    await client.ConnectAsync(cts.Token);

    var video = (await client.DescribeAsync(cts.Token)).FirstOrDefault(m => m.IsVideo)
        ?? throw new RtspException("No video media section in the SDP.");

    DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
    {
        "H264" => new H264Depacketiser(),
        "H265" or "HEVC" => new H265Depacketiser(),
        var other => throw new RtspException($"Unsupported codec '{other}'.")
    };
    depack.SeedParameterSets(video.ParameterSets);

    await client.SetupAsync(video, cts.Token);
    await client.PlayAsync(cts.Token);

    Console.WriteLine($"RTSP {url}");
    Console.WriteLine($"  codec       {video.Codec}");
    Console.WriteLine($"  recording   {seconds}s -> {path}\n");

    var buffer = new PreRollBuffer(TimeSpan.FromSeconds(20));
    var gop = new List<EncodedFrame>();

    Fmp4Writer? writer = null;
    FileStream? file = null;

    var frames = 0;
    var keyframes = 0;
    long written = 0;

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
    deadline.CancelAfter(TimeSpan.FromSeconds(seconds));

    try
    {
        await foreach (var packet in client.ReadPacketsAsync(deadline.Token))
        {
            if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                is not { } frame) continue;

            frames++;
            buffer.Add(frame);

            if (frame.IsKeyframe)
            {
                keyframes++;

                // The init segment can only be written once the parameter sets have arrived,
                // which for some cameras is not until the first in-band keyframe.
                if (writer is null)
                {
                    file = Fmp4Writer.CreateOutput(path);
                    writer = new Fmp4Writer(file, video.Codec!, depack.ParameterSets);

                    if (!(writer.Width > 0 && writer.Height > 0))
                    {
                        Console.Error.WriteLine("Could not read dimensions from the SPS; refusing to write\n" +
                                                "a file with a zero-sized track.");
                        return 1;
                    }

                    Console.WriteLine($"  init        {writer.Codec} {writer.Width}x{writer.Height}, " +
                                      $"{depack.ParameterSets.Count} parameter set(s)");
                    writer.WriteInitSegment();
                }
                else if (gop.Count > 0)
                {
                    writer.WriteFragment(gop);
                    written += gop.Sum(f => (long)f.Size);
                    gop.Clear();
                }
            }

            if (writer is not null) gop.Add(frame);
        }
    }
    catch (OperationCanceledException) { /* the deadline */ }
    catch (RtspException ex) { Console.Error.WriteLine($"\nstream ended: {ex.Message}"); }
    finally
    {
        await client.TeardownAsync(CancellationToken.None);

        if (writer is not null && gop.Count > 0)
        {
            writer.WriteFragment(gop);
            written += gop.Sum(f => (long)f.Size);
        }

        file?.Dispose();
    }

    if (writer is null)
    {
        Console.Error.WriteLine("No keyframe arrived, so nothing could be written. Try a longer run -\n" +
                                "a clip must begin on a keyframe.");
        return 1;
    }

    var size = new FileInfo(path).Length;

    Console.WriteLine($"\n== Wrote {path} ==");
    Console.WriteLine($"  frames        {frames}  ({keyframes} keyframes)");
    Console.WriteLine($"  fragments     {writer.FragmentsWritten}");
    Console.WriteLine($"  video payload {written / 1024.0 / 1024.0:0.00} MB");
    Console.WriteLine($"  file on disk  {size / 1024.0 / 1024.0:0.00} MB");
    Console.WriteLine($"  overhead      {(size - written) * 100.0 / Math.Max(written, 1):0.0}% of payload");

    return 0;
}

/// <summary>
/// The recorder proper: ONVIF motion events driving clip capture off the main stream, with
/// pre-roll pulled out of the rolling buffer so a clip starts before its own trigger.
/// </summary>
async Task<int> WatchAsync(string host, int seconds, string? outDir)
{
    // A configured camera can be named by its id, and then everything - login, which profile
    // records, pre-roll, trigger filter - comes from the config rather than from defaults.
    // This is the command people reach for when checking one camera's tuning, so it should
    // exercise that camera's real settings, not a generic approximation of them.
    if (OpenTrueViewConfig.Exists() && OpenTrueViewConfig.Load().Find(host) is { } configured)
        return await WatchConfiguredAsync(configured, seconds, outDir);

    var (user, pass) = Credentials.Resolve(null, null);

    var url = await OnvifDevice.ResolveDeviceUrlAsync(host, cts.Token);
    var dev = new OnvifDevice(url, user, pass);
    await dev.ResolveServicesAsync(cts.Token);

    if (dev.EventsUrl is null)
    {
        Console.Error.WriteLine("Camera exposes no ONVIF events service, so nothing can trigger a clip.");
        return 1;
    }

    // Record the main stream, per the dual-stream decision: the substream exists for the live
    // wall and for our own motion detection later, but evidence comes off the main stream.
    var profiles = await dev.GetProfilesAsync(cts.Token);
    var main = profiles
        .Where(p => p.StreamUri is not null)
        .OrderByDescending(p => (long)p.Width * p.Height)
        .FirstOrDefault();

    if (main?.StreamUri is null)
    {
        Console.Error.WriteLine("No profile advertised an RTSP URL.");
        return 1;
    }

    var dir = outDir ?? ".";
    Directory.CreateDirectory(dir);

    var options = new ClipOptions { OutputDirectory = dir };

    Console.WriteLine($"Watching {host} for {seconds}s");
    Console.WriteLine($"  stream      {main.Name} {main.Width}x{main.Height} {main.Encoding}");
    Console.WriteLine($"  rtsp        {main.StreamUri}");
    Console.WriteLine($"  events      {dev.EventsUrl}");
    Console.WriteLine($"  pre-roll    {options.PreRoll.TotalSeconds:0}s   " +
                      $"post-roll {options.PostRoll.TotalSeconds:0}s   merge {options.MergeWindow.TotalSeconds:0}s");
    Console.WriteLine($"  output      {Path.GetFullPath(dir)}\n");

    var recorder = new ClipRecorder(new Uri(main.StreamUri), dev.EventsUrl, user, pass, options);
    recorder.Log += m => Console.WriteLine($"  [{DateTime.Now:HH:mm:ss}] {m}");

    await recorder.RunAsync(TimeSpan.FromSeconds(seconds), cts.Token);

    Console.WriteLine($"\n== {recorder.Clips.Count} clip(s) from {recorder.EventsSeen} event(s) ==");
    if (recorder.EventPumpRestarts > 0)
        Console.WriteLine($"  event subscription was re-established {recorder.EventPumpRestarts} time(s)");
    if (recorder.EventsIgnored > 0)
        Console.WriteLine($"  {recorder.EventsIgnored} ignored by the object-class filter");

    foreach (var c in recorder.Clips)
        Console.WriteLine($"  {Path.GetFileName(c.Path),-44} {c.Length.TotalSeconds,6:0.0}s  " +
                          $"{c.Frames,5} frames  {c.Fragments,3} frags  {c.Bytes / 1024.0 / 1024.0,7:0.00} MB" +
                          $"{(c.Trigger is null ? "" : "  <" + c.Trigger + ">")}");

    if (recorder.Clips.Count == 0 && recorder.EventsSeen == 0)
        Console.WriteLine("  No events fired at all. Motion detection may be disabled in the camera's\n" +
                          "  own settings, or its zones exclude where you were moving.");

    return 0;
}

/// <summary>
/// Live view of the pixel motion detector, for cameras that report no motion of their own.
///
/// This is a tuning instrument. Sensitivity cannot be chosen from a desk - it depends on what
/// is in frame, how far away it is, and what the wind does to it - so the only useful thing to
/// offer is a meter that shows the score while somebody walks around in front of the camera.
/// It runs on the substream, which is what the detector uses in production.
/// </summary>
async Task<int> MotionAsync(string target, int seconds, string[] argv)
{
    double? FlagValue(string name)
    {
        for (var i = 0; i < argv.Length - 1; i++)
            if (argv[i] == "--" + name && double.TryParse(argv[i + 1], out var v)) return v;
        return null;
    }

    string? FlagText(string name)
    {
        for (var i = 0; i < argv.Length - 1; i++)
            if (argv[i] == "--" + name) return argv[i + 1];
        return null;
    }

    // A configured camera's own tuning is the starting point, and flags override it. Without
    // this the meter showed the built-in 0.25% while the recorder used whatever the camera was
    // set to, so the instrument for tuning a camera was the one thing not reading its tuning.
    var configured = OpenTrueViewConfig.Exists() ? OpenTrueViewConfig.Load() : null;
    var camera = configured?.Find(target);

    var baseOptions = camera is not null && configured is not null
        ? configured.PixelMotionFor(camera)
        : new PixelMotionOptions();

    var optionsForFile = baseOptions with
    {
        AreaThreshold = FlagValue("threshold") ?? baseOptions.AreaThreshold,
        PixelThreshold = (int)(FlagValue("pixel") ?? baseOptions.PixelThreshold),
        Fps = (int)(FlagValue("fps") ?? baseOptions.Fps)
    };

    // Tuning against recorded footage, rather than against whatever happens to be in front of
    // the camera right now. 'motion --file <clip>' answers "would this threshold have caught
    // the thing we missed", which is the question that actually gets asked.
    if (FlagText("file") is { } clipPath)
        return await MotionFromFileAsync(clipPath, optionsForFile, argv.Contains("--explain"));

    Uri url;
    string user, pass;
    var label = target;

    if (camera is { } cam)
    {
        if (cam.View?.Uri is not { Length: > 0 } viewUri)
        {
            Console.Error.WriteLine($"{cam.Id} has no substream, and motion detection runs on the substream.");
            return 1;
        }

        if (cam.Password.Reveal(w => Console.Error.WriteLine($"password: {w}")) is not { } p)
        {
            Console.Error.WriteLine($"Could not read {cam.Id}'s password. Run 'config passwd {cam.Id}'.");
            return 1;
        }

        url = new Uri(viewUri);
        user = cam.Username;
        pass = p;
        label = $"{cam.Display}  {cam.View.Summary}";
    }
    else
    {
        (user, pass) = Credentials.Resolve(null, null);
        url = target.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)
            ? new Uri(target)
            : new Uri($"rtsp://{target}:554/");
    }

    var options = optionsForFile;
    var mapping = argv.Contains("--map");

    Console.WriteLine($"Motion detection {(mapping ? "map" : "preview")} - {label}");
    Console.WriteLine($"  rtsp        {url}");
    Console.WriteLine($"  trigger     above {options.AreaThreshold:P1} of the frame changing by " +
                      $"{options.PixelThreshold}/255");

    if (options.IgnoreRegions.Count > 0)
    {
        var configuredMask = Mask.Build(options.IgnoreRegions, options.Width, options.Height);
        Console.WriteLine($"  zone        ignoring {options.IgnoreRegions.Count} region(s), " +
                          $"watching {configuredMask.WatchedFraction:P0} of the picture");
        foreach (var r in options.IgnoreRegions)
            Console.WriteLine($"              {r.Format(),-24} {r.Describe()}");
    }

    Console.WriteLine(mapping
        ? $"  mapping     {seconds}s, then reporting where the change was.\n"
        : $"  watching    {seconds}s. Walk in front of the camera.\n");

    using var client = new RtspClient(url, user, pass);
    await client.ConnectAsync(cts.Token);

    var video = (await client.DescribeAsync(cts.Token)).FirstOrDefault(m => m.IsVideo)
        ?? throw new RtspException("No video media in the SDP.");

    DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
    {
        "H264" => new H264Depacketiser(),
        "H265" or "HEVC" => new H265Depacketiser(),
        var other => throw new RtspException($"Unsupported codec '{other}'.")
    };
    depack.SeedParameterSets(video.ParameterSets);

    await client.SetupAsync(video, cts.Token);
    await client.PlayAsync(cts.Token);

    using var detector = new PixelMotionDetector(video.Codec!, options);
    detector.Log += m => Console.WriteLine($"  {m}");

    // The map is collected over the *whole* picture even when a zone is already configured -
    // otherwise a second hot spot could never be found, because the first zone would be hiding
    // the evidence for it.
    var map = mapping ? new MotionMap(options with { IgnoreRegions = [] }) : null;
    if (map is not null) detector.Decoded += f => map.Add(f);

    var bursts = 0;
    var inMotion = false;
    DateTimeOffset lastMotion = default;

    detector.Analysed += e =>
    {
        if (mapping)
        {
            // A line per frame would be three hundred lines of meter in front of the answer.
            if (detector.FramesAnalysed % 20 == 0) Console.Write(".");
            return;
        }

        // A 40-column meter, log-ish so the quiet end is still readable.
        var filled = (int)Math.Round(Math.Min(1, e.Score / 0.08) * 40);
        var bar = new string('#', filled).PadRight(40, '.');

        // Read off the detector's own verdict, not re-derived from the score: a large
        // one-signed change is held for a frame before it is judged, so the meter would
        // otherwise shout MOTION at the exact frames that are about to be ruled lighting.
        var tag = e.Suppressed ? "  <- lighting, suppressed"
                : e.IsMotion ? "  <- MOTION"
                : e.Score > options.AreaThreshold ? "  <- holding one frame" : "";

        Console.WriteLine($"  {DateTime.Now:HH:mm:ss}  {e.Score,7:P2}  {bar}{tag}");
    };

    detector.Motion += e =>
    {
        if (!inMotion || e.Utc - lastMotion > TimeSpan.FromSeconds(5)) bursts++;
        inMotion = true;
        lastMotion = e.Utc;
    };

    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cts.Token);
    deadline.CancelAfter(TimeSpan.FromSeconds(seconds));

    var analysis = detector.RunAsync(deadline.Token);

    try
    {
        await foreach (var packet in client.ReadPacketsAsync(deadline.Token))
            if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                is { } frame)
                detector.Push(frame);
    }
    catch (OperationCanceledException) { }
    catch (RtspException ex) { Console.Error.WriteLine($"\nstream ended: {ex.Message}"); }
    finally
    {
        await client.TeardownAsync(CancellationToken.None);
        try { await analysis; } catch (OperationCanceledException) { }
    }

    Console.WriteLine($"\n\n== {detector.FramesAnalysed} frame(s) analysed ==");
    Console.WriteLine($"  motion frames    {detector.MotionFrames}  in roughly {bursts} burst(s)");
    Console.WriteLine($"  suppressed       {detector.SuppressedFrames} (whole-frame lighting changes)");
    Console.WriteLine($"  dropped          {detector.FramesDropped} (decoder behind; detection only)");

    if (detector.FramesAnalysed == 0)
        Console.WriteLine("\n  Nothing decoded. Check ffmpeg is on PATH - it is used as a subprocess for this.");
    else if (map is not null)
        ReportMap(map, options, camera?.Id ?? target);
    else if (detector.MotionFrames == 0)
        Console.WriteLine($"\n  Never triggered. Lower the threshold: motion {target} {seconds} --threshold 0.001");

    return 0;
}

/// <summary>
/// Prints where the change was and what ignoring it would buy. The before/after is replayed
/// through the real differencer rather than estimated, because "40 bursts becomes 9" is the
/// only line here that decides anything.
/// </summary>
void ReportMap(MotionMap map, PixelMotionOptions options, string cameraId)
{
    if (map.ChangedPixels == 0)
    {
        Console.WriteLine("\n  Nothing changed at all in that sample, so there is nothing to map. " +
                          "Run it while whatever is triggering the camera is happening.");
        return;
    }

    const int columns = 16, rows = 9;
    var grid = map.Grid(columns, rows);
    var persist = map.Persistence(columns, rows);

    Console.WriteLine("\n== where the change was ==\n");
    Console.WriteLine("  each cell is its share of every changed pixel in the sample\n");

    for (var r = 0; r < rows; r++)
    {
        var line = "  ";
        for (var c = 0; c < columns; c++)
        {
            var share = grid[r, c];
            // Blank rather than "0.0" for cells carrying essentially nothing: the shape of the
            // hot region is the finding, and a wall of zeroes hides it.
            line += share < 0.005 ? "    ." : $"{share * 100,5:F1}";
        }
        Console.WriteLine(line);
    }

    // The second grid is the one that decides anything, and it is printed rather than kept
    // internal because the difference between the two is the whole judgement: a car crossing a
    // car park is a large share of the change and almost none of the time, and it must not be
    // mistaken for a tree.
    Console.WriteLine("\n  and how much of the time each was changing - a thing, not an event\n");

    for (var r = 0; r < rows; r++)
    {
        var line = "  ";
        for (var c = 0; c < columns; c++)
            line += persist[r, c] < 0.02 ? "    ." : $"{persist[r, c] * 100,5:F0}";
        Console.WriteLine(line);
    }

    if (map.Truncated)
        Console.WriteLine($"\n  (replay covers the first {1200 / options.Fps}s of the sample)");

    var suggestion = map.Suggest(columns, rows);

    if (suggestion is null)
    {
        Console.WriteLine("\n  Nothing here is worth ignoring: the change is either spread across the picture or " +
                          "\n  it comes in bursts rather than continuously, and both of those are what a scene " +
                          "\n  with things happening in it looks like. A zone is for something that moves all " +
                          "\n  day and is never a subject. Tune the threshold instead, or watch for longer.");
        return;
    }

    var before = map.Score(options.IgnoreRegions);
    var combined = options.IgnoreRegions.Concat([suggestion]).ToList();
    var after = map.Score(combined);

    Console.WriteLine($"\n== the region worth ignoring ==\n");
    Console.WriteLine($"  {suggestion.Format(),-28} {suggestion.Describe()}");
    Console.WriteLine($"  it carries {map.ShareIn(suggestion):P0} of all the change in this sample,");
    Console.WriteLine($"  and it was changing {map.PersistenceIn(suggestion):P0} of the time\n");

    Console.WriteLine($"                        now      with it ignored");
    Console.WriteLine($"  frames triggering   {before.MotionShare,5:P0}      {after.MotionShare,5:P0}");
    Console.WriteLine($"  bursts              {before.Bursts,5}      {after.Bursts,5}");
    Console.WriteLine($"  median score        {before.Median,5:P2}      {after.Median,5:P2}");

    Console.WriteLine($"\n  Check it against the picture before applying it - this says where the change is, " +
                      "\n  not what it was. To apply:\n");
    Console.WriteLine($"    config set {cameraId} motionIgnore \"{Mask.Format(combined)}\"");
}

/// <summary>Scores a recorded clip frame by frame, so a threshold can be set from evidence.</summary>
async Task<int> MotionFromFileAsync(string path, PixelMotionOptions options, bool explain = false)
{
    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"No such file: {path}");
        return 1;
    }

    Console.WriteLine($"Motion detection over {Path.GetFileName(path)}");
    Console.WriteLine($"  trigger     above {options.AreaThreshold:P1} of the frame changing by " +
                      $"{options.PixelThreshold}/255");
    Console.WriteLine($"  sampling    {options.Fps} fps at {options.Width}x{options.Height} grey\n");

    // The codec argument is unused for file input - FFmpeg reads the container - but the
    // detector still wants one.
    using var detector = new PixelMotionDetector("h264", options);
    detector.Log += m => Console.WriteLine($"  {m}");

    var scores = new List<double>();
    var motionRuns = 0;
    var triggered = 0;
    var wasMotion = false;
    var large = new List<(int Frame, PixelMotion Event)>();

    detector.Analysed += e =>
    {
        scores.Add(e.Score);

        // Every change big enough to be examined for lighting, kept so --explain can show the
        // working. Tuning this by argument rather than by measurement is how the area threshold
        // came to be wrong by three times in the direction that hides people.
        if (e.Score >= options.PartialLightingArea) large.Add((scores.Count, e));

        if (e.IsMotion) triggered++;
        if (e.IsMotion && !wasMotion) motionRuns++;
        wasMotion = e.IsMotion;
    };

    await detector.RunFromFileAsync(path, cts.Token);

    if (scores.Count == 0)
    {
        Console.Error.WriteLine("Nothing decoded from that file.");
        return 1;
    }

    var seconds = scores.Count / (double)options.Fps;
    var moving = triggered;

    Console.WriteLine($"== {scores.Count} frame(s), about {seconds:0}s of footage ==");
    Console.WriteLine($"  score range      {scores.Min():P2} to {scores.Max():P2}, median {Median(scores):P2}");
    Console.WriteLine($"  would trigger    {moving} frame(s) ({moving * 100.0 / scores.Count:0.0}% of the clip) " +
                      $"in {motionRuns} burst(s)");
    Console.WriteLine($"  suppressed       {detector.SuppressedFrames} lighting change(s)");

    if (large.Count > 0)
    {
        var lit = large.Count(l => l.Event.Suppressed);
        Console.WriteLine($"  large changes    {large.Count} frame(s) over {options.PartialLightingArea:P0} of the " +
                          $"frame, {lit} of them judged lighting");
    }

    if (explain && large.Count > 0)
    {
        Console.WriteLine("\n  Every change large enough to be tested for lighting:\n");
        Console.WriteLine("  frame     at      area  same sign    R2   scale    before     after  verdict");
        Console.WriteLine("  -----  ------  --------  ---------  ----  ------  --------  --------  --------");

        foreach (var (frame, e) in large)
            Console.WriteLine($"  {frame,5}  {frame / (double)options.Fps,5:0.0}s  {e.Score,7:P2}  " +
                              $"{e.Shape.SameSign,8:P0}  {e.Shape.Straightness,4:0.00}  " +
                              $"{e.Shape.Scale,5:0.00}x  {Near(frame - 2),7:P2}  {Near(frame),7:P2}  " +
                              $"{(e.Suppressed ? "lighting" : "motion")}");
    }

    // A threshold that fires on nearly every frame is not detecting anything; it is just on.
    var busy = moving * 100.0 / scores.Count;
    Console.WriteLine(busy switch
    {
        > 90 => "\n  This threshold triggers on almost every frame - it would record continuously.\n" +
                "  Raise it until the quiet stretches stop scoring.",
        0    => "\n  Never triggers on this clip. If there is motion in it, lower --threshold.",
        _    => $"\n  Suggested starting point: --threshold {Suggest(scores):0.000}"
    });

    return 0;

    double Near(int index) => index >= 0 && index < scores.Count ? scores[index] : 0;

    static double Median(List<double> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        return s.Count == 0 ? 0 : s[s.Count / 2];
    }

    // Sit above the quiet baseline but below the busy frames: the 75th percentile of a mostly
    // quiet clip is still background, so a little above it separates the two populations.
    static double Suggest(List<double> xs)
    {
        var s = xs.OrderBy(x => x).ToList();
        var p75 = s[(int)(s.Count * 0.75)];
        return Math.Max(0.002, Math.Round(p75 * 1.5, 3));
    }
}

/// <summary>Same run, but with every setting taken from the camera's config entry.</summary>
async Task<int> WatchConfiguredAsync(CameraConfig cam, int seconds, string? outDir)
{
    var config = OpenTrueViewConfig.Load();

    if (cam.Record?.Uri is not { Length: > 0 } uri)
    {
        Console.Error.WriteLine($"{cam.Id} has no record stream. Run 'config rescan {cam.Id}'.");
        return 1;
    }

    if (cam.EventsUrl is null)
    {
        Console.Error.WriteLine($"{cam.Id} advertises no ONVIF event service, so nothing can trigger a clip.");
        return 1;
    }

    if (cam.Password.Reveal(w => Console.Error.WriteLine($"password: {w}")) is not { } pass)
    {
        Console.Error.WriteLine($"Could not read {cam.Id}'s password. Run 'config passwd {cam.Id}'.");
        return 1;
    }

    var dir = outDir ?? config.OutputDirectoryFor(cam, DateTime.Now);
    Directory.CreateDirectory(dir);

    var options = config.ClipOptionsFor(cam, dir);

    Console.WriteLine($"Watching {cam.Display} for {seconds}s   [configured camera]");
    Console.WriteLine($"  stream      {cam.Record.Name} {cam.Record.Summary}");
    Console.WriteLine($"  rtsp        {uri}");
    Console.WriteLine($"  events      {cam.EventsUrl}");
    Console.WriteLine($"  pre-roll    {options.PreRoll.TotalSeconds:0}s   " +
                      $"post-roll {options.PostRoll.TotalSeconds:0}s   merge {options.MergeWindow.TotalSeconds:0}s");
    Console.WriteLine($"  triggers    {(options.ObjectClasses is { Length: > 0 } c ? string.Join(", ", c) : "any motion event")}");
    Console.WriteLine($"  output      {Path.GetFullPath(dir)}\n");

    var recorder = new ClipRecorder(new Uri(uri), cam.EventsUrl, cam.Username, pass, options);
    recorder.Log += m => Console.WriteLine($"  [{DateTime.Now:HH:mm:ss}] {m}");

    await recorder.RunAsync(TimeSpan.FromSeconds(seconds), cts.Token);

    Console.WriteLine($"\n== {recorder.Clips.Count} clip(s) from {recorder.EventsSeen} event(s) ==");
    if (recorder.EventPumpRestarts > 0)
        Console.WriteLine($"  event subscription was re-established {recorder.EventPumpRestarts} time(s)");
    if (recorder.EventsIgnored > 0)
        Console.WriteLine($"  {recorder.EventsIgnored} ignored by the object-class filter");

    foreach (var clip in recorder.Clips)
        Console.WriteLine($"  {Path.GetFileName(clip.Path),-44} {clip.Length.TotalSeconds,6:0.0}s  " +
                          $"{clip.Frames,5} frames  {clip.Fragments,3} frags  {clip.Bytes / 1024.0 / 1024.0,7:0.00} MB" +
                          $"{(clip.Trigger is null ? "" : "  <" + clip.Trigger + ">")}");

    if (recorder.Clips.Count == 0 && recorder.NonTriggerTopics.Count > 0)
    {
        Console.WriteLine("\n  Nothing recorded. Topics this camera sent, none classified as detection:");
        foreach (var (topic, n) in recorder.NonTriggerTopics.OrderByDescending(p => p.Value))
            Console.WriteLine($"    {n,4}x  {topic}");
        Console.WriteLine($"  If one of those is its detector: config set {cam.Id} triggerTopics <fragment>");
    }

    return 0;
}

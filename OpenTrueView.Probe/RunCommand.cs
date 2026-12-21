namespace OpenTrueView.Probe;

/// <summary>
/// Runs the whole configured fleet, supervised, until Ctrl+C.
///
/// Each camera gets up to two independent recorders, and they are deliberately independent:
///
/// <list type="bullet">
/// <item><b>Motion clips off the main stream.</b> A trigger reaches back into the pre-roll
///       buffer, records forward, and keeps recording while motion continues. This is the
///       evidence.</item>
/// <item><b>Continuous segments off the substream.</b> The safety net for everything the
///       detector missed, at roughly a tenth of the bitrate.</item>
/// </list>
///
/// Independent because they fail independently. A camera whose ONVIF event service has fallen
/// over - `.17` does this - still has a working RTSP stream, and there is no reason for the
/// safety net to stop just because the trigger source did. It is also what finally covers the
/// four Reolinks, which publish no ONVIF events at all and until now were skipped entirely.
///
/// The supervision is the point. `watch` records one camera and stops when its stream stops,
/// which is right for a test and useless for a product: every failure that matters here is
/// transient. A camera reboots, a switch port flaps, a subscription is refused. Each of those
/// should cost one stream a few seconds, not take the site off the air until somebody notices.
/// </summary>
public static class RunCommand
{
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(30);

    private static readonly TimeSpan AuditInterval = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Re-reads the config and hands each camera - and the retention policy - the settings they
    /// are allowed to adopt.
    ///
    /// <para><b>Only the live ones, and only through <see cref="LiveSettings.Apply"/>.</b> The
    /// whole config is loaded here - there is no cheaper way to read one field out of a JSON file
    /// - but nothing else is done with it. No profile is re-derived, no recorder is rebuilt, no
    /// stream is reopened. That distinction is the reason this is safe and the reason the config
    /// is still loaded exactly once for everything else.</para>
    ///
    /// <para>It says what changed, per camera, because a live change with no evidence it landed
    /// is worse than a restart somebody can see. A reload that changed nothing says so too.</para>
    /// </summary>
    private static void ApplyLiveSettings(List<Plan> plans, LiveRetention retention)
    {
        OpenTrueViewConfig config;
        try
        {
            config = OpenTrueViewConfig.Load();
        }
        catch (Exception ex)
        {
            // A config that will not parse leaves every running value exactly as it is. Failing
            // towards "keep recording with what we have" is the only safe direction here: a zone
            // that quietly became empty is a camera that stopped ignoring a palm tree.
            Say($"the config could not be read ({ex.Message}) - nothing changed");
            return;
        }

        var touched = 0;

        foreach (var plan in plans)
        {
            // The camera may have been removed, renamed or added since. A plan whose camera is no
            // longer in the file keeps what it has: adding and removing cameras needs a restart,
            // and half-applying that here would be the worst of both.
            if (config.Find(plan.Cam.Id) is not { } cam) continue;

            // The clip timings arrive through ClipOptionsFor with an empty directory, because the
            // holder wants the three numbers and nothing else - where the files go is resolved
            // per clip from the root this run started with, and is not ours to move.
            var changes = plan.Settings.Apply(
                config.PixelMotionFor(cam),
                config.ClipOptionsFor(cam, "").Timings,
                config.ContinuousOptionsFor(cam, "").Timings,
                config.ClipOptionsFor(cam, "").Triggers,
                new AiTier(config.AiModeFor(cam)));

            // Said before the applied changes and whether or not there were any, because this is
            // the line that contradicts a surface which has just told somebody no restart was
            // needed. A refusal nobody prints is a setting that silently never took effect.
            foreach (var why in plan.Settings.Declined)
                Say($"{plan.Cam.Id}  wait   {why}");

            if (changes.Count == 0) continue;

            touched++;
            foreach (var what in changes)
                Say($"{plan.Cam.Id}  live   {what}");
        }

        // Site-wide, and said separately because it is not about a camera: there is one sweep
        // loop for the whole fleet. Only the three clocks are adopted - LiveRetention keeps the
        // root this run opened its files against.
        var policy = retention.Apply(config.Storage);

        foreach (var what in policy)
            Say($"retention  live   {what}");

        // A clock that is in force and will not be acted on for half an hour is a change somebody
        // would reasonably conclude had not landed, so say when it will be.
        if (policy.Count > 0 && retention.NextSweepIn(SweepInterval, DateTimeOffset.Now) is { } due)
            Say($"retention  live   in force; the next sweep is due {due}");

        var applied = new List<string>();
        if (touched > 0) applied.Add($"{touched} camera(s)");
        if (policy.Count > 0) applied.Add("the retention policy");

        Say(applied.Count == 0
            ? "reload: nothing that can be applied without a restart had changed"
            : $"reload: applied to {string.Join(" and ", applied)} without restarting anything");
        return;

        // Stamped like every other line this process writes. It matters more here than it looks:
        // a reload says when the next sweep is due, and "in about 29 minutes" is only an answer
        // beside the moment it was said.
        static void Say(string line) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");
    }

    /// <param name="Substream">
    /// Open the substream at all - needed for pixel detection, for keeping it, for the object
    /// tier, or for any combination of them.
    /// </param>
    /// <param name="KeepSubstream">Write it to disk as well as watching it.</param>
    /// <param name="Subjects">
    /// What the outside classifier has seen lately on this camera, or null when it could never
    /// see anything here - no substream open, or no detector configured on this site when the run
    /// built its plans.
    ///
    /// <para><b>Not null merely because the tier is off</b>, which it was until aiMode became
    /// live. The window costs a few fields and its presence is precisely the fact that decides
    /// whether the tier can be started later without a restart - so it is created for every camera
    /// that could run one, and <see cref="LiveSettings.Ai"/> says whether one is.</para>
    /// </param>
    private sealed record Plan(
        CameraConfig Cam, string Pass, bool Clips, bool Substream, bool KeepSubstream,
        bool OnvifMotion, bool PixelMotion, MotionBus Bus, TriggerAudit? Audit,
        SubjectWindow? Subjects = null, LiveSettings? Live_ = null)
    {
        /// <summary>
        /// Whether a detector could be started here without restarting anything - the one fact
        /// behind the one conditional key. Published in the heartbeat as
        /// <see cref="HeartbeatCamera.CanClassify"/> so the two surfaces can answer as well.
        /// </summary>
        public bool CanClassify => Subjects is not null;

        /// <summary>What the object tier is doing here right now, which can change mid-run.</summary>
        public AiTier Ai => Settings.Ai;

        /// <summary>What is actually running for this camera, as against what it is armed to do.</summary>
        public Live Live { get; } = new();

        /// <summary>
        /// The settings this camera can be told about without a restart.
        ///
        /// <para>It lives on the plan rather than on a recorder because the recorders are
        /// replaced on every reconnect and this must not be: a camera that dropped and came back
        /// would otherwise silently revert to the settings it started the day with, which is a
        /// change nobody made and nothing would report.</para>
        /// </summary>
        public LiveSettings Settings { get; } = Live_ ?? new LiveSettings(
            new PixelMotionOptions(), new ClipOptions().Timings, new ContinuousOptions().Timings,
            new ClipOptions().Triggers);
    }

    /// <summary>
    /// The difference between armed and detecting, per camera, updated by the supervisors as they
    /// come and go.
    ///
    /// <para>Mutable and shared on purpose: the two tiers restart independently and the heartbeat
    /// runs on a third task, so this is the seam where the three meet - the same role
    /// <see cref="MotionBus"/> plays for motion itself. Both fields are volatile because all three
    /// threads touch them.</para>
    /// </summary>
    private sealed record OpenClip(DateTimeOffset Since, string File);

    private sealed class Live
    {
        /// <summary>The clip recorder is up, so this camera's ONVIF event pump exists.</summary>
        public volatile bool Clips;

        /// <summary>The differencer currently running here, or null between restarts.</summary>
        public volatile PixelMotionDetector? Pixel;

        /// <summary>The motion clip open right now, or null. Set by the clip tier, read by the heartbeat.</summary>
        public volatile OpenClip? Clip;

        /// <summary>When the last clip closed, as a boxed value so it can be volatile.</summary>
        public volatile System.Runtime.CompilerServices.StrongBox<DateTimeOffset>? LastClipEnded;

        /// <summary>
        /// Something can raise motion for this camera right now.
        ///
        /// <para>A camera the audit has stood down is still detecting: the observer stops precisely
        /// because the camera's own detector was shown to work, so the ONVIF half is carrying it.
        /// Only a camera with no live source at all is false here.</para>
        /// </summary>
        public bool Detecting(Plan plan) =>
            (plan.OnvifMotion && Clips) || (plan.PixelMotion && Pixel is { Running: true });
    }

    /// <summary>
    /// Carries motion from whatever noticed it to whatever should record it.
    ///
    /// The two tiers are supervised independently and each restarts on its own schedule, so
    /// they cannot hold references to each other. The bus is the seam: the substream side
    /// raises, the clip side subscribes, and either can come and go without the other caring.
    /// </summary>
    private sealed class MotionBus
    {
        public event Action<string>? Motion;
        public void Raise(string reason) => Motion?.Invoke(reason);
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        // --wait-for-cameras is what a packaged install's service runs: on a fresh install there
        // is no config and no camera yet, and exiting with an error only has the service manager
        // start it again every ten seconds, for ever, until somebody finishes setting up.
        OpenTrueViewConfig config;
        if (args.Contains("--wait-for-cameras", StringComparer.OrdinalIgnoreCase))
        {
            if (await WaitForCamerasAsync(ct) is not { } ready) return 0;
            config = ready;
        }
        else
        {
            config = OpenTrueViewConfig.Load();
        }

        var problems = config.Validate();
        if (problems.Count > 0)
        {
            Console.Error.WriteLine("Config has problems; fix these before recording:");
            foreach (var p in problems) Console.Error.WriteLine($"  ! {p}");
            return 2;
        }

        var (wanted, seconds) = ParseArgs(args);

        var targets = wanted.Count > 0
            ? wanted.Select(w => config.Find(w)).OfType<CameraConfig>().ToList()
            : config.Cameras.Where(c => c.Enabled).ToList();

        if (targets.Count == 0)
        {
            Console.Error.WriteLine(config.Cameras.Count == 0
                ? "No cameras configured. Run 'config add-subnet 192.168.20'."
                : "No enabled cameras matched. Try 'config list'.");
            return 1;
        }

        var plans = BuildPlans(config, targets);

        if (plans.Count == 0)
        {
            Console.Error.WriteLine("\nNothing left to record.");
            return 1;
        }

        PrintPlan(config, plans, seconds);
        WarnAboutFfmpeg(plans);

        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);
        if (seconds is { } s) life.CancelAfter(TimeSpan.FromSeconds(s));

        var width = plans.Max(p => p.Cam.Id.Length);
        var totals = plans.ToDictionary(p => p.Cam.Id, _ => new Tally());

        var tasks = new List<Task>();

        // The retention policy this run is sweeping to, held rather than captured. Site-wide
        // because the sweep is, and built from the config this run started with - so the root it
        // expires against stays the root the recorders are writing into, whatever the file says
        // later. See LiveRetention.
        //
        // Built before the supervisors rather than after, because the sweep is not its only
        // reader: the free-space floor in it is what pauses the substream tier, and that half was
        // reading the value this run started with while the half that deletes read the holder.
        var retention = new LiveRetention(config.Storage);

        foreach (var plan in plans)
        {
            var tally = totals[plan.Cam.Id];

            if (plan.Clips)
                tasks.Add(SuperviseClipsAsync(config, plan, tally, width, life.Token));

            if (plan.Substream)
                tasks.Add(SuperviseContinuousAsync(config, plan, tally, retention, width, life.Token));
        }

        tasks.Add(SweepLoopAsync(config, retention, life.Token));
        tasks.Add(AuditLoopAsync(plans, width, life.Token));
        tasks.Add(HeartbeatLoopAsync(plans, retention, life));

        // Read once at start-up like everything else the run captures - a ddns change is
        // NeedsRestart, and both surfaces say so. Not configured means the task returns at once.
        if (config.Ddns is { Configured: true })
            tasks.Add(DynamicDns.LoopAsync(config.Ddns,
                m => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {m}"), life.Token));

        // Clips a previous run left fragmented - a power cut, a hard kill, a crash mid-rewrite -
        // get their index now rather than never. Yesterday and today only; the deep archive is
        // 'reindex', at somebody's instruction. The scan is two directory listings per camera,
        // and the rewrites queue behind ordinary closes on the one background worker.
        var backlog = ClipRemux.EnqueueBacklog(config,
            m => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] reindex    {m}"));
        if (backlog > 0)
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] reindex    {backlog} clip(s) from an " +
                              "earlier run are still fragmented - indexing them in the background");

        await Task.WhenAll(tasks);

        // The clips closed at shutdown are the ones somebody is most likely to open next, so
        // their background indexing gets a bounded moment to finish - bounded, because a stop
        // that hangs on a remux is worse than a clip that opens slowly.
        await ClipRemux.DrainAsync(TimeSpan.FromSeconds(15));

        PrintSummary(plans, totals);
        return 0;
    }

    // ------------------------------------------------------------------ planning

    /// <summary>
    /// Works out what each camera can actually do, and says plainly what it cannot. Everything
    /// that can fail cheaply is resolved here, before a single socket opens, so a typo in one
    /// camera's password surfaces now rather than four minutes into a run.
    /// </summary>
    private static List<Plan> BuildPlans(OpenTrueViewConfig config, List<CameraConfig> targets)
    {
        var plans = new List<Plan>();

        foreach (var cam in targets)
        {
            if (cam.Record?.Uri is not { Length: > 0 })
            {
                Console.Error.WriteLine($"  skip {cam.Id}: no record stream - run 'config rescan {cam.Id}'");
                continue;
            }

            if (cam.Password.Reveal(w => Console.Error.WriteLine($"  {cam.Id}: {w}")) is not { } pass)
            {
                Console.Error.WriteLine($"  skip {cam.Id}: password unreadable - run 'config passwd {cam.Id}'");
                continue;
            }

            var hasSubstream = cam.View?.Uri is { Length: > 0 };
            var keepSubstream = config.ContinuousEnabledFor(cam) && hasSubstream;

            var (onvifMotion, pixelMotion) = config.MotionSourcesFor(cam);

            // Pixel detection needs the substream to be *pulled*, which is a different thing from
            // the substream being *kept* - and until the two were split, asking for detection
            // meant accepting 352x240 footage on disk for ever, and declining that footage meant
            // losing detection on the eight cameras that cannot report their own motion. Both
            // still ride one RTSP session; only the writing is in question.
            if (pixelMotion && !hasSubstream)
            {
                Console.Error.WriteLine(
                    $"  note {cam.Id}: pixel motion detection needs a substream and this camera has none.");
                pixelMotion = false;
            }

            // The object tier reads the same substream, for the same reason and at its own rate.
            // A camera without one cannot have it, and says so rather than quietly resolving to
            // off - somebody set that field expecting something to happen.
            var aiMode = config.AiModeFor(cam);

            if (aiMode != OpenTrueViewConfig.AiMode.Off && !hasSubstream)
            {
                Console.Error.WriteLine(
                    $"  note {cam.Id}: the object detector needs a substream and this camera has none.");
                aiMode = OpenTrueViewConfig.AiMode.Off;
            }

            // Opened whenever anything needs it, for any of the three reasons.
            var substream = hasSubstream && (pixelMotion || keepSubstream || aiMode != OpenTrueViewConfig.AiMode.Off);

            var clips = onvifMotion || pixelMotion;

            if (!clips)
                Console.Error.WriteLine(keepSubstream
                    ? $"  note {cam.Id}: nothing can trigger a clip, so only the substream is kept"
                    : $"  skip {cam.Id}: nothing can trigger a clip and the substream is not being kept, " +
                      "so nothing would be recorded.");

            if (config.ContinuousEnabledFor(cam) && !keepSubstream && hasSubstream is false)
                Console.Error.WriteLine($"  note {cam.Id}: the substream is set to be kept but this camera has " +
                                        "none, so it is skipped rather than keeping the main stream around " +
                                        "the clock. Re-run 'config rescan' if it should have one.");

            if (!clips && !substream) continue;

            // The audit only makes sense where there is something to audit and something to
            // audit it with: the camera's own detector is in use, and the observer is running
            // alongside it. A camera pinned to one source has had its decision made by hand.
            var audit = config.MotionModeFor(cam) == "auto" && onvifMotion && pixelMotion
                ? new TriggerAudit(DateTimeOffset.UtcNow)
                : null;

            if (audit is not null)
                Console.Error.WriteLine(
                    $"  note {cam.Id}: trusting its own detector, and watching the substream to check that trust");

            // One window per camera, shared by the two supervisors and outliving both - the same
            // arrangement the motion bus and the audit already have, and for the same reason:
            // either recorder can restart without the other, and the classifier's recent history
            // must not restart with it.
            //
            // Made for every camera the tier *could* run on rather than only the ones it is
            // running on, which is what makes off -> observe live: a window is a few fields, and
            // creating it here is the difference between a mode somebody can change while the
            // property is being recorded and one that costs a restart.
            var subjects = substream && config.Ai is { Configured: true }
                ? new SubjectWindow(config.Ai)
                : null;

            if (aiMode != OpenTrueViewConfig.AiMode.Off)
                Console.Error.WriteLine(aiMode == OpenTrueViewConfig.AiMode.Gate
                    ? $"  note {cam.Id}: only clips where the detector recognises something wanted"
                    : $"  note {cam.Id}: the detector is watching, and changes nothing");

            plans.Add(new Plan(cam, pass, clips, substream, keepSubstream,
                               onvifMotion, pixelMotion, new MotionBus(), audit, subjects,
                               new LiveSettings(config.PixelMotionFor(cam),
                                                config.ClipOptionsFor(cam, "").Timings,
                                                config.ContinuousOptionsFor(cam, "").Timings,
                                                config.ClipOptionsFor(cam, "").Triggers,
                                                new AiTier(aiMode),
                                                canClassify: subjects is not null)));
        }

        return plans;
    }

    private static void PrintPlan(OpenTrueViewConfig config, List<Plan> plans, int? seconds)
    {
        Console.WriteLine($"OpenTrueView - {plans.Count} camera(s), writing to {config.Storage.Root}");
        Console.WriteLine($"  retention   clips {config.Storage.RetentionDays} days, " +
                          $"continuous {config.Storage.ContinuousRetentionDays} days, " +
                          $"floor {config.Storage.MinFreeGb} GB free");
        Console.WriteLine($"  running     {(seconds is null ? "until Ctrl+C" : seconds + "s")}\n");

        double clipMbps = 0, contMbps = 0;

        foreach (var plan in plans)
        {
            var cam = plan.Cam;
            var o = config.ClipOptionsFor(cam, "");

            Console.WriteLine($"  {cam.Id,-14} {cam.Name}");

            if (plan.Clips)
                Console.WriteLine($"    clips      {cam.Record!.Summary}  " +
                                  $"pre {o.PreRoll.TotalSeconds:0}s / post {o.PostRoll.TotalSeconds:0}s / " +
                                  $"merge {o.MergeWindow.TotalSeconds:0}s / max {o.MaxClipLength.TotalMinutes:0}m");
            else
                Console.WriteLine("    clips      (none - no event service)");

            if (plan.KeepSubstream)
            {
                var c = config.ContinuousOptionsFor(cam, "");
                Console.WriteLine($"    continuous {cam.View!.Summary}  {c.SegmentLength.TotalMinutes:0.#}m segments");
                contMbps += Mbps(cam.View);
            }
            else if (plan.Substream)
            {
                Console.WriteLine($"    substream  {cam.View!.Summary}  watched for motion, not kept");
            }
            else
            {
                Console.WriteLine("    continuous (off)");
            }

            if (plan.Clips) clipMbps += Mbps(cam.Record);
        }

        // The number the admin is actually responsible for. Continuous is a hard floor - it is
        // written whether or not anything happens - while the clip figure is a ceiling that
        // only a camera triggering non-stop would reach.
        var contTb = contMbps * config.Storage.ContinuousRetentionDays * 86400 / 8 / 1e6;
        var clipTb = clipMbps * config.Storage.RetentionDays * 86400 / 8 / 1e6;

        Console.WriteLine($"\n  storage     continuous {contMbps:0.0} Mbps -> ~{contTb:0.00} TB " +
                          $"over {config.Storage.ContinuousRetentionDays} days (this is written whatever happens)");
        Console.WriteLine($"              clips up to {clipMbps:0.0} Mbps -> ~{clipTb:0.00} TB " +
                          $"over {config.Storage.RetentionDays} days if every camera triggered constantly");

        if (Retention.FreeBytes(config.Storage.Root) is { } free)
        {
            var freeTb = free / 1024.0 / 1024 / 1024 / 1024;
            Console.WriteLine($"              {freeTb:0.00} TB free now");

            if (contTb > freeTb)
                Console.WriteLine("  !           the continuous tier alone will not fit. Lower " +
                                  "storage.continuousRetentionDays, turn continuous off on some cameras, " +
                                  "or lower their substream bitrates.");
        }

        Console.WriteLine();
    }

    private static double Mbps(ProfileRef? p)
    {
        if (p is null) return 0;
        if (p.Bitrate > 0) return p.Bitrate / 1000.0;
        if (p.Width <= 0 || p.Fps <= 0) return 0;

        var bitsPerPixel = p.Codec?.Contains("265") == true ? 0.06 : 0.10;
        return (double)p.Width * p.Height * p.Fps * bitsPerPixel / 1e6;
    }

    // ------------------------------------------------------------------ tallies

    private sealed class Tally
    {
        public int Clips, Events, ClipRestarts, OnvifTriggers;
        public long ClipBytes;

        public int Segments, ContinuousRestarts, FramesNotWritten, FramesNotKept;
        public int MotionFrames, MotionSuppressed, MotionAnalysed;
        public long ContinuousBytes;

        /// <summary>The object tier: frames classified, frames it found something in, and what
        /// the gate did with that. <see cref="AiUnknown"/> is the count that matters most -
        /// triggers where the classifier could not be asked and the clip was recorded anyway.</summary>
        public int AiFrames, AiSightings, AiSuppressed, AiUnknown;

        /// <summary>Topics that arrived but did not trigger, so a missed detector is visible.</summary>
        public readonly Dictionary<string, int> Ignored = [];
    }

    private static void PrintSummary(List<Plan> plans, Dictionary<string, Tally> totals)
    {
        Console.WriteLine("\n== Session ==");

        foreach (var plan in plans)
        {
            var t = totals[plan.Cam.Id];

            Console.WriteLine($"  {plan.Cam.Id,-14} " +
                              $"clips {t.Clips,3} ({t.ClipBytes / 1024.0 / 1024,7:0.0} MB)  " +
                              $"continuous {t.Segments,3} segment(s) ({t.ContinuousBytes / 1024.0 / 1024,7:0.0} MB)  " +
                              $"{t.Events,4} event(s)" +
                              (t.ClipRestarts + t.ContinuousRestarts > 0
                                  ? $"  {t.ClipRestarts + t.ContinuousRestarts} restart(s)"
                                  : ""));

            // Only the first of these is a fault. The second is the substream being watched and
            // not kept, which is the normal state of every camera since the recording model
            // changed - and reporting it as a drop would put a '!' beside a healthy camera on
            // every single run, which is how a warning stops meaning anything.
            if (t.FramesNotWritten > 0)
                Console.WriteLine($"                 ! {t.FramesNotWritten} substream frame(s) dropped - " +
                                  "the disk was below the free-space floor");

            if (t.FramesNotKept > 0)
                Console.WriteLine($"                   {t.FramesNotKept} substream frame(s) watched for " +
                                  "motion and not kept");
        }

        // What the object tier did, per camera, and it is written to be read by somebody deciding
        // whether to move a camera from observe to gate. Two numbers earn their place beyond the
        // obvious ones: how many triggers were dropped, which is the cost, and how many were let
        // through because the classifier could not be asked - because a run whose second number is
        // large is a run whose gate was mostly not a gate, and nothing else would say so.
        foreach (var plan in plans)
        {
            // A camera that could have classified and never did is not worth a line: the window
            // exists on every camera the tier could run on, so its presence stopped meaning "the
            // tier was on here" the day the mode became live. A camera switched off part-way
            // through has answers and still reports what it did.
            if (plan.Subjects is not { } subjects) continue;
            if (!plan.Ai.Running && subjects.Answers == 0) continue;

            var t = totals[plan.Cam.Id];
            var line = $"  {plan.Cam.Id,-14} object tier ({plan.Ai.Mode}): ";

            if (subjects.Answers == 0)
            {
                Console.WriteLine(line + "! the detector never answered, so nothing was classified " +
                                  "and every trigger was recorded. 'config ai --check'");
                continue;
            }

            Console.WriteLine(line +
                $"{t.AiFrames} frame(s) classified, {subjects.Subjects} with something wanted" +
                (subjects.Ready is { } ready ? $"  [{ready.Describe()}]" : ""));

            if (t.AiSuppressed > 0)
                Console.WriteLine($"                 {t.AiSuppressed} trigger(s) NOT recorded - " +
                                  "nothing it was asked to look for");

            if (t.AiUnknown > 0)
                Console.WriteLine($"                 ! {t.AiUnknown} trigger(s) recorded without being " +
                                  "classified, because the detector could not be asked");
        }

        // What the audit concluded, for anyone reading the tail of a long run rather than
        // watching it. The verdict that matters is the one against a camera: it is the answer
        // to "why has this thing never recorded anything", and it is answered with evidence.
        foreach (var plan in plans)
        {
            if (plan.Audit is not { } audit) continue;

            var line = $"  {plan.Cam.Id,-14} trigger audit: ";

            // The recant comes first, because "working" is true of a recanted camera and would
            // hide that this run spent hours cutting its clips with pixel detection - and that the
            // advice it printed at the time was wrong.
            if (audit.Recanted)
                Console.WriteLine(line + $"condemned early, then its own detector fired {audit.OnvifTriggers}x - " +
                                  "it reports rarely, not never. Pixel detection ran for the rest of this run; " +
                                  "do not pin it");

            else if (audit.OnvifTriggers > 0)
                Console.WriteLine(line + $"its own detector fired {audit.OnvifTriggers}x - working");

            // Two ways to have reported nothing, and only one of them is the camera's detector.
            // Advising the pin on the other would mask a camera that merely needs fixing.
            else if (audit.PixelTriggersClips && !audit.EventServiceAnswered)
                Console.WriteLine(line + $"! motion seen on {audit.PixelBursts} occasion(s) and its event " +
                                  "service never answered a poll. Fix or power-cycle the camera; do not pin " +
                                  "pixel mode, which would hide this");
            else if (audit.PixelTriggersClips)
                Console.WriteLine(line + $"! motion seen on {audit.PixelBursts} occasion(s), reported by the " +
                                  $"camera 0 times. Pin it: config set {plan.Cam.Id} motionMode pixel");
            else if (audit.PixelBursts > 0)
                Console.WriteLine(line + $"motion seen on {audit.PixelBursts} occasion(s), camera reported none " +
                                  "- not yet enough to call it");
            else
                Console.WriteLine(line + "nothing moved, so its detector is still untested");
        }

        // A camera that saw events, recorded no clips, and ignored a topic nothing recognises
        // is the one failure this design cannot detect for itself. Name the topics so someone
        // can point 'config set <cam> triggerTopics ...' at the right thing.
        foreach (var plan in plans)
        {
            var t = totals[plan.Cam.Id];
            if (t.Clips > 0 || t.Ignored.Count == 0) continue;

            Console.WriteLine($"\n  {plan.Cam.Id} recorded no clips. Topics it sent, none of which count as motion:");
            foreach (var (topic, count) in t.Ignored.OrderByDescending(p => p.Value).Take(8))
                Console.WriteLine($"    {count,4}x  {topic}");
            Console.WriteLine($"  If one of those really is its detector: " +
                              $"config set {plan.Cam.Id} triggerTopics <fragment>");
        }

        // Said again at the end for the same reason the gate says its own reason twice: a run is
        // long, and nobody should have to scroll back six hours to find out why a camera was
        // silent. Without this the summary below reads like a quiet night.
        if (plans.Any(p => p.PixelMotion) && !Ffmpeg.Probe().Resolvable)
        {
            var dark = plans.Where(p => p.PixelMotion && !p.OnvifMotion).Select(p => p.Cam.Id).ToList();

            Console.WriteLine("\n  !! FFmpeg was never startable, so no pixel detection ran for any of this.");
            if (dark.Count > 0)
                Console.WriteLine($"     {string.Join(", ", dark)} had no other trigger and recorded nothing.");
        }
    }

    // ------------------------------------------------------------------ supervision

    private static async Task SuperviseClipsAsync(
        OpenTrueViewConfig config, Plan plan, Tally tally, int width, CancellationToken ct)
    {
        var cam = plan.Cam;

        await SuperviseAsync($"{cam.Id.PadRight(width)}  clips", ct, async (log, _) =>
        {
            var options = config.ClipOptionsFor(cam, config.OutputDirectoryFor(cam, DateTime.Now)) with
            {
                DirectoryFor = when => config.OutputDirectoryFor(cam, when.ToLocalTime().Date)
            };

            if (plan.Subjects is { } subjects)
                options = options with
                {
                    Subject = () => subjects.Judge(DateTimeOffset.UtcNow),

                    // The starting value only. The recorder is handed plan.Settings as well and
                    // reads the gate off it per trigger, so switching one off does not wait for
                    // a restart - which for the one setting that can stop a clip being recorded
                    // is the transition that matters most.
                    GateOnSubject = plan.Ai.Gate
                };

            var recorder = new ClipRecorder(
                new Uri(cam.Record!.Uri),
                plan.OnvifMotion ? cam.EventsUrl : null,
                cam.Username, plan.Pass, options, plan.Settings);

            recorder.Log += log;

            // Re-subscribed on every restart, and released after, so a recorder that has been
            // replaced cannot keep receiving triggers into a dead object.
            void OnBusMotion(string reason) => recorder.ExternalMotion(reason);
            if (plan.PixelMotion) plan.Bus.Motion += OnBusMotion;

            // The audit outlives the recorder, which is replaced on every restart, so it counts
            // triggers as they happen rather than reading a total off an object that will be
            // thrown away.
            // Said the moment it happens, not on the next beat: the live wall's REC is only worth
            // having while the clip is still being cut.
            void OnClipOpened(ClipResult c)
            {
                plan.Live.Clip = new OpenClip(c.Started, c.Path);
                RecorderHeartbeat.Nudge();
            }

            void OnClipClosed(ClipResult c)
            {
                plan.Live.Clip = null;
                plan.Live.LastClipEnded = new(DateTimeOffset.Now);
                RecorderHeartbeat.Nudge();
            }

            recorder.ClipOpened += OnClipOpened;
            recorder.ClipClosed += OnClipClosed;

            void OnOnvifTrigger() => plan.Audit?.RecordOnvif();
            void OnEventServiceAnswered() => plan.Audit?.RecordEventServiceAnswered();

            if (plan.Audit is not null)
            {
                recorder.OnvifTriggered += OnOnvifTrigger;
                recorder.EventServiceAnswered += OnEventServiceAnswered;
            }

            try
            {
                plan.Live.Clips = true;
                await recorder.RunAsync(TimeSpan.MaxValue, ct);
            }
            finally
            {
                plan.Live.Clips = false;

                recorder.ClipOpened -= OnClipOpened;
                recorder.ClipClosed -= OnClipClosed;

                // A recorder that died mid-clip has no clip open any more, whatever it last said.
                if (plan.Live.Clip is not null)
                {
                    plan.Live.Clip = null;
                    RecorderHeartbeat.Nudge();
                }

                if (plan.PixelMotion) plan.Bus.Motion -= OnBusMotion;

                if (plan.Audit is not null)
                {
                    recorder.OnvifTriggered -= OnOnvifTrigger;
                    recorder.EventServiceAnswered -= OnEventServiceAnswered;
                }

                tally.Clips += recorder.Clips.Count;
                tally.AiSuppressed += recorder.GateSuppressed;
                tally.AiUnknown += recorder.GateUnknown;
                tally.Events += recorder.EventsSeen;
                tally.OnvifTriggers += recorder.OnvifTriggers;
                tally.ClipBytes += recorder.Clips.Sum(c => c.Bytes);

                foreach (var (topic, count) in recorder.NonTriggerTopics)
                    tally.Ignored[topic] = tally.Ignored.GetValueOrDefault(topic) + count;
            }
        }, () => tally.ClipRestarts++);
    }

    private static async Task SuperviseContinuousAsync(
        OpenTrueViewConfig config, Plan plan, Tally tally, LiveRetention retention,
        int width, CancellationToken ct)
    {
        var cam = plan.Cam;

        await SuperviseAsync($"{cam.Id.PadRight(width)}  cont ", ct, async (log, _) =>
        {
            var options = config.ContinuousOptionsFor(cam, config.ContinuousDirectoryFor(cam, DateTime.Now)) with
            {
                DirectoryFor = when => config.ContinuousDirectoryFor(cam, when.ToLocalTime().Date)
            };

            var recorder = new ContinuousRecorder(
                new Uri(cam.View!.Uri), cam.Username, plan.Pass, options, plan.Settings, retention);
            recorder.Log += log;

            // The substream is pulled once and used twice: written to disk, and watched for
            // motion. The detector consumes the frames already in hand, so enabling detection
            // adds no RTSP session and no camera password to any command line.
            PixelMotionDetector? detector = null;
            Task analysis = Task.CompletedTask, watch = Task.CompletedTask;

            // An observer that has finished observing should stop costing anything. Its own
            // token, so settling the question ends the FFmpeg subprocess without disturbing the
            // substream recording it was reading from.
            using var observing = CancellationTokenSource.CreateLinkedTokenSource(ct);

            if (plan.PixelMotion)
            {
                // The initial options size the decoder; the source is what the differencer reads
                // each frame, so a threshold or a zone changed while this is running lands
                // without the detector - or this camera - being restarted.
                detector = new PixelMotionDetector(cam.View.Codec ?? "H264",
                                                   plan.Settings.Motion,
                                                   () => plan.Settings.Motion);
                detector.Log += log;

                detector.Motion += _ =>
                {
                    // Under audit the detector is an observer first: it witnesses, and only cuts
                    // clips once the camera's own detector has been shown not to. Without an
                    // audit it is the trigger, which is what a pinned mode asked for.
                    if (plan.Audit is { } audit)
                    {
                        audit.RecordPixel(DateTimeOffset.UtcNow);
                        if (!audit.PixelTriggersClips) return;
                    }

                    plan.Bus.Raise("pixel");
                };

                recorder.FrameReceived += detector.Push;
                plan.Live.Pixel = detector;
                analysis = RunDetectorAsync(detector, log, observing.Token);
                watch = StopObservingWhenSettledAsync(plan, recorder, detector, observing, ct);
            }

            // The object tier is a second reader of the same frames, at its own rate. Separate
            // from the differencer rather than folded into it: they want different pictures - one
            // greyscale at 160x90 four times a second, the other RGB at the model's input size
            // twice - and a stalled classifier must not be able to slow motion detection down.
            //
            // Started and stopped *while this runs* rather than only when it starts, because
            // aiMode is live: see RunObjectTierAsync. Its own token, so ending the tier ends its
            // subprocesses without disturbing the substream recording they were reading from -
            // the same arrangement the pixel observer's stand-down uses.
            using var tier = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var classifying = Task.CompletedTask;

            if (plan.Subjects is { } subjects && config.Ai is { Configured: true } ai)
                classifying = RunObjectTierAsync(
                    plan, subjects, ai, recorder, cam.View.Codec ?? "H264", tally, log, tier.Token);

            try
            {
                await recorder.RunAsync(TimeSpan.MaxValue, ct);
            }
            finally
            {
                tally.Segments += recorder.Segments.Count;
                tally.ContinuousBytes += recorder.BytesWritten;
                tally.FramesNotWritten += recorder.FramesNotWritten;
                tally.FramesNotKept += recorder.FramesNotKept;

                if (detector is not null)
                {
                    plan.Live.Pixel = null;

                    tally.MotionFrames += detector.MotionFrames;
                    tally.MotionSuppressed += detector.SuppressedFrames;
                    tally.MotionAnalysed += detector.FramesAnalysed;

                    detector.Dispose();
                    try { await analysis; } catch { }
                    try { await watch; } catch { }
                }

                tier.Cancel();
                try { await classifying; } catch { }
            }
        }, () => tally.ContinuousRestarts++);
    }

    /// <summary>
    /// Runs the object tier for as long as this substream recorder does, starting and stopping the
    /// detector as <c>aiMode</c> changes underneath it.
    ///
    /// <para><b>Why a loop rather than a value read somewhere.</b> Every other live setting is a
    /// number or a small record that something already consults; this one is a subprocess tree.
    /// Three of its four transitions are trivially live - a gate flips a boolean the clip recorder
    /// reads per trigger, and switching off ends a process that is already running - but starting
    /// one is a lifecycle change, and lifecycle changes need somebody to make them. This is that
    /// somebody, and it exists per substream recorder because that is what owns the frames.</para>
    ///
    /// <para><b>What it does not do is start a tier this camera cannot run.</b> That refusal is
    /// <see cref="LiveSettings.Apply"/>'s, made once and reported, so by the time the mode reaches
    /// this loop it is a mode this camera can honour. A second check here would be a second place
    /// for the two to disagree.</para>
    ///
    /// <para>Polled rather than signalled, once a second, which is the same interval the stop file
    /// is checked on and for the same reason: a reload arrives as a file, and a second's delay on
    /// a subprocess that takes several to load a model is not the part anybody notices.</para>
    /// </summary>
    private static async Task RunObjectTierAsync(
        Plan plan, SubjectWindow subjects, AiOptions ai, ContinuousRecorder recorder,
        string codec, Tally tally, Action<string> log, CancellationToken ct)
    {
        ObjectDetector? objects = null;
        CancellationTokenSource? life = null;
        Task classifying = Task.CompletedTask;
        var announce = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var wanted = plan.Ai;

                if (wanted.Running && objects is null)
                {
                    // Its own token inside the tier's, so a deliberate stop can be told from the
                    // detector dying - which decides whether RunObjectDetectorAsync raises the
                    // alarm about nothing classifying this camera any more.
                    life = CancellationTokenSource.CreateLinkedTokenSource(ct);

                    objects = new ObjectDetector(codec, ai);
                    objects.Log += log;
                    objects.Detected += subjects.Record;
                    objects.ReadyReceived += subjects.RecordReady;

                    recorder.FrameReceived += objects.Push;
                    classifying = RunObjectDetectorAsync(objects, log, life.Token);

                    // Silent on the first pass: the plan has already said what this camera is set
                    // to, and a second line saying the same thing at start-up is noise on a run
                    // that opens fourteen of them.
                    if (announce)
                        log($"ai: {wanted.Mode} - the detector is starting. Until it answers, " +
                            "nothing is suppressed.");
                }
                else if (!wanted.Running && objects is not null)
                {
                    recorder.FrameReceived -= objects.Push;

                    tally.AiFrames += objects.FramesAnalysed;
                    tally.AiSightings += objects.SightingsWithSomething;

                    life!.Cancel();
                    objects.Dispose();
                    try { await classifying; } catch { }

                    life.Dispose();
                    life = null;
                    objects = null;
                    classifying = Task.CompletedTask;

                    log("ai: off - nothing is classifying this camera now, and every trigger is " +
                        "recorded. That is what off means here, not a fault.");
                }

                announce = true;
                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (objects is not null)
            {
                recorder.FrameReceived -= objects.Push;

                tally.AiFrames += objects.FramesAnalysed;
                tally.AiSightings += objects.SightingsWithSomething;

                objects.Dispose();
                try { await classifying; } catch { }
            }

            life?.Dispose();
        }
    }

    /// <summary>
    /// Waits until the audit has settled the question this observer was asked, then shuts it
    /// down. Only one verdict ends observation - the camera's own detector fired - because the
    /// other outcomes all leave the observer doing a job.
    /// </summary>
    private static async Task StopObservingWhenSettledAsync(
        Plan plan, ContinuousRecorder recorder, PixelMotionDetector detector,
        CancellationTokenSource observing, CancellationToken ct)
    {
        if (plan.Audit is not { } audit) return;

        try
        {
            while (audit.StillObserving) await Task.Delay(AuditInterval, ct);
        }
        catch (OperationCanceledException) { return; }

        recorder.FrameReceived -= detector.Push;
        detector.Dispose();
        observing.Cancel();
    }

    /// <summary>
    /// Asks each audit, once a minute, whether it has anything to say yet. Cheap by
    /// construction: an audit that has already reached a verdict answers null forever after, so
    /// a finding is stated once rather than restated every minute until morning.
    /// </summary>
    private static async Task AuditLoopAsync(List<Plan> plans, int width, CancellationToken ct)
    {
        var audited = plans.Where(p => p.Audit is not null).ToList();
        if (audited.Count == 0) return;

        try
        {
            while (true)
            {
                await Task.Delay(AuditInterval, ct);

                foreach (var plan in audited)
                {
                    if (plan.Audit!.Assess(DateTimeOffset.UtcNow) is not { } finding) continue;

                    var mark = finding.Verdict == TriggerVerdict.OnvifSilent ? "!" : " ";

                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {plan.Cam.Id.PadRight(width)}  " +
                                      $"audit{mark} {finding.Message}");

                    if (finding.Verdict == TriggerVerdict.OnvifSilent)
                        Console.WriteLine($"{new string(' ', width + 20)}" +
                                          $"pin it with: config set {plan.Cam.Id} motionMode pixel");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    /// <summary>
    /// Runs the detector's FFmpeg subprocess. A detector that dies must not take the substream
    /// recording with it - losing detection on one camera is bad, losing its footage is worse -
    /// so this reports and returns rather than propagating.
    /// </summary>
    /// <summary>
    /// Says the recorder is alive, every few seconds, for as long as it runs.
    ///
    /// <para>Necessary since the substream stopped being kept: silence in the footage tree used
    /// to mean a fault and now means an empty corridor, so nothing downstream can tell a stopped
    /// recorder from a quiet night without being told. See <see cref="RecorderHeartbeat"/>.</para>
    ///
    /// <para>The file is removed on the way out, so a clean stop is noticed at once rather than
    /// a minute later - and left behind by a crash, which is exactly when going stale is the
    /// right behaviour.</para>
    /// </summary>
    private static async Task HeartbeatLoopAsync(
        List<Plan> plans, LiveRetention retention, CancellationTokenSource life)
    {
        var ct = life.Token;
        var started = DateTimeOffset.Now;
        var pid = Environment.ProcessId;

        // A stop left behind by a previous run must not shut this one down the instant it comes
        // up, which would be indistinguishable from a recorder that refuses to start.
        RecorderControl.ClearStop();

        // Same reasoning, milder consequence: a reload left behind would be applied against a
        // config this recorder has only just read, which is a no-op that would still print.
        RecorderControl.ClearReload();

        try
        {
            while (!ct.IsCancellationRequested)
            {
                // Rebuilt every beat rather than once at the top, because the half of it worth
                // having changes: a detector that dies at four in the morning has to show up here,
                // and a list built at start-up would go on describing the plan for ever.
                RecorderHeartbeat.Write(new Heartbeat
                {
                    Pid = pid,
                    StartedAt = started,
                    LiveTunables = true,
                    ReportsClips = true,

                    // What is actually recording, said by the thing that is doing it. Nothing
                    // else on this host can answer it: both live processes run as SYSTEM, so a
                    // process query for their executable path is refused.
                    Build = OpenTrueView.Probe.Build.Current,
                    At = DateTimeOffset.Now,
                    Cameras = plans
                        .Select(p =>
                        {
                            var clip = p.Live.Clip;
                            return new HeartbeatCamera(
                                p.Cam.Id, p.Clips, p.Substream, p.KeepSubstream, p.Live.Detecting(p),
                                p.CanClassify, clip?.Since, clip?.File, p.Live.LastClipEnded?.Value);
                        })
                        .ToList()
                });

                // Checked every second rather than once per heartbeat: a stop asked for from a
                // page should not sit for ten seconds looking like it was ignored. The whole
                // interval is one file existence check per second, which is nothing beside what
                // this process is doing to fourteen video streams.
                for (var waited = TimeSpan.Zero;
                     waited < RecorderHeartbeat.Interval && !ct.IsCancellationRequested;
                     waited += TimeSpan.FromSeconds(1))
                {
                    if (RecorderControl.ReloadRequested())
                    {
                        RecorderControl.ClearReload();
                        ApplyLiveSettings(plans, retention);
                    }

                    if (RecorderControl.StopRequested())
                    {
                        Console.WriteLine("\nstop requested - closing open clips");
                        RecorderControl.ClearStop();

                        // The same path Ctrl+C takes: every recorder sees the cancellation,
                        // closes the clip it has open and writes its sidecar.
                        life.Cancel();
                        return;
                    }

                    // A nudge - a clip opened or closed - ends the wait so the beat is written now.
                    if (await RecorderHeartbeat.WaitForNudgeAsync(TimeSpan.FromSeconds(1), ct)) break;
                }
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            RecorderHeartbeat.Clear();
        }
    }

    /// <summary>
    /// Says, once and loudly, that pixel detection cannot start - before any of it does.
    ///
    /// <para><b>Why this is here rather than in <see cref="OpenTrueViewConfig.Validate"/>.</b> Anything
    /// Validate returns exits 2, and a recorder that refused to start over a missing helper would
    /// stop the eight cameras that do not need it from recording either - turning a partial outage
    /// into a total one. The same reasoning keeps the object tier out of Validate. So this runs,
    /// and shouts.</para>
    ///
    /// <para><b>And it asks the question that is really about this process.</b> Unlike
    /// <c>config check</c>, which has to reason about an account it is not, <c>run</c> <i>is</i>
    /// the process that will start the detectors - so its own ability to start FFmpeg is the whole
    /// answer, with no inference in it. On 2026-08-22 this would have printed at 09:15 instead of
    /// six cameras going quiet until somebody happened to look.</para>
    /// </summary>
    private static void WarnAboutFfmpeg(List<Plan> plans)
    {
        if (!plans.Any(p => p.PixelMotion)) return;

        var probe = Ffmpeg.Probe();
        if (probe.Resolvable) return;

        // Cameras this run is actually driving, not the whole config - 'run cam-22' should not be
        // told about eleven cameras it was not asked to record.
        var dark = plans.Where(p => p.PixelMotion && !p.OnvifMotion).Select(p => p.Cam.Id).ToList();
        var blinded = plans.Where(p => p.PixelMotion && p.OnvifMotion).Select(p => p.Cam.Id).ToList();

        Console.Error.WriteLine();
        Console.Error.WriteLine("  !! FFmpeg could not be started, so there will be NO pixel motion detection.");
        Console.Error.WriteLine($"     {probe.Failure}");
        Console.Error.WriteLine($"     {Ffmpeg.WhatItIsFor}");

        if (probe.Path is { } near)
            Console.Error.WriteLine($"     There is a copy at {near} which this account cannot start.");

        if (dark.Count > 0)
        {
            Console.Error.WriteLine();
            Console.Error.WriteLine($"     {dark.Count} camera(s) have no other trigger and will record NOTHING:");
            Console.Error.WriteLine($"       {string.Join(", ", dark)}");
        }

        if (blinded.Count > 0)
            Console.Error.WriteLine($"     {blinded.Count} camera(s) keep their own detector and lose the " +
                                    $"second opinion the audit needs: {string.Join(", ", blinded)}");

        Console.Error.WriteLine();
        Console.Error.WriteLine("     Recording continues for everything that does not need it. The heartbeat");
        Console.Error.WriteLine("     reports those cameras as armed and NOT detecting, so the light and");
        Console.Error.WriteLine("     /machine.html will say so rather than showing green.");
        Console.Error.WriteLine();
    }

    private static async Task RunDetectorAsync(PixelMotionDetector detector, Action<string> log, CancellationToken ct)
    {
        try
        {
            await detector.RunAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            log($"motion: detection stopped - {ex.Message.Trim()}. Recording continues.");
        }
    }

    /// <summary>
    /// Runs the object tier, and says loudly when it stops.
    ///
    /// <para>Deliberately <b>not</b> restarted here. The gate opens when the classifier cannot be
    /// asked, so a dead detector costs precision and never footage - and restarting a helper that
    /// is failing for a permanent reason, every few seconds, all night, would fill the log of a
    /// site that is recording perfectly well. It comes back when the substream recorder does,
    /// which is the same restart every other part of this camera gets.</para>
    /// </summary>
    private static async Task RunObjectDetectorAsync(ObjectDetector detector, Action<string> log, CancellationToken ct)
    {
        try
        {
            await detector.RunAsync(ct);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            log($"ai: the detector stopped - {ex.Message.Trim()}");
        }

        if (ct.IsCancellationRequested) return;

        log("ai: nothing is classifying this camera now, so every trigger will be recorded. " +
            "Check it with 'config ai --check'.");
    }

    /// <summary>
    /// The restart loop both tiers share. A recorder that returns without the run being
    /// cancelled has lost its stream - both recorders swallow RTSP faults by design, so a dead
    /// camera cannot take the process down - which makes noticing the quiet return this
    /// method's whole job.
    /// </summary>
    private static async Task SuperviseAsync(
        string tag, CancellationToken ct,
        Func<Action<string>, CancellationToken, Task> body,
        Action onRestart)
    {
        var backoff = TimeSpan.FromSeconds(5);

        void Log(string message) => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {tag}  {message}");

        while (!ct.IsCancellationRequested)
        {
            var startedAt = DateTimeOffset.UtcNow;

            try
            {
                await body(Log, ct);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                Log($"failed: {ex.Message.Trim()}");
            }

            if (ct.IsCancellationRequested) return;

            onRestart();

            // A recorder that survived a while was healthy and hit something transient; one
            // that died immediately is misconfigured or the camera is down. Reset the backoff
            // for the first case only, or a camera refusing connections gets hammered forever.
            if (DateTimeOffset.UtcNow - startedAt > TimeSpan.FromMinutes(2))
                backoff = TimeSpan.FromSeconds(5);

            Log($"stream ended; reconnecting in {backoff.TotalSeconds:0}s");

            try { await Task.Delay(backoff, ct); }
            catch (OperationCanceledException) { return; }

            backoff = TimeSpan.FromSeconds(Math.Min(120, backoff.TotalSeconds * 2));
        }
    }

    private static async Task SweepLoopAsync(
        OpenTrueViewConfig config, LiveRetention retention, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            // The policy is read through the holder every pass rather than taken from the config
            // this loop was handed, and that is the whole of what makes the three clocks live. It
            // arrives as the whole storage block so the sweep goes on reading the type it always
            // read - and the root in it is the one this run started with, because LiveRetention
            // never adopts a new one.
            var live = config with { Storage = retention.Storage };
            retention.LastSweep = DateTimeOffset.Now;

            try
            {
                var result = Retention.Sweep(live);

                foreach (var note in result.Notes)
                    Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] retention  {note}");

                if (Retention.FreeBytes(live.Storage.Root) is { } free)
                {
                    var freeGb = free / 1024.0 / 1024 / 1024;
                    if (freeGb < live.Storage.MinFreeGb * 1.5)
                        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] retention  {freeGb:0.0} GB free, " +
                                          $"floor is {live.Storage.MinFreeGb} GB");
                }
            }
            catch (Exception ex)
            {
                // Retention failing must never stop recording. Losing the oldest footage late
                // is recoverable; not recording today is not.
                Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] retention  sweep failed: {ex.Message}");
            }

            try { await Task.Delay(SweepInterval, ct); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// Splits "run cam-22 cam-26 --for 90" into camera names and a duration. The value after
    /// --for has to be consumed explicitly - treating every non-flag word as a camera name
    /// makes "run --for 90" look like a request to record a camera called 90, and then report
    /// that no cameras matched.
    /// </summary>
    /// <summary>
    /// Holds a recorder with nothing to record yet, and hands back the config once there is.
    ///
    /// <para><b>Cameras present at start are taken at once.</b> Cameras that arrive while waiting
    /// are taken when the setup wizard says it has finished (it drops a reload request), or once
    /// the config has sat unchanged for <see cref="SettleTime"/> - so cameras added one by one,
    /// from the browser or the console, are all picked up together instead of the first one
    /// starting a recorder that then misses the rest until a restart.</para>
    ///
    /// <para>It writes a heartbeat marked <c>Waiting</c>, so the pages say "waiting for cameras"
    /// rather than "not running", and so a second recorder is not started beside it. A stop
    /// request ends it like it ends a running recorder. Null means it was stopped.</para>
    /// </summary>
    internal static async Task<OpenTrueViewConfig?> WaitForCamerasAsync(CancellationToken ct)
    {
        var started = DateTimeOffset.Now;
        var first = true;
        var said = "";
        DateTime? lastChange = null;
        DateTime lastStamp = default;

        RecorderControl.ClearStop();
        RecorderControl.ClearReload();

        void Say(string line)
        {
            if (line == said) return;
            said = line;
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {line}");
        }

        try
        {
            for (var tick = 0; !ct.IsCancellationRequested; tick++)
            {
                if (RecorderControl.StopRequested())
                {
                    RecorderControl.ClearStop();
                    Console.WriteLine("stop requested - was waiting for cameras, nothing to close");
                    RecorderHeartbeat.Clear();
                    return null;
                }

                OpenTrueViewConfig? config = null;
                var path = OpenTrueViewConfig.ResolvePath();
                try
                {
                    if (File.Exists(path))
                    {
                        var stamp = File.GetLastWriteTimeUtc(path);
                        if (stamp != lastStamp) { lastStamp = stamp; lastChange = DateTime.UtcNow; }
                        config = OpenTrueViewConfig.Load(path);
                    }
                }
                catch (Exception ex)
                {
                    Say($"cannot read {path} yet ({ex.Message.ReplaceLineEndings(" ")}) - still waiting");
                }

                var ready = config is not null
                            && config.Cameras.Any(c => c.Enabled)
                            && config.Validate().Count == 0;

                if (ready)
                {
                    var settled = lastChange is { } changed && DateTime.UtcNow - changed >= SettleTime;
                    if (first || RecorderControl.ReloadRequested() || settled)
                    {
                        RecorderControl.ClearReload();
                        if (!first) Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] cameras are set up - starting to record");
                        return config;
                    }

                    Say("cameras found - starting once setup is finished");
                }
                else
                {
                    Say(config is null
                        ? $"waiting for setup - no config yet at {path}. Finish setting up in the browser."
                        : config.Cameras.Any(c => c.Enabled)
                            ? "waiting - the config has problems: " + string.Join("; ", config.Validate())
                            : "waiting for cameras - add them in the browser (Settings, or the setup wizard).");
                }

                first = false;

                // A heartbeat every interval, checked every second - the same cadence as a
                // running recorder, so a stop asked for from a page is never ignored for long.
                if (tick % (int)RecorderHeartbeat.Interval.TotalSeconds == 0)
                    RecorderHeartbeat.Write(new Heartbeat
                    {
                        Pid = Environment.ProcessId,
                        StartedAt = started,
                        At = DateTimeOffset.Now,
                        Build = OpenTrueView.Probe.Build.Current,
                        Waiting = true
                    });

                await Task.Delay(TimeSpan.FromSeconds(1), ct);
            }
        }
        catch (OperationCanceledException) { }

        RecorderHeartbeat.Clear();
        return null;
    }

    /// <summary>How long a newly written config must sit still before a waiting recorder takes it.</summary>
    internal static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(20);

    private static (List<string> Cameras, int? Seconds) ParseArgs(string[] args)
    {
        var cameras = new List<string>();
        int? seconds = null;

        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] is "--for" or "--seconds")
            {
                if (i + 1 < args.Length && int.TryParse(args[i + 1], out var n)) { seconds = n; i++; }
                continue;
            }

            if (args[i].StartsWith("--")) continue;

            cameras.Add(args[i]);
        }

        return (cameras, seconds);
    }
}

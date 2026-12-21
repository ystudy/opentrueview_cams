namespace OpenTrueView.Probe;

/// <summary>What one camera is actually having written to disk, right now.</summary>
public sealed record CameraRecording
{
    public string Camera { get; init; } = "";

    /// <summary>Whether the continuous tier is switched on for this camera in the config.</summary>
    public bool ContinuousConfigured { get; init; }

    public DateTimeOffset? LastContinuousWrite { get; init; }
    public DateTimeOffset? LastClipWrite { get; init; }

    /// <summary>Something was written for this camera inside the freshness window: a motion
    /// clip (<see cref="Motion"/>) or a continuous segment (<see cref="Continuous"/>).</summary>
    public bool Writing { get; init; }

    /// <summary>
    /// A motion clip is being cut right now. From the recorder's own word where it gives it
    /// (<see cref="Heartbeat.ReportsClips"/>), confirmed against the file; from the footage
    /// folder for an older recorder.
    /// </summary>
    public bool Motion { get; init; }

    /// <summary>When the open motion clip started, where the recorder said.</summary>
    public DateTimeOffset? MotionSince { get; init; }

    /// <summary>
    /// The recorder says a clip is open and the file has not grown for longer than
    /// <see cref="RecordingState.Confirm"/> - a disk that is full or refusing, or a stream that
    /// died mid-clip. Never shown as REC: the whole point of reading the disk is that a red light
    /// means footage exists.
    /// </summary>
    public bool MotionFailing { get; init; }

    /// <summary>A continuous (all-day) segment was written inside the freshness window.</summary>
    public bool Continuous { get; init; }

    /// <summary>The last time motion was recorded on this camera today: an open clip's latest
    /// write, the newest clip's, or when the recorder last closed one.</summary>
    public DateTimeOffset? LastMotion { get; init; }

    /// <summary>
    /// A recorder is running and has this camera armed - so nothing being written means nothing
    /// has moved, rather than meaning nobody is watching. The distinction is the whole point:
    /// under motion-triggered recording those two states look identical on disk and could not be
    /// more different.
    /// </summary>
    public bool Watching { get; init; }

    /// <summary>
    /// Armed, and nothing is actually able to notice anything: no event pump and no working
    /// differencer. The camera is open, the stream is being pulled, and a clip can never be cut.
    ///
    /// <para>This exists because on 2026-08-22 six cameras sat in exactly this state for six
    /// hours behind a green light. <see cref="Watching"/> answers "has a recorder got this camera
    /// open", which is what it always meant and is still worth knowing; it was being read as
    /// "is this camera covered", which is a different question. See
    /// <see cref="HeartbeatCamera.Detecting"/>.</para>
    ///
    /// <para>False for a recorder too old to report it. Not saying is not the same as saying no,
    /// and a page that raised an alarm over a missing field would be crying wolf at a site that
    /// is recording perfectly well.</para>
    /// </summary>
    public bool ArmedNotDetecting { get; init; }

    /// <summary>Whether a clip can be triggered for this camera at all.</summary>
    public bool CanTrigger { get; init; }

    /// <summary>Seconds since anything was written, or null if nothing ever was.</summary>
    public double? QuietFor { get; init; }
}

/// <summary>The fleet's answer, plus the one judgement that only makes sense fleet-wide.</summary>
public sealed record FleetRecording
{
    public IReadOnlyList<CameraRecording> Cameras { get; init; } = [];

    /// <summary>At least one camera is being written to.</summary>
    public bool AnyWriting { get; init; }

    /// <summary>A recorder is running and said so recently.</summary>
    public bool RecorderRunning { get; init; }

    /// <summary>How long it has been up, when one is.</summary>
    public TimeSpan? RecorderUptime { get; init; }

    /// <summary>
    /// Nothing anywhere is being written, and at least one camera is configured to be.
    ///
    /// <para>Said once, at fleet level, because it is a fact about the recorder rather than
    /// about any camera - and fourteen tiles each independently reporting "not recording" is
    /// how a page trains people to ignore it. Same argument the event log makes for computing a
    /// run of refused sign-ins rather than leaving it to be spotted.</para>
    /// </summary>
    public bool RecorderLooksStopped { get; init; }

    /// <summary>
    /// Cameras a recorder has open and cannot notice anything on. Named rather than counted,
    /// because the list is the work - see <see cref="CameraRecording.ArmedNotDetecting"/>.
    ///
    /// <para>Worse than <see cref="RecorderLooksStopped"/> in one specific way: a stopped recorder
    /// is at least visible as a grey light, and this looks exactly like a working site.</para>
    /// </summary>
    public IReadOnlyList<string> ArmedNotDetecting { get; init; } = [];
}

/// <summary>
/// Whether footage is being recorded, answered from the footage tree rather than from the config.
///
/// <para><b>The config is a statement of intent and the tree is ground truth.</b> That is the
/// oldest rule in this project - it is why the codec comes off the SDP, why the keyframe interval
/// is measured on the wire, and why <see cref="TriggerAudit"/> exists at all. It applies with
/// particular force here: <c>continuous: true</c> means somebody configured this camera to be
/// recorded, and says nothing whatever about whether a recorder is running. Telling a viewer
/// "recording" on the strength of a settings file, while <c>run</c> is not even started, would be
/// the most consequential version of that lie this app could tell - it is the one claim on the
/// whole wall that somebody might rely on and not discover was wrong until they needed the
/// footage.</para>
///
/// <para><b>It costs two directory listings and two stats per camera.</b> Only the newest file in
/// each tier is examined, found by name rather than by date: the recorder names both clips and
/// segments <c>yyyyMMdd-HHmmss</c>, so the last name in order is the one being written. Statting
/// every file in a day folder would be several hundred per camera, on a page that polls.</para>
/// </summary>
public static class RecordingState
{
    /// <summary>
    /// How recently something must have been written to count as recording.
    ///
    /// <para>Generous on purpose. A continuous segment is flushed as it is written so its
    /// timestamp moves every second or two, but a camera at 4 fps mid-rotation, a host under
    /// load, and a filesystem with lazy timestamp updates all argue for slack. Being slow to
    /// notice a stop costs a minute; calling a working recorder stopped costs trust in the
    /// indicator, and an indicator nobody believes is worse than none.</para>
    /// </summary>
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(45);

    /// <summary>
    /// How long an open clip may go without its file growing before it is called failing.
    /// Clips are written in fragments, a keyframe interval apart - a few seconds on most cameras,
    /// eight or more on some - so this is several of those, not one.
    /// </summary>
    public static readonly TimeSpan Confirm = TimeSpan.FromSeconds(20);

    /// <param name="heartbeat">
    /// Where to get the recorder's liveness from. A <b>function</b> rather than a value, so that
    /// "no recorder is running" can be expressed at all: as a plain nullable, null had to mean
    /// "not supplied" and fell through to reading the real file, which made every test of the
    /// stopped case silently depend on whether a recorder happened to be running on the machine.
    /// It passed for months of nothing and failed the moment a real run was going - the right way
    /// round, but only by luck. Null here means "read the file"; <c>() => null</c> means "there
    /// is none".
    /// </param>
    public static FleetRecording Read(OpenTrueViewConfig config, DateTimeOffset? now = null,
                                      Func<Heartbeat?>? heartbeat = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cameras = new List<CameraRecording>();

        // Anything older than Stale is treated as absent, which is what a killed recorder leaves.
        var beat = (heartbeat ?? RecorderHeartbeat.Read)();
        if (beat is not null && beat.Age(at) > RecorderHeartbeat.Stale) beat = null;

        foreach (var cam in config.Cameras.Where(c => c.Enabled))
        {
            // The day folder the recorder would be writing into at this moment. A run started
            // yesterday has already rolled over - directories resolve per clip and per segment,
            // not per run - so today's folder is the only one that can be live.
            var day = at.LocalDateTime.ToString("yyyy-MM-dd");
            var dayDir = Path.Combine(config.Storage.Root, cam.Id, day);

            var (clip, clipPath) = NewestWrite(dayDir);
            var (continuous, _) = NewestWrite(Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder));

            var latest = Later(clip, continuous);
            var quiet = latest is { } l ? (at - l).TotalSeconds : (double?)null;

            var segmentWriting = continuous is { } s && (at - s).TotalSeconds <= Fresh.TotalSeconds;

            var armed = beat?.Cameras.FirstOrDefault(
                h => h.Camera.Equals(cam.Id, StringComparison.OrdinalIgnoreCase));

            bool clipOpen, failing = false;
            DateTimeOffset? since = null;

            if (beat is { ReportsClips: true })
            {
                // The recorder's own word, written the moment a clip opens or closes - then
                // checked against the file, because a recorder can believe it is recording while
                // nothing reaches the disk. A clip just opened gets the confirmation window as
                // grace: its first fragment may not be out yet.
                since = armed?.ClipSince;
                var grew = armed?.ClipFile is { } file ? LastWrite(file) : null;
                var fresh = (since is { } st && at - st <= Confirm)
                            || (grew is { } g && at - g <= Confirm);

                clipOpen = since is not null && fresh;
                failing = since is not null && !fresh;
                if (clipOpen && grew is { } written) clip = Later(clip, written);
            }
            else
            {
                // An older recorder says nothing about clips, so read the folder. Its newest clip
                // is open when its sidecar is missing *or says open* - a clip has carried an open
                // sidecar from its first frame since 2026-09-04 (exports from a clip still being
                // cut), and a test for "no sidecar" alone never lit REC for a motion clip again.
                clipOpen = clipPath is not null
                           && SidecarSaysOpen(clipPath)
                           && clip is { } c && (at - c).TotalSeconds <= Fresh.TotalSeconds;
            }

            var lastMotion = Later(clip, armed?.LastClipEnded);

            cameras.Add(new CameraRecording
            {
                Camera = cam.Id,
                ContinuousConfigured = config.ContinuousEnabledFor(cam),
                LastClipWrite = clip,
                LastContinuousWrite = continuous,
                Writing = clipOpen || segmentWriting,
                Motion = clipOpen,
                MotionSince = clipOpen ? since : null,
                MotionFailing = failing,
                Continuous = segmentWriting,
                LastMotion = lastMotion,
                Watching = armed is not null,
                ArmedNotDetecting = armed is not null && armed.Detecting == false,
                CanTrigger = armed?.Clips ?? false,
                QuietFor = quiet
            });
        }

        return new FleetRecording
        {
            Cameras = cameras,
            AnyWriting = cameras.Any(c => c.Writing),
            RecorderRunning = beat is not null,
            RecorderUptime = beat is null ? null : at - beat.StartedAt,

            // Keyed on the recorder saying nothing rather than on the disk saying nothing.
            //
            // While the substream was kept, silence *was* the fault - something was written every
            // second of every day. Under motion-triggered recording silence is the ordinary state
            // of a quiet night, so a warning built on it would fire on every well-behaved site
            // and stay quiet on the one where the recorder died at four in the morning. Exactly
            // the wrong way round, and the reason the recorder now says so itself.
            RecorderLooksStopped = beat is null && config.Cameras.Any(c => c.Enabled),

            // Said once at fleet level, like the line above and for the same reason: this is a
            // fact about the recorder rather than about any one camera, and six tiles each
            // independently reporting it is how a page teaches people to ignore it.
            ArmedNotDetecting = cameras.Where(c => c.ArmedNotDetecting).Select(c => c.Camera).ToList()
        };
    }

    private static DateTimeOffset? LastWrite(string file)
    {
        try { return File.Exists(file) ? new DateTimeOffset(File.GetLastWriteTime(file)) : null; }
        catch { return null; }
    }

    /// <summary>No sidecar yet, or one written at open and not yet replaced at close.</summary>
    private static bool SidecarSaysOpen(string clipPath)
    {
        var sidecar = ClipIndex.SidecarFor(clipPath);
        try
        {
            if (!File.Exists(sidecar)) return true;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(sidecar));
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Name.Equals("open", StringComparison.OrdinalIgnoreCase))
                    return p.Value.ValueKind == System.Text.Json.JsonValueKind.True;
            return false;
        }
        catch { return false; }
    }

    /// <summary>When the newest file in a folder was last written, and which file that was.</summary>
    private static (DateTimeOffset? At, string? Path) NewestWrite(string dir)
    {
        if (!Directory.Exists(dir)) return (null, null);

        string? newest = null;

        foreach (var file in Directory.EnumerateFiles(dir, "*.mp4"))
        {
            var name = Path.GetFileName(file);
            if (newest is null || string.CompareOrdinal(name, Path.GetFileName(newest)) > 0) newest = file;
        }

        if (newest is null) return (null, null);

        try { return (new DateTimeOffset(File.GetLastWriteTime(newest)), newest); }
        catch { return (null, newest); }
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;
}

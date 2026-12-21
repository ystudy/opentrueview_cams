using System.Text.Json;

namespace OpenTrueView.Probe;

/// <summary>What one camera is armed to do, as the running recorder sees it.</summary>
/// <param name="Watching">
/// The recorder has this camera open and armed. <b>Armed is not detecting</b> - see
/// <paramref name="Detecting"/>, which is the distinction six cameras were silently on the wrong
/// side of for six hours.
/// </param>
/// <param name="Detecting">
/// Something is actually able to raise motion for this camera right now: its event pump is up, or
/// its pixel differencer is running, or both.
///
/// <para><b>Why this is separate from <paramref name="Watching"/>.</b> On 2026-08-22 every pixel
/// detector on this fleet died on start-up because FFmpeg was not resolvable by the account the
/// recorder had moved to. Fourteen cameras really were armed - the RTSP sessions were open, the
/// substreams were being pulled - and six of them had no way left to notice anything. The
/// heartbeat said <c>watching: 14</c>, the menu-bar light was green, <c>/machine.html</c> agreed,
/// and the property went unrecorded. The number was correct about what it measured and silent
/// about the question anybody reads it for, which is this file's oldest and most expensive
/// shape.</para>
///
/// <para>Null means a recorder that did not report it, which is not the same as false. Readers
/// treat it as "nothing to say" rather than as an alarm: crying wolf at an older recorder is a
/// worse fault than the silence this replaces.</para>
/// </param>
/// <param name="CanClassify">
/// A detector could be <b>started</b> for this camera without restarting anything: its substream
/// is being pulled, and this site had a detector configured when the recorder built its plans.
///
/// <para>Deliberately not "one is running" and deliberately not <paramref name="Watching"/>
/// either, close as it is. It exists so that the one setting whose live answer differs per camera
/// - <c>aiMode</c> - can be answered by the surfaces rather than guessed at: see
/// <see cref="SettingEffect.PerCamera"/> and <see cref="CameraFacts"/>. Reading it off the config
/// instead would answer about the file that has just been edited rather than about the process
/// that is recording.</para>
///
/// <para>Null means a recorder that did not report it, and callers turn that into "restart it" -
/// the same direction as <paramref name="Detecting"/>, for the same reason.</para>
/// </param>
/// <param name="ClipSince">When the motion clip open right now started, or null when none is.
/// Written the moment a clip opens or closes (see <see cref="RecorderHeartbeat.Nudge"/>), not
/// only on the ten-second beat.</param>
/// <param name="ClipFile">The open clip's file, so a reader can confirm it is actually growing
/// rather than take the recorder's word for it.</param>
/// <param name="LastClipEnded">When this camera's most recent clip closed, in this run.</param>
public sealed record HeartbeatCamera(
    string Camera, bool Clips, bool Watching, bool KeepingSubstream, bool? Detecting = null,
    bool? CanClassify = null, DateTimeOffset? ClipSince = null, string? ClipFile = null,
    DateTimeOffset? LastClipEnded = null);

/// <summary>The recorder saying it is alive, and what it is doing.</summary>
public sealed record Heartbeat
{
    public int Pid { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset At { get; init; }
    public List<HeartbeatCamera> Cameras { get; init; } = [];

    /// <summary>
    /// Whether this recorder will adopt a live setting when asked, rather than needing a restart
    /// for everything.
    ///
    /// <para><b>Absent means no</b>, and that is the point of it existing. A recorder built
    /// before live settings ignores <c>recorder.reload</c> entirely, so telling somebody their
    /// threshold had been picked up - on the strength of the build doing the telling rather than
    /// the build doing the recording - would be a confident lie about a running NVR. The same
    /// shape as <see cref="HeartbeatCamera.Detecting"/>: what an older recorder did not say is
    /// not evidence of anything.</para>
    /// </summary>
    public bool LiveTunables { get; init; }

    /// <summary>
    /// Running with nothing to record yet: a packaged install's recorder service holds here until
    /// the setup wizard (or the console) adds cameras, instead of exiting and being restarted by
    /// the service manager every few seconds. See RunCommand.WaitForCamerasAsync.
    /// </summary>
    public bool Waiting { get; init; }

    /// <summary>
    /// This recorder reports open clips itself (<see cref="HeartbeatCamera.ClipSince"/>). Absent
    /// means an older build, whose silence about clips says nothing - readers then fall back to
    /// reading the footage folder.
    /// </summary>
    public bool ReportsClips { get; init; }

    /// <summary>
    /// Which build is <b>actually recording</b> - the commit the running process was compiled
    /// from, stated by that process rather than inferred about it.
    ///
    /// <para><b>Why the recorder has to be the one to say it.</b> The obvious way to answer this
    /// is to find the recorder's process and read the version off its executable, and on this site
    /// that returns nothing: both live processes run as SYSTEM, and CLAUDE.md already records
    /// <c>Get-Process().Path</c> failing for exactly that reason. So the question would be
    /// unanswerable on the only installation it matters for. The process that knows says so, the
    /// way it already says <see cref="HeartbeatCamera.Detecting"/>.</para>
    ///
    /// <para><b>What it makes visible is a state nothing could see before.</b> A deploy replaces
    /// the files and then restarts the recorder, and those are two steps. If the second one
    /// silently fails - or somebody copies a build in by hand and forgets - the install directory
    /// holds the new code and the property is still being recorded by the old, with every surface
    /// reporting a healthy site because it is one. It is simply not the site anybody thinks they
    /// are looking at. Compared against <see cref="OpenTrueView.Probe.Build.Current"/> that becomes a sentence
    /// instead of a surprise; see <c>MachineState</c>, which is where it is said.</para>
    ///
    /// <para>Null means a recorder built before this existed, and no reader treats that as a
    /// fault - the same rule as <see cref="HeartbeatCamera.Detecting"/> and
    /// <see cref="LiveTunables"/>. It is exactly the state this site's own recorder is in until
    /// the next deploy, which is the honest demonstration of why the rule is there.</para>
    /// </summary>
    public BuildStamp? Build { get; init; }

    public TimeSpan Age(DateTimeOffset now) => now - At;
}

/// <summary>
/// A file the recorder touches every few seconds to say it is running.
///
/// <para><b>Why this had to exist the moment the safety net was switched off.</b> While the
/// substream was kept, "is anything being written for this camera" was a perfectly good proxy for
/// "is the recorder alive" - something was written every second of every day, so silence meant a
/// fault. Under motion-only recording silence is the normal state: a camera watching an empty
/// corridor at 3am is supposed to write nothing for hours, and a warning keyed on that would
/// either fire all night or never fire at all. Both are useless, and the second is the dangerous
/// one, because a recorder that died at four o'clock would look exactly like a quiet night.</para>
///
/// <para>So the recorder says so itself. The footage tree still answers "is this camera writing
/// right now", which is what the REC light means; this answers "is anything watching", which is
/// the question that used to come free and no longer does.</para>
///
/// <para><b>It is a liveness signal and nothing more.</b> It is not a lock, it does not stop a
/// second recorder starting, and nothing refuses to run because of it - a heartbeat that could
/// prevent recording would be a worse fault than the one it reports.</para>
/// </summary>
public static class RecorderHeartbeat
{
    /// <summary>Written this often, so a reader can tell a stopped recorder from a slow one.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Older than this and the recorder is treated as gone. Six intervals: a host under load, a
    /// long GC pause and a slow disk should not between them raise an alarm, and being a minute
    /// late to report a stop is a far smaller cost than crying wolf at a working site.
    /// </summary>
    public static readonly TimeSpan Stale = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Beside the config, like the account store and the event log - and deliberately not under
    /// the footage root, which is a thing the recorder can be reconfigured to move.
    /// </summary>
    public static string ResolvePath() =>
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath())!, "recorder.json");

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Best effort throughout: a recorder must never stop recording over a status file.</summary>
    public static void Write(Heartbeat beat)
    {
        try
        {
            var path = ResolvePath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            // Temp plus replace, so a reader never catches a half-written file and concludes the
            // recorder has stopped.
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(beat, Json));

            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }
        catch { }
    }

    public static Heartbeat? Read()
    {
        try
        {
            var path = ResolvePath();
            if (!File.Exists(path)) return null;

            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            return JsonSerializer.Deserialize<Heartbeat>(stream);
        }
        catch
        {
            // Unreadable is not the same as absent, but both mean the same thing to a reader:
            // nothing here proves a recorder is running.
            return null;
        }
    }

    private static readonly SemaphoreSlim Nudged = new(0, 1);

    /// <summary>
    /// Asks the heartbeat loop to write now rather than at the end of its interval - a clip has
    /// opened or closed. Cheap and safe from any thread; repeated nudges collapse into one write.
    /// </summary>
    public static void Nudge()
    {
        try { if (Nudged.CurrentCount == 0) Nudged.Release(); } catch (SemaphoreFullException) { }
    }

    /// <summary>Waits up to <paramref name="timeout"/>, returning early (true) if nudged.</summary>
    public static async Task<bool> WaitForNudgeAsync(TimeSpan timeout, CancellationToken ct) =>
        await Nudged.WaitAsync(timeout, ct);

    /// <summary>Removed on a clean shutdown, so a stop is noticed immediately rather than in a minute.</summary>
    public static void Clear()
    {
        try { File.Delete(ResolvePath()); } catch { }
    }
}

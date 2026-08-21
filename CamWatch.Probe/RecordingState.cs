namespace CamWatch.Probe;

/// <summary>What one camera is actually having written to disk, right now.</summary>
public sealed record CameraRecording
{
    public string Camera { get; init; } = "";

    /// <summary>Whether the continuous tier is switched on for this camera in the config.</summary>
    public bool ContinuousConfigured { get; init; }

    public DateTimeOffset? LastContinuousWrite { get; init; }
    public DateTimeOffset? LastClipWrite { get; init; }

    /// <summary>Something was written for this camera inside the freshness window.</summary>
    public bool Writing { get; init; }

    /// <summary>Seconds since anything was written, or null if nothing ever was.</summary>
    public double? QuietFor { get; init; }
}

/// <summary>The fleet's answer, plus the one judgement that only makes sense fleet-wide.</summary>
public sealed record FleetRecording
{
    public IReadOnlyList<CameraRecording> Cameras { get; init; } = [];

    /// <summary>At least one camera is being written to.</summary>
    public bool AnyWriting { get; init; }

    /// <summary>
    /// Nothing anywhere is being written, and at least one camera is configured to be.
    ///
    /// <para>Said once, at fleet level, because it is a fact about the recorder rather than
    /// about any camera - and fourteen tiles each independently reporting "not recording" is
    /// how a page trains people to ignore it. Same argument the event log makes for computing a
    /// run of refused sign-ins rather than leaving it to be spotted.</para>
    /// </summary>
    public bool RecorderLooksStopped { get; init; }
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
    public static readonly TimeSpan Fresh = TimeSpan.FromSeconds(90);

    public static FleetRecording Read(CamWatchConfig config, DateTimeOffset? now = null)
    {
        var at = now ?? DateTimeOffset.Now;
        var cameras = new List<CameraRecording>();

        foreach (var cam in config.Cameras.Where(c => c.Enabled))
        {
            // The day folder the recorder would be writing into at this moment. A run started
            // yesterday has already rolled over - directories resolve per clip and per segment,
            // not per run - so today's folder is the only one that can be live.
            var day = at.LocalDateTime.ToString("yyyy-MM-dd");
            var dayDir = Path.Combine(config.Storage.Root, cam.Id, day);

            var clip = NewestWrite(dayDir);
            var continuous = NewestWrite(Path.Combine(dayDir, "continuous"));

            var latest = Later(clip, continuous);
            var quiet = latest is { } l ? (at - l).TotalSeconds : (double?)null;

            cameras.Add(new CameraRecording
            {
                Camera = cam.Id,
                ContinuousConfigured = config.ContinuousEnabledFor(cam),
                LastClipWrite = clip,
                LastContinuousWrite = continuous,
                Writing = quiet is { } q && q <= Fresh.TotalSeconds,
                QuietFor = quiet
            });
        }

        var any = cameras.Any(c => c.Writing);

        return new FleetRecording
        {
            Cameras = cameras,
            AnyWriting = any,

            // Only claimed when something was *meant* to be recording. On a site with the
            // continuous tier switched off everywhere, silence is the configuration working.
            RecorderLooksStopped = !any && cameras.Any(c => c.ContinuousConfigured)
        };
    }

    /// <summary>When the newest file in a folder was last written, or null if there is none.</summary>
    private static DateTimeOffset? NewestWrite(string dir)
    {
        if (!Directory.Exists(dir)) return null;

        string? newest = null;

        foreach (var file in Directory.EnumerateFiles(dir, "*.mp4"))
        {
            var name = Path.GetFileName(file);
            if (newest is null || string.CompareOrdinal(name, Path.GetFileName(newest)) > 0) newest = file;
        }

        if (newest is null) return null;

        try { return new DateTimeOffset(File.GetLastWriteTime(newest)); }
        catch { return null; }
    }

    private static DateTimeOffset? Later(DateTimeOffset? a, DateTimeOffset? b) =>
        a is null ? b : b is null ? a : a > b ? a : b;
}

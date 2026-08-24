namespace OpenTrueView.Probe;

/// <summary>
/// The audit entries that <b>both</b> surfaces can cause, written down once.
///
/// <para><b>Why this exists is a fault found twice in two days and swept a third time.</b> On
/// 2026-08-23 it turned out that lowering this site's clip retention from the console left no
/// trace at all, while the same change through the settings page wrote <c>retention-changed</c> -
/// one fact, two surfaces, and only one of them recording it. That was fixed for the storage
/// keys. Nobody swept the rest, and counting every slug against the files that write it found
/// <b>five more</b> in exactly the same state:</para>
///
/// <code>
///   camera-added        the page wrote it; config add and config add-subnet did not
///   camera-removed      the page wrote it; config remove did not
///   camera-tuned        the page wrote it; config tune --apply did not
///   cameras-reordered   the page wrote it; config order did not
///   ai-changed          the page wrote it; config ai did not
/// </code>
///
/// <para>So a site administered from the console - which is how this one is mostly administered,
/// and the only way it can be administered before an account exists - could add a camera, retune
/// its encoder, reorder the fleet, configure an object detector and remove a camera again, and
/// the record of what was done to it would be <b>empty</b>. That is the failure this log exists
/// to prevent, and it was hiding in the half of the log nobody had counted.</para>
///
/// <para><b>The wording lives here rather than at each call site</b>, which is the actual fix
/// rather than five more calls. Five pairs of duplicated sentences is five chances to drift, on a
/// project whose oldest and most expensive lesson is that a fact written down twice eventually
/// disagrees with itself because each copy is right where it is read - the post-roll default, the
/// palette, the live-settings table. The slug and the sentence are one thing, so they are one
/// method, and a self-test asserts no caller writes these slugs any other way.</para>
///
/// <para>It found one of its own while being written: the page interpolated
/// <see cref="TuneReport.Plan"/> - a <c>List&lt;string&gt;</c> - straight into the note, so every
/// <c>camera-tuned</c> entry it would ever write read
/// <c>System.Collections.Generic.List`1[System.String]</c> where the change should be. Latent
/// rather than live, because this site has never used that panel; permanent if it had.</para>
///
/// <para>Everything here goes through <see cref="EventLog.Write"/>, so it inherits that class's
/// one absolute rule: it never throws and it never blocks the action it is recording.</para>
/// </summary>
public static class SiteEvents
{
    /// <summary>
    /// A camera added, or re-probed and refreshed in place.
    ///
    /// <para>One slug for both, because a re-add <i>is</i> an add - it refreshes the entry and
    /// keeps the id, which is the correct response to changing a camera's settings and is the
    /// same kind of fact. Which of the two it was goes in the note, where it belongs.</para>
    /// </summary>
    public static void CameraAdded(Actor by, CameraConfig cam, bool updated, string? path = null) =>
        EventLog.Write(EventLog.CameraAdded, by, cam.Id,
            (updated ? "re-probed and refreshed in place" : $"added as {cam.Name}") +
            $" at {cam.Host}; record {cam.Record?.Summary}, view {cam.View?.Summary}", path);

    /// <summary>
    /// A camera forgotten, and the two things that outlive it.
    ///
    /// <para>The footage clause is not decoration. Retention will only delete a directory whose
    /// camera is <b>configured</b>, so the moment a camera is removed its tree stops being swept -
    /// which is the safe half of the alternative (deleting evidence as a side effect of tidying a
    /// list) and is invisible on disk. On a volume this file measures as filling on day 15, a tree
    /// nothing expires is worth an entry rather than a discovery.</para>
    /// </summary>
    public static void CameraRemoved(Actor by, CameraConfig cam, string? path = null) =>
        EventLog.Write(EventLog.CameraRemoved, by, cam.Id,
            $"{cam.Name} at {cam.Host}; its footage stays on disk and stops being expired", path);

    /// <summary>
    /// A camera taken out of service, or put back.
    ///
    /// <para><b>Two slugs, one method</b>, because the sentence differs and so should the filter -
    /// see <see cref="EventLog.CameraDisabled"/> for why this is the entry that outlives the
    /// footage it is about.</para>
    ///
    /// <para><b>The note says what actually happens to the footage, which is the opposite of what
    /// a removal does and is the easier of the two to get wrong.</b> Removing a camera stops
    /// retention sweeping its tree, so the footage sits there for ever; disabling one leaves it
    /// configured, so the tree goes on being expired while nothing refills it. Somebody reading
    /// these two entries side by side a year later must not have to remember which way round that
    /// is, so each says its own half rather than relying on the reader knowing the difference
    /// between the two verbs.</para>
    ///
    /// <para><b>What it deliberately does not say is that recording stopped</b>, because it did
    /// not. A running recorder builds its plans once and goes on recording a camera that has just
    /// been disabled, exactly as it goes on recording one that has just been removed - so an
    /// entry claiming otherwise would be this log asserting the reverse of what the site did, in
    /// the one place that is meant to settle such questions. The restart is the surfaces' business
    /// and they say it at the moment somebody is deciding; what belongs here is the standing
    /// change, and the timestamp on it is when the decision was made rather than when a recorder
    /// next happened to be restarted.</para>
    /// </summary>
    public static void CameraInService(Actor by, CameraConfig cam, string? path = null) =>
        EventLog.Write(cam.Enabled ? EventLog.CameraEnabled : EventLog.CameraDisabled, by, cam.Id,
            $"{cam.Name} at {cam.Host}; " + (cam.Enabled
                ? "it is recorded again from the next restart"
                : "it stops being recorded at the next restart, and its footage goes on being " +
                  "expired on the ordinary clock"), path);

    /// <summary>
    /// An encoder write that actually happened.
    ///
    /// <para>Never a dry run: the log is what was done to the fleet, and a dry run is by
    /// definition not that. The outcome goes in because <c>accepted but ignored</c> is the answer
    /// on six of this fleet's fourteen cameras, and it is exactly what somebody re-reading this in
    /// a month needs to see rather than reconstruct.</para>
    /// </summary>
    public static void CameraTuned(Actor by, TuneReport report, string? path = null) =>
        EventLog.Write(EventLog.CameraTuned, by, report.Camera,
            (report.Plan.Count == 0 ? "no change" : string.Join("; ", report.Plan)) +
            $" - {report.Outcome.ToString().ToLowerInvariant()}" +
            (report.Wire is { Length: > 0 } ? $"; on the wire {report.Wire}" : ""), path);

    /// <summary>
    /// The running order, which is one list read by five surfaces.
    ///
    /// <para>The whole order goes in rather than the one camera that moved, because that is what
    /// makes the entry answer the question it will be asked: not "what did somebody do" but "what
    /// was the fleet's order before this".</para>
    /// </summary>
    public static void CamerasReordered(Actor by, IEnumerable<string> order, string? path = null) =>
        EventLog.Write(EventLog.CamerasReordered, by, null, string.Join(", ", order), path);

    /// <summary>
    /// The object detector configured, changed, or switched off.
    ///
    /// <para><c>what</c> is the command rather than a camera, because this block is site-wide -
    /// and because the command is the field a site gets wrong, so it is the one worth being able
    /// to filter on a year later.</para>
    /// </summary>
    public static void AiChanged(Actor by, AiOptions? was, AiOptions? now, string? path = null) =>
        EventLog.Write(EventLog.AiChanged, by, now?.Command,
            now is null
                ? $"switched off; was {was?.Command ?? "(none)"}"
                : $"was {was?.Command ?? "(none)"}; looking for " +
                  (now.Classes.Length == 0 ? "anything it reports" : string.Join(", ", now.Classes)), path);
}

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
    /// A voice that went into the property.
    ///
    /// <para><b>Written when the talking ends rather than when it starts</b>, and only when at
    /// least one packet actually reached the camera. The distinction is deliberate: an entry
    /// written at the start would record an intention, and a session that failed to negotiate a
    /// backchannel would leave a line saying somebody talked through a camera that never played
    /// anything. What this log is for is what happened.</para>
    ///
    /// <para>The cost of that choice is a session lost to a crash leaving no entry, which is the
    /// same gap every other entry here has and the cheaper of the two ways to be wrong.</para>
    /// </summary>
    public static void Talked(Actor by, CameraConfig cam, TimeSpan spoke, string format, string? path = null) =>
        EventLog.Write(EventLog.Talked, by, cam.Id,
            $"{cam.Name} at {cam.Host}; {spoke.TotalSeconds:0.0}s of {format} through its speaker. " +
            "Nothing about it is recorded, so this entry is the only record of it", path);

    /// <summary>
    /// A camera that was moved.
    ///
    /// <para>Written when the move has <b>ended</b> and only when one actually started - the same
    /// rule <see cref="Talked"/> follows, for the same reason. An entry written up front records
    /// an intention, and a camera that refused the command would leave a line saying it had been
    /// moved when it had not.</para>
    ///
    /// <para>The direction and how long it ran go in rather than a position, deliberately. A
    /// position is what the camera reports and this fleet has cameras that report a position of
    /// zero whatever they are doing; what was <i>asked for</i> is a fact about the request and is
    /// true whether or not the motor obeyed.</para>
    /// </summary>
    public static void CameraMoved(
        Actor by, CameraConfig cam, PtzDirection direction, double speed, TimeSpan held,
        PtzVia via, string? path = null) =>
        EventLog.Write(EventLog.CameraMoved, by, cam.Id,
            $"{cam.Name} at {cam.Host}; {direction.ToString().ToLowerInvariant()} at " +
            $"{speed:0.##} for {held.TotalSeconds:0.0}s over {via.ToString().ToUpperInvariant()}. " +
            "Where a camera points is not recorded anywhere else, so this entry is the only " +
            "record of the change", path);

    /// <summary>
    /// A camera put back on one of its own saved positions.
    ///
    /// <para>Recorded separately from a nudge because it is the entry that closes the story a
    /// nudge opens. It also names the preset by both its token and its name, since the name is
    /// what somebody at the camera's own app will recognise and the token is what was sent.</para>
    /// </summary>
    public static void CameraSentToPreset(
        Actor by, CameraConfig cam, PtzPreset preset, PtzVia via, string? path = null) =>
        EventLog.Write(EventLog.CameraSentToPreset, by, cam.Id,
            $"{cam.Name} at {cam.Host}; sent to preset {preset.Token} ({preset.Name}) over " +
            $"{via.ToString().ToUpperInvariant()}. Unlike a nudge this lands somewhere definite, " +
            "which is why it is the way back", path);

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
    /// A rescan that moved a stored profile - the codec, picture size, frame rate or GOP the
    /// config pins for a camera.
    ///
    /// <para>Found 2026-08-24, hours after a rescan carried this site's first encoder change
    /// (OFFICE 1, H265 to H264) into the live config with no trace. <c>config rescan</c> was a
    /// sixth console verb rewriting the config in silence, and the sweep that found the five
    /// above could not find it: that sweep counted slugs against the files that write them, and
    /// no slug existed to count. A profile change is squarely inside the log's criterion - it is
    /// why footage on either side of a date decodes differently, and the config only ever holds
    /// the current answer.</para>
    ///
    /// <para><b>A rescan that moved nothing writes nothing.</b> The ordinary run of this command
    /// is fourteen cameras answering exactly what the config already says, and fourteen no-op
    /// entries per run is how a log stops being read. The judgement lives here rather than at the
    /// call site so it cannot drift from the wording. <b>And the view profile counts</b>, which
    /// the console's own tally used to ignore: a substream change moves what the wall decodes and
    /// what the pixel detector and the object tier are shown, and it is exactly half of what this
    /// site's own rescan carried.</para>
    /// </summary>
    public static void CameraRescanned(Actor by, CameraConfig was, CameraConfig now, string? path = null)
    {
        var record = was.Record?.Summary != now.Record?.Summary
            ? $"record {was.Record?.Summary ?? "(none)"} -> {now.Record?.Summary ?? "(none)"}" : null;
        var view = was.View?.Summary != now.View?.Summary
            ? $"view {was.View?.Summary ?? "(none)"} -> {now.View?.Summary ?? "(none)"}" : null;
        if (record is null && view is null) return;

        EventLog.Write(EventLog.CameraRescanned, by, now.Id,
            $"{now.Name} at {now.Host}; " +
            string.Join(", ", new[] { record, view }.Where(s => s is not null)), path);
    }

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

    /// <summary>
    /// The dynamic-DNS arrangement changed. The note names both ends - what it was and what it is
    /// - because the question a reader arrives with is "when did this site stop answering at that
    /// name", and the credential is never here, only whose account and which hostname.
    /// </summary>
    public static void DdnsChanged(Actor by, DdnsOptions? was, DdnsOptions? now, string? path = null) =>
        EventLog.Write(EventLog.DdnsChanged, by, now?.Hostname,
            now is null
                ? $"switched off; was {was?.Hostname ?? "(none)"} - the record keeps its last value"
                : $"was {was?.Hostname ?? "(none)"}; the recorder keeps it pointed at this site's " +
                  "public address from its next start", path);

    /// <summary>
    /// An API token issued - a standing credential for a caller that is not a browser.
    ///
    /// <para>The label and the cap go in because they are the two things somebody reading this in
    /// a year needs: which machine this was for, and the most it could ever do. The token itself
    /// is never here and never anywhere - only its hash is stored at all.</para>
    /// </summary>
    public static void TokenIssued(Actor by, string account, ApiToken token, string? path = null) =>
        EventLog.Write(EventLog.TokenIssued, by, account,
            $"'{token.Label}', capped at {token.Role.ToString().ToLowerInvariant()} - a standing " +
            "credential until it is revoked or the account is suspended", path);

    /// <summary>
    /// An API token revoked, with what the revocation undid - who issued it and when, which is
    /// gone from the store the moment the token is. Same rule as a hold release: the record of
    /// what was cancelled must be written before the cancelling destroys it.
    /// </summary>
    public static void TokenRevoked(Actor by, string account, ApiToken token, string? path = null) =>
        EventLog.Write(EventLog.TokenRevoked, by, account,
            $"'{token.Label}', capped at {token.Role.ToString().ToLowerInvariant()}, issued " +
            $"{token.Created.LocalDateTime:yyyy-MM-dd HH:mm}" +
            (token.CreatedBy is { Length: > 0 } ? $" by {token.CreatedBy}" : "") +
            " - anything still presenting it is refused from now", path);

    /// <summary>
    /// The storage block changed - the root moved, a clock, or the free floor.
    ///
    /// <para>These are exactly the entries the log exists for. It deliberately records very
    /// little - retention sweeps and reconnects are the job, not events - and what it keeps is
    /// the handful of things that are <i>hard to reconstruct afterwards</i>. A retention clock is
    /// the sharpest of them: the change is invisible until a sweep acts on it, what it then
    /// deletes does not come back, and the footage that would have answered "when was this
    /// shortened" is the footage it deleted.</para>
    ///
    /// <para>Shared by both storage keys rather than written per case, so a fourth storage
    /// setting is covered by existing and not by somebody remembering. <b>And shared by both
    /// surfaces since 2026-08-24</b>: this lived in <c>ConfigCommands</c> with the actor
    /// hardcoded to the console, so the settings page grew its own copy - which had already
    /// drifted, dropping the direction clauses below. A clock lowered from the page produced an
    /// entry missing exactly the warning the entry exists for.</para>
    /// </summary>
    /// <param name="path">
    /// Where to write, for the self-test only. Null is the resolved log, which is what every real
    /// caller wants - and the reason this is a parameter at all is that a test writing into the
    /// live audit trail is a worse fault than the one it is testing for. That happened once: the
    /// self-test put 120 fabricated <c>certificate-replaced</c> entries into this site's own log.
    /// </param>
    public static void StorageChanged(
        Actor by, OpenTrueViewConfig before, OpenTrueViewConfig after, string? path = null)
    {
        var was = before.Storage;
        var now = after.Storage;

        // Moving the root orphans footage at the old location, which retention then stops
        // expiring - silently. Its own entry, never something to infer from a settings line.
        if (!string.Equals(was.Root, now.Root, StringComparison.OrdinalIgnoreCase))
            EventLog.Write(EventLog.StorageRootMoved, by, now.Root,
                $"was {was.Root}; footage already there is not moved and stops being expired", path);

        if (was.RetentionDays == now.RetentionDays &&
            was.ContinuousRetentionDays == now.ContinuousRetentionDays &&
            was.MinFreeGb == now.MinFreeGb) return;

        // Which direction, and by which mechanism, because a reader a year from now should not
        // have to subtract two numbers to find out whether this entry is the one that explains
        // the missing footage. Both directions of "deletes more" are here: a shortened clock
        // expires footage by age, and a raised floor sends the space pass after the oldest
        // regardless of age. Different halves of Retention.Sweep, same consequence.
        var why = new List<string>();

        if (now.RetentionDays < was.RetentionDays || now.ContinuousRetentionDays < was.ContinuousRetentionDays)
            why.Add("a clock was lowered, so the next sweep expires footage that has not expired until now");

        if (now.MinFreeGb > was.MinFreeGb)
            why.Add("the free floor is higher, so the space pass takes the oldest footage sooner");

        EventLog.Write(EventLog.RetentionChanged, by, null,
            $"clips {was.RetentionDays} -> {now.RetentionDays} days, " +
            $"continuous {was.ContinuousRetentionDays} -> {now.ContinuousRetentionDays} days, " +
            $"free floor {was.MinFreeGb} -> {now.MinFreeGb} GB" +
            (why.Count > 0 ? " - " + string.Join("; ", why) : ""), path);
    }

    /// <summary>
    /// An export - the artefact that leaves the building, so the entry that matters most in the
    /// whole log: who took what, when, and - crucially - whether they acknowledged that it was
    /// spliced across time nothing was recorded. The note was duplicated verbatim between the
    /// page and the CLI until 2026-08-24, which is one drift away from the two surfaces
    /// describing one export two ways.
    /// </summary>
    public static void Exported(
        Actor by, ExportPlan plan, ExportResult result, string? reason, string? path = null) =>
        EventLog.Write(EventLog.Exported, by, plan.Camera,
            $"{plan.From.LocalDateTime:yyyy-MM-dd HH:mm:ss} to {plan.To.LocalDateTime:HH:mm:ss}, " +
            $"{result.Seconds:0.#}s, {result.Bytes / 1024.0 / 1024:0.#} MB, {result.Mode}" +
            (plan.Gaps.Count > 0 ? $", SPLICED across {plan.Gaps.Count} gap(s)" : "") +
            (reason is { Length: > 0 } ? $" - {reason}" : ""), path);
}

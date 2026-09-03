namespace OpenTrueView.Probe;

/// <summary>Which way a nudge goes. Named rather than signed, because a sign is easy to invert.</summary>
public enum PtzDirection { Left, Right, Up, Down, In, Out }

/// <summary>How a camera is spoken to about movement, decided by asking it.</summary>
public enum PtzVia
{
    /// <summary>Nothing answered. This camera cannot be moved by anything here.</summary>
    None,

    /// <summary>The standard: an ONVIF PTZ service with an axis and a profile to name.</summary>
    Onvif,

    /// <summary>Reolink's own HTTP API, for the cameras whose ONVIF does not mention their motor.</summary>
    Reolink
}

/// <summary>
/// What a nudge actually did, as opposed to what was asked of it.
///
/// <para>It returns the resolved <see cref="Effort"/> and not just the elapsed time because a
/// power does not always survive contact with the camera: below a transport's measured floor the
/// speed is raised and the hold cut to match, and a caller who asked for 1 and got 0.5 is entitled
/// to be told. Every surface prints this rather than repeating what it sent.</para>
/// </summary>
public readonly record struct PtzMoveResult(PtzEffort Effort, TimeSpan Took, PtzVia Via);

/// <summary>What one camera says it can move, and what this site has allowed it to.</summary>
public sealed record CameraPtzReport(string Camera, string Name, string Host)
{
    /// <summary>Which transport answered, if any. The measured answer, not a guess from the model.</summary>
    public PtzVia Via { get; init; } = PtzVia.None;

    /// <summary>Whether the camera listed an ONVIF PTZ service at all.</summary>
    public bool OnvifService { get; init; }

    /// <summary>What ONVIF says it can move. Empty with a service present is a real answer: nothing.</summary>
    public IReadOnlyList<PtzNodeFacts> Nodes { get; init; } = [];

    /// <summary>What the camera's own API says about its head, where it has one.</summary>
    public ReolinkPtz.Ability? Native { get; init; }

    /// <summary>
    /// How many media profiles the ONVIF PTZ configuration is bound into.
    ///
    /// <para>Zero is the quiet failure: every ONVIF move names a <i>profile</i>, so a node bound
    /// into no profile is a node nothing can address. A camera in that state answers GetNodes
    /// beautifully and faults on every move.</para>
    /// </summary>
    public int BoundToProfiles { get; init; }

    /// <summary>Where it says it is pointing now, if it would say. ONVIF only.</summary>
    public PtzStatus? Status { get; init; }

    /// <summary>Stored positions already on the camera. Not ours; the camera's own.</summary>
    public IReadOnlyList<PtzPreset> Presets { get; init; } = [];

    /// <summary>Whether this site has switched movement on for this camera.</summary>
    public bool Enabled { get; init; }

    /// <summary>
    /// How hard a nudge pushes this camera, 1 to 10 - what the site chose, beside what the camera
    /// can do. Always answered, because every camera resolves to something.
    /// </summary>
    public int Power { get; init; } = PtzPower.Default;

    /// <summary>Anything that went wrong on the way to the answers above.</summary>
    public List<string> Problems { get; init; } = [];

    /// <summary>The ONVIF profile a move would name, resolved once so survey and nudge agree.</summary>
    public string? ProfileToken { get; init; }

    /// <summary>Whether a move command could actually be sent, by whichever transport answered.</summary>
    public bool Addressable => Via is not PtzVia.None;

    public bool PanTilts => Via switch
    {
        PtzVia.Onvif => Nodes.Any(n => n.PanTilts),
        PtzVia.Reolink => Native?.PanTilts ?? false,
        _ => false
    };

    public bool Zooms => Via switch
    {
        PtzVia.Onvif => Nodes.Any(n => n.Zooms),
        PtzVia.Reolink => Native?.Zooms ?? false,
        _ => false
    };

    /// <summary>
    /// The one hint available without moving anything, and it is a hint rather than a verdict.
    ///
    /// <para>ONVIF makes <c>MoveStatus</c> optional, so its absence proves nothing on its own. But
    /// a camera reporting a position pinned at the origin, no move status at all and a clock at
    /// the Unix epoch is the shape a firmware stub takes, and saying so is more use than saying
    /// nothing. It never becomes a refusal: a hint that turned into one would have this refuse to
    /// drive a camera that does move.</para>
    ///
    /// <para><b>It is only ever asked of ONVIF.</b> A camera answering over its own API has
    /// already told us what kind of head it has, which is a better answer than an inference.</para>
    /// </summary>
    public bool LooksLikeAStub =>
        Via is PtzVia.Onvif && Nodes.Count > 0 &&
        Status is { PanTiltState: null, ZoomState: null } s &&
        s.Pan is null or 0 && s.Tilt is null or 0 &&
        (s.At is null || s.At.Value.Year <= 1970);
}

/// <summary>
/// <b>The movement survey, and the only thing that may move a camera.</b>
///
/// <para><b>Why a survey exists before a control does.</b> This is the order the sound work took
/// and it was right there for the same reason: the fleet's capability was a fact nobody had, and a
/// control feature written against an assumption is work aimed at hardware that may not exist.
/// Asking first is what turned this from a guess into the finding below.</para>
///
/// <para><b>On this fleet ONVIF is wrong about movement in both directions, which is why there are
/// two transports.</b> cam-17 - a fixed dome over an office - advertises a full ONVIF PTZ node,
/// every axis, 255 preset slots, and reports a position pinned at the origin with no move status
/// and a clock at the epoch. The four RLC-423 domes, which have 360 degrees of pan and hold preset
/// positions somebody aimed by hand, list <b>no ONVIF PTZ service at all</b>. So a PTZ feature
/// that spoke only the standard would drive the one camera that cannot move and refuse the four
/// that can - which is not a hypothetical, it is what the first version of this did.</para>
///
/// <para>Hence <see cref="InspectAsync"/> asks both and reports which answered, and the choice is
/// made <b>by asking rather than by matching a model string</b> - the standing rule that already
/// governs the codec, the picture size, the keyframe interval and whether a browser can decode
/// HEVC. A firmware update that gives these Reolinks a real ONVIF PTZ service is picked up without
/// anybody editing a list, and the next vendor with the same gap is handled for free.</para>
///
/// <para><b>Advertised is still not capable, and this class refuses to blur them.</b>
/// <see cref="CameraPtzReport.Addressable"/> says a move command would be <i>legal</i>. It does
/// not say a motor turns, and nothing here claims otherwise, because neither protocol offers a way
/// to ask. Only moving the camera and looking settles it, and that is the site's call.</para>
///
/// <para><b>Movement emits.</b> It is the second thing in this product that acts on a place rather
/// than observing one, after talkback, and it inherits that feature's three rules for the same
/// reasons: <b>operator</b> not viewer, because the line is between watching a place and changing
/// it; <b>off per camera</b> with no site default, because a site default is a way to arm fourteen
/// motors with one edit; and <b>written to the event log</b> - and there harder than talkback,
/// because a move leaves physical state behind. A voice is over when it ends; a camera stays
/// pointing where it was left, and nothing on the camera says who left it there.</para>
/// </summary>
public static class CameraPtz
{
    /// <summary>Long enough for a slow camera, short enough that fourteen is not a coffee break.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

    /// <summary>
    /// The hard ceiling on one continuous move, whatever a caller asks for.
    ///
    /// <para>Both transports move until they are stopped - ONVIF's <c>ContinuousMove</c> at least
    /// carries a timeout the camera may honour, and Reolink's <c>PtzCtrl</c> carries no duration
    /// at all. Two seconds is a nudge; anything longer is a caller that should be sending several,
    /// so a client that dies between them leaves a camera that has stopped rather than one still
    /// turning.</para>
    /// </summary>
    public static readonly TimeSpan LongestNudge = TimeSpan.FromSeconds(2);

    /// <summary>Fast enough to be visible, slow enough not to whip a dome across a car park.</summary>
    public const double DefaultSpeed = 0.5;

    // One mover per camera. Two clients driving one motor is the same fault as two talkers into
    // one decoder: the camera does not arbitrate, it takes the last thing it was told, and the
    // result is a camera moving in a direction neither of them asked for - and, worse, a stop from
    // one of them landing while the other believes it is still moving.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> Moving = new();

    // ---------------------------------------------------------------- asking

    public static async Task<CameraPtzReport> InspectAsync(
        OpenTrueViewConfig config, CameraConfig cam, CancellationToken ct = default)
    {
        var problems = new List<string>();

        var report = new CameraPtzReport(cam.Id, cam.Name, cam.Host)
        {
            Enabled = config.PtzEnabledFor(cam),
            Power = config.PtzPowerFor(cam),
            Problems = problems
        };

        var pass = cam.Password.Reveal(problems.Add);

        if (pass is null)
        {
            problems.Add("this camera's password could not be read, so nothing below could be asked");
            return report;
        }

        report = await AskOnvifAsync(report, cam, pass, problems, ct);

        // Only where the standard came up empty. ONVIF is preferred where it genuinely answers -
        // it is the interoperable one, and a camera that describes real axes and a bound profile
        // has said everything a mover needs. The vendor API is the fallback for the gap, not a
        // second opinion about cameras that already answered.
        if (report.Via is PtzVia.None)
            report = await AskReolinkAsync(report, cam, pass, problems, ct);

        return report;
    }

    private static async Task<CameraPtzReport> AskOnvifAsync(
        CameraPtzReport report, CameraConfig cam, string pass, List<string> problems, CancellationToken ct)
    {
        OnvifDevice onvif;

        try
        {
            onvif = new OnvifDevice(
                cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            await onvif.ResolveServicesAsync(limit.Token);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add($"could not ask this camera what ONVIF services it has: {ex.Message}");
            return report;
        }

        if (onvif.PtzUrl is null) return report;

        report = report with
        {
            OnvifService = true,

            // The profile a move would actually name. Taken from the record profile because that
            // is the picture somebody is looking at when they decide to move a camera - and it is
            // resolved once, here, so the survey and the nudge cannot come to disagree about which
            // profile they are talking about.
            ProfileToken = cam.Record?.Token ?? cam.View?.Token
        };

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            report = report with { Nodes = await onvif.GetPtzNodesAsync(limit.Token) };
        }
        catch (SoapFaultException fault)
        {
            // A camera that lists the service and faults the question is refusing it, in its own
            // words. Not rounded to "no PTZ": those are different findings with different remedies.
            problems.Add($"it lists an ONVIF PTZ service and refused GetNodes: {fault.Message}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add($"GetNodes: {ex.Message}");
        }

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            var use = await onvif.GetPtzConfigurationUseAsync(limit.Token);
            report = report with { BoundToProfiles = use.Values.DefaultIfEmpty(0).Max() };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add($"GetConfigurations: {ex.Message}");
        }

        if (report.ProfileToken is not { } profile) return report;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            report = report with { Status = await onvif.GetPtzStatusAsync(profile, limit.Token) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add($"GetStatus: {ex.Message}");
        }

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            report = report with { Presets = await onvif.GetPtzPresetsAsync(profile, limit.Token) };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            problems.Add($"GetPresets: {ex.Message}");
        }

        // The conjunction, and all three halves of it are load-bearing: a service to talk to, an
        // axis that moves, and a profile a command can name.
        if (report.Nodes.Any(n => n.PanTilts || n.Zooms) && report.ProfileToken is not null)
            report = report with { Via = PtzVia.Onvif };

        return report;
    }

    private static async Task<CameraPtzReport> AskReolinkAsync(
        CameraPtzReport report, CameraConfig cam, string pass, List<string> problems, CancellationToken ct)
    {
        // Disposed, always. The camera hands out a small fixed number of login slots and holds
        // each for an hour, so a survey that logged in and walked away would lock a site out of
        // its own camera after a couple of dozen runs - which is exactly what happened the first
        // afternoon this was driven for real.
        await using var api = new ReolinkPtz(cam.Host, cam.Username, pass);

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);

            var ability = await api.GetAbilityAsync(limit.Token);

            // A camera that answers the API and reports a fixed head is a clean no, and it is a
            // better no than ONVIF's silence: it was asked and it said so.
            if (ability is null || !ability.Moves) return report;

            var presets = ability.Presets
                ? await api.GetPresetsAsync(limit.Token)
                : [];

            return report with { Via = PtzVia.Reolink, Native = ability, Presets = presets };
        }
        catch (ReolinkLoginException refused)
        {
            // Said out loud, because it is the one failure here that must never be rounded down.
            // "I could not log in" and "this camera does not move" are different findings with
            // different remedies, and silence would report four PTZ domes as fixed - which is what
            // this did on its first real outing, after its own leaked sessions filled the camera.
            problems.Add($"it answers its own API and refused the login: {refused.Message}");
            return report;
        }
        catch (Exception)
        {
            // Everything else stays quiet. Almost every camera on a fleet is not a Reolink, and a
            // line saying so on each of them is a survey nobody reads - the crying-wolf shape this
            // project already rejects for the retention warning and the ONVIF-down note.
            return report;
        }
    }

    // ---------------------------------------------------------------- moving

    /// <summary>Why a move was refused, in the caller's own words. Null means it was not.</summary>
    public sealed record Refusal(string Reason, bool Fatal);

    /// <summary>
    /// Whether this camera may be moved right now, asked before anything is contacted.
    ///
    /// <para>Separated from the move itself so both surfaces give the same answer with different
    /// remedies, the way <see cref="LiveNotice"/> is - and so a client is refused before a single
    /// packet reaches a camera, which is what makes <c>fatal</c> worth having: a client must not
    /// retry a camera that can never move.</para>
    /// </summary>
    public static Refusal? RefuseMove(OpenTrueViewConfig config, CameraConfig cam, bool atAConsole)
    {
        if (!config.PtzEnabledFor(cam))
            return new Refusal(
                "Moving this camera is not switched on. It is off by default and per camera: " +
                (atAConsole
                    ? $"'config set {cam.Id} ptzControl true', on a camera that actually moves."
                    : "tick Move this camera on its card on the Settings page."),
                Fatal: true);

        if (Moving.ContainsKey(cam.Id))
            return new Refusal("Somebody else is already moving this camera.", Fatal: false);

        return null;
    }

    /// <summary>
    /// One bounded nudge: start moving, wait, stop. <b>The stop is the feature.</b>
    ///
    /// <para>Both transports move until something ends it, so the failure that matters here is not
    /// a move that does not happen - it is a move that does not <i>stop</i>. A camera left panning
    /// drives into its own limit and stays there, pointing somewhere nobody chose, and on a
    /// security camera that is footage of the wrong place for as long as it takes somebody to
    /// notice. Worse, nothing about it looks like a fault: the recorder goes on recording, every
    /// tile is live, and the picture is simply of somewhere else.</para>
    ///
    /// <para>So the stop is defended three ways, and the layering is deliberate. ONVIF's
    /// <c>Timeout</c> is the camera's own dead-man switch, sent and never trusted, because a
    /// camera accepting a value and ignoring it is this fleet's most reproducible behaviour - and
    /// Reolink's API offers no such field at all, so on four of these cameras it is the only
    /// backstop that exists. The wait is bounded by <see cref="LongestNudge"/> whatever the caller
    /// asked for. And the stop is issued from a <c>finally</c> on
    /// <see cref="CancellationToken.None"/>, so a cancelled request, a dropped socket or an
    /// exception mid-move still stops the camera - which a stop on the caller's own token would
    /// not, precisely when it matters most.</para>
    /// </summary>
    /// <param name="speed">
    /// A raw velocity, 0 to 1, sent to the camera <b>exactly as given</b>. The escape hatch and the
    /// instrument rather than the control: it is the only way to measure where a motor stops
    /// responding, which is how this fleet's pan deadband was found in the first place, and
    /// compensating it would have hidden that finding.
    /// </param>
    /// <param name="power">
    /// How hard to push, 1 to 10 - the vocabulary the setting, the pages and the API all speak.
    /// Spent across speed and duration according to what the answering transport is known to
    /// honour, so a low power is a smaller move rather than an ignored one.
    /// </param>
    /// <remarks>
    /// The precedence is stated once and it is here: an explicit <paramref name="speed"/> wins, an
    /// explicit <paramref name="power"/> is next, and with neither this camera's stored
    /// <c>ptzPower</c> decides - which is what an ordinary move should be, and what makes one
    /// setting reach the wall, the phone and the console without any of them repeating it.
    /// </remarks>
    public static async Task<PtzMoveResult> NudgeAsync(
        OpenTrueViewConfig config, CameraConfig cam, PtzDirection direction,
        double? speed, int? power, TimeSpan hold, Actor by, CancellationToken ct = default)
    {
        if (RefuseMove(config, cam, atAConsole: true) is { } refusal)
            throw new InvalidOperationException(refusal.Reason);

        var pass = cam.Password.Reveal(_ => { })
            ?? throw new InvalidOperationException("This camera's password could not be read.");

        // Clamped rather than refused. A caller asking for eight seconds is asking for something
        // this will not do, and refusing outright would leave them with no move at all when the
        // safe version of what they wanted is right there.
        if (hold > LongestNudge) hold = LongestNudge;
        if (hold <= TimeSpan.Zero) hold = TimeSpan.FromMilliseconds(300);

        // Which transport this camera takes, asked cheaply. Deliberately NOT a full InspectAsync:
        // that opens a vendor session of its own, and a move that inspected and then moved would
        // log in TWICE per nudge. Reolink hands out few sessions and rate-limits rapid logins, so
        // two per press is what turns a minute of driving a camera into a camera that refuses to
        // talk to anybody - measured, on cam-32, the first afternoon this was used for real.
        var report = await TransportOnlyAsync(cam, pass, ct);

        if (report.Via is PtzVia.None)
            throw new InvalidOperationException(
                "Nothing here can move this camera: its ONVIF lists no PTZ service with an axis " +
                "and a profile, and it does not answer a vendor API this understands.");

        // How hard to push, decided only now - because how a power spends itself depends on the
        // transport, and the transport is not known until the line above. On this fleet's Reolinks
        // a slow pan is accepted and silently does nothing, so a low power buys a shorter move at a
        // speed the motor acts on rather than a long move at a speed it ignores. See PtzPower.
        var effort = speed is { } raw
            ? PtzPower.Verbatim(raw, hold)
            : PtzPower.Resolve(power ?? config.PtzPowerFor(cam), report.Via, direction, hold);

        var started = DateTimeOffset.UtcNow;

        if (!Moving.TryAdd(cam.Id, 0))
            throw new InvalidOperationException("Somebody else is already moving this camera.");

        try
        {
            if (report.Via is PtzVia.Onvif)
                await OnvifNudgeAsync(cam, pass, report, direction, effort.Speed, effort.Hold, ct);
            else
                await ReolinkNudgeAsync(cam, pass, direction, effort.Speed, effort.Hold, ct);
        }
        finally { Moving.TryRemove(cam.Id, out _); }

        var took = DateTimeOffset.UtcNow - started;

        // Written when the move has ended and only when one actually started, which is the rule
        // the talkback entry follows - an entry written up front records an intention, and a
        // camera that refused the command would leave a line saying it had been moved.
        //
        // It records what was SENT rather than what was asked for. A power of 1 that went out as
        // 0.5 for a fifth of the hold is a camera that moved the way 0.5 moves it, and "why is this
        // camera looking at the wrong thing" is answered by the second number and not the first.
        SiteEvents.CameraMoved(by, cam, direction, effort, report.Via);

        return new PtzMoveResult(effort, took, report.Via);
    }

    /// <summary>
    /// Which transport a camera takes, and nothing else.
    ///
    /// <para>Split out of <see cref=InspectAsync/> because the survey opens a vendor session to
    /// read abilities and presets, and a mover does not need either - it needs to know whom to
    /// talk to. ONVIF costs no session at all; the Reolink answer is inferred from ONVIF having
    /// none, and confirmed by the move itself, which is the call that was going to happen anyway.
    /// One login per press instead of two.</para>
    /// </summary>
    private static async Task<CameraPtzReport> TransportOnlyAsync(
        CameraConfig cam, string pass, CancellationToken ct)
    {
        var report = new CameraPtzReport(cam.Id, cam.Name, cam.Host);

        try
        {
            var onvif = new OnvifDevice(
                cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);
            await onvif.ResolveServicesAsync(limit.Token);

            if (onvif.PtzUrl is not null)
            {
                var nodes = await onvif.GetPtzNodesAsync(limit.Token);
                var profile = cam.Record?.Token ?? cam.View?.Token;

                if (profile is not null && nodes.Any(n => n.PanTilts || n.Zooms))
                    return report with { Via = PtzVia.Onvif, OnvifService = true,
                                         Nodes = nodes, ProfileToken = profile };
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { }

        // No usable ONVIF PTZ. On this fleet that is the shape of a camera whose motor lives
        // behind its own API, so the move is attempted there - and a camera that has neither says
        // so by refusing, which is a better answer than a second session spent asking.
        return report with { Via = PtzVia.Reolink };
    }

    private static async Task OnvifNudgeAsync(
        CameraConfig cam, string pass, CameraPtzReport report,
        PtzDirection direction, double speed, TimeSpan hold, CancellationToken ct)
    {
        var profile = report.ProfileToken
            ?? throw new InvalidOperationException("This camera has no profile a move could name.");

        var (pan, tilt, zoom) = Velocity(direction, speed);

        var onvif = new OnvifDevice(
            cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

        var moved = false;

        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(Patience);
                await onvif.ResolveServicesAsync(limit.Token);

                if (onvif.PtzUrl is null)
                    throw new InvalidOperationException("This camera lists no PTZ service, so it cannot be moved.");

                // The camera's own timeout is asked for generously rather than tightly: it is a
                // backstop for the case where our stop never arrives, and a value shorter than the
                // hold would cut the move short on firmware that DOES honour it.
                await onvif.PtzContinuousMoveAsync(
                    profile, pan, tilt, zoom, hold + TimeSpan.FromSeconds(2), limit.Token);

                moved = true;
            }

            await Task.Delay(hold, ct);
        }
        finally
        {
            if (moved) await StopOrShoutAsync(cam, () => onvif.PtzStopAsync(profile, CancellationToken.None));
        }
    }

    private static async Task ReolinkNudgeAsync(
        CameraConfig cam, string pass, PtzDirection direction, double speed, TimeSpan hold,
        CancellationToken ct)
    {
        await using var api = new ReolinkPtz(cam.Host, cam.Username, pass);
        var moved = false;

        try
        {
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
            {
                limit.CancelAfter(Patience);
                await api.MoveAsync(direction, speed, limit.Token);
                moved = true;
            }

            await Task.Delay(hold, ct);
        }
        finally
        {
            if (moved) await StopOrShoutAsync(cam, () => api.StopAsync(CancellationToken.None));
        }
    }

    /// <summary>
    /// Stops, and makes a noise if it cannot.
    ///
    /// <para>A move that started and did not stop is the one outcome here worth waking somebody
    /// for, and it is silent by nature - the camera goes on turning and every other signal on the
    /// site stays green. So it is never swallowed.</para>
    /// </summary>
    private static async Task StopOrShoutAsync(CameraConfig cam, Func<Task> stop)
    {
        try { await stop(); }
        catch (Exception ex)
        {
            Console.Error.WriteLine(
                $"  ! {cam.Id} ({cam.Name}) was moving and the stop failed: {ex.Message}\n" +
                $"    It may still be turning. Stop it from the camera's own app or power-cycle it.");
            throw;
        }
    }

    /// <summary>
    /// Sends a camera back to one of its own saved positions.
    ///
    /// <para><b>This is the only way back, and driving one proved it.</b> A timed nudge is not
    /// reversible by an equal timed nudge in the opposite direction: moving cam-32 left for a
    /// second and then right for a second landed 23.0 dB from where it started, against a 34.6 dB
    /// noise floor for two frames of a still scene. Recalling a preset twice landed at 16.326 and
    /// 16.321 dB - the same place to three decimals. <b>Presets are repeatable and nudges are
    /// not</b>, so anything that needs a camera to end up somewhere definite names a preset.</para>
    ///
    /// <para>It moves and it emits, so it takes the same switch, the same role and the same log
    /// entry as a nudge - and it needs no stop machinery at all, because a camera driving itself
    /// to a stored position stops when it arrives. That is the whole reason it is safe in a way a
    /// continuous move is not.</para>
    ///
    /// <para><b>The presets are the camera's own and nothing here stores one.</b> Reading them and
    /// recalling them is using what the site already set up; keeping our own copy would be a second
    /// source of truth about where a camera should point, which is the fault this project has paid
    /// to remove twice.</para>
    /// </summary>
    public static async Task GotoPresetAsync(
        OpenTrueViewConfig config, CameraConfig cam, string preset, Actor by, CancellationToken ct = default)
    {
        if (RefuseMove(config, cam, atAConsole: true) is { } refusal)
            throw new InvalidOperationException(refusal.Reason);

        var pass = cam.Password.Reveal(_ => { })
            ?? throw new InvalidOperationException("This camera's password could not be read.");

        var report = await TransportOnlyAsync(cam, pass, ct);

        if (!Moving.TryAdd(cam.Id, 0))
            throw new InvalidOperationException("Somebody else is already moving this camera.");

        PtzPreset match;

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
            limit.CancelAfter(Patience);

            if (report.Via is PtzVia.Onvif)
            {
                var onvif = new OnvifDevice(
                    cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

                await onvif.ResolveServicesAsync(limit.Token);

                var profile = report.ProfileToken
                    ?? throw new InvalidOperationException("No profile a move could name.");

                match = Match(await onvif.GetPtzPresetsAsync(profile, limit.Token), preset);
                await onvif.PtzGotoPresetAsync(profile, match.Token, limit.Token);
            }
            else
            {
                // ONE session for both halves. Listing the presets and recalling one are two calls
                // on the same login, not two logins - see TransportOnlyAsync for what the second
                // one costs on a camera that rate-limits them.
                await using var api = new ReolinkPtz(cam.Host, cam.Username, pass);

                match = Match(await api.GetPresetsAsync(limit.Token), preset);
                await api.GotoPresetAsync(match.Token, limit.Token);
            }
        }
        finally { Moving.TryRemove(cam.Id, out _); }

        SiteEvents.CameraSentToPreset(by, cam, match, report.Via);
    }

    /// <summary>
    /// Finds a preset by its token or by its name, because a caller who saw "pos2" in the survey
    /// should be able to type either and the token is a bare number on this fleet.
    /// </summary>
    private static PtzPreset Match(IReadOnlyList<PtzPreset> presets, string wanted) =>
        presets.FirstOrDefault(p =>
            p.Token.Equals(wanted, StringComparison.OrdinalIgnoreCase) ||
            p.Name.Equals(wanted, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidOperationException(
            presets.Count == 0
                ? "This camera has no saved positions to go back to."
                : $"No preset '{wanted}'. It has: " +
                  string.Join(", ", presets.Select(p => $"{p.Token} ({p.Name})")));

    internal static (double Pan, double Tilt, double Zoom) Velocity(PtzDirection direction, double speed) =>
        direction switch
        {
            PtzDirection.Left  => (-speed, 0d, 0d),
            PtzDirection.Right => (speed, 0d, 0d),
            PtzDirection.Up    => (0d, speed, 0d),
            PtzDirection.Down  => (0d, -speed, 0d),
            PtzDirection.In    => (0d, 0d, speed),
            PtzDirection.Out   => (0d, 0d, -speed),
            _ => throw new ArgumentOutOfRangeException(nameof(direction))
        };
}

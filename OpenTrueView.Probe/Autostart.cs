using System.Diagnostics;
using System.Text;
using System.Xml.Linq;

namespace OpenTrueView.Probe;

/// <summary>What this host is set up to do about the recorder after a restart.</summary>
public sealed record AutostartReport
{
    /// <summary>windows-task | systemd | none.</summary>
    public string Manager { get; init; } = "none";

    /// <summary>There is an entry.</summary>
    public bool Installed { get; init; }

    /// <summary>
    /// There is something here and this account cannot read it, which is <b>not</b> the same as
    /// there being nothing.
    ///
    /// <para>A task created from an elevated console with a SYSTEM principal gets a security
    /// descriptor an ordinary token cannot query, so <c>schtasks /query</c> answers
    /// <i>Access is denied</i> - and the first version of this read that as "not installed" and
    /// cheerfully reported <b>after a reboot: NO</b> about an entry that was armed and working.
    /// A refusal is not an absence. The same rule <see cref="HostFirewall"/> follows about never
    /// claiming a port is open, in the other direction.</para>
    ///
    /// <para>It bites unevenly, which is what makes it confusing: an entry first created without
    /// elevation and later overwritten with <c>/f</c> keeps its original, readable descriptor, so
    /// one of two identical-looking entries can be readable and the other not.</para>
    /// </summary>
    public bool Unreadable { get; init; }

    /// <summary>There is an entry <b>and</b> it is switched on. A disabled task is not autostart.</summary>
    public bool Armed { get; init; }

    /// <summary>
    /// It fires <b>at start-up</b> rather than waiting for somebody to log on - which on Windows
    /// means it runs as SYSTEM, before any user profile exists.
    ///
    /// <para>Its own field rather than something read back out of <see cref="Trigger"/>, which is
    /// prose meant for a person and says "when MPMS-CAM\Camera logs on" - a judgement that matched
    /// on that string would be a judgement that changes when somebody improves the wording.</para>
    /// </summary>
    public bool AtBoot { get; init; }

    /// <summary>The account it would run as, as the manager spells it.</summary>
    public string? RunsAs { get; init; }

    /// <summary>"at start-up", or "when {account} logs on".</summary>
    public string? Trigger { get; init; }

    /// <summary>What it would run - the whole command line, so a stale one is visible.</summary>
    public string? Command { get; init; }

    /// <summary>
    /// The config <b>this entry</b> would resolve when it runs, worked out from its own
    /// executable rather than from wherever the process reading it happens to live.
    ///
    /// <para>Those are different answers and the difference is invisible on a normal install,
    /// which is what makes it worth being careful about: a report driven from a scratch site
    /// showed the entry using the scratch config, when the entry points at another directory
    /// entirely and would resolve the installed path. A field that is right except when somebody
    /// is testing is a field that is wrong exactly when it is being looked at hardest.</para>
    /// </summary>
    public string? Config { get; init; }

    /// <summary>True about the entry, worth saying, and not a fault.</summary>
    public List<string> Notes { get; init; } = [];

    /// <summary>Reasons this entry will not do what somebody thinks it does.</summary>
    public List<string> Faults { get; init; } = [];
}

/// <summary>
/// Bringing the recorder back after the machine restarts.
///
/// <para>Until this existed the recorder was a process somebody started. There is a panel to
/// start and stop it and a heartbeat that says whether it is running, and none of that survives a
/// reboot - so the last thing between this site and a system that records the property without
/// anybody remembering to start it was a power cut at four in the morning.</para>
///
/// <para><b>It installs on Windows and reports on Linux, and the asymmetry is deliberate.</b> A
/// scheduled task is something this process can create, read back and remove, all of which has
/// been exercised on this host. A systemd unit needs root and needs a file copied into
/// <c>/etc/systemd/system</c>, and the only Linux here is a WSL distro that does not run systemd
/// at all - so an installer for it could be written and could not be tried, which is exactly how
/// <c>deploy/systemd/</c> came to hold four units nobody has ever loaded. Off Windows this says
/// what is there and hands over the commands, the shape <see cref="HostFirewall"/> settled on for
/// the same reason: it never claims something is running that it has not read.</para>
///
/// <para><b>The sharp edge is the account, not the trigger.</b> See
/// <see cref="AccountBoundCameras"/>. A start-up entry runs as SYSTEM, every camera password on
/// this fleet is user-scoped DPAPI, and SYSTEM cannot open one - so the install refuses rather
/// than producing a recorder that starts every morning and records nothing.</para>
/// </summary>
public static class Autostart
{
    /// <summary>
    /// What the entry is called, in both dialects. Fixed, because a tool that cannot find the
    /// entry it installed last time is a tool that installs a second one.
    /// </summary>
    public const string TaskName = "OpenTrueView recorder";

    public const string UnitName = "opentrueview-recorder.service";

    /// <summary>
    /// The two things that can be arranged to start by themselves.
    ///
    /// <para>Two entries rather than one, and separate on purpose: they answer different
    /// questions and a site may reasonably want one without the other. The recorder is what makes
    /// the property recorded at four in the morning; the web app is for a person, and a person
    /// can start it. Folding them into one switch would mean a site that wanted the recording
    /// guarantee had to accept an HTTP server starting with it.</para>
    /// </summary>
    public sealed record Role(string Key, string TaskName, string UnitName, string Exe, string Arguments, string What)
    {
        public static readonly Role Recorder = new(
            "recorder", "OpenTrueView recorder", "opentrueview-recorder.service",
            "OpenTrueView.Probe", "run",
            "watches every camera for motion and writes the clips");

        public static readonly Role Web = new(
            "web", "OpenTrueView web", "opentrueview-web.service",
            "OpenTrueView.Web", "",
            "serves the wall, the archive and the settings pages");

        /// <summary>
        /// The same role with a different command line - how a binding is carried into the entry.
        /// A record copy rather than a mutable field, so the constants above stay the defaults
        /// and nothing can change what an unconfigured install arms.
        /// </summary>
        public Role WithArguments(string arguments) => this with { Arguments = arguments };

        public static readonly Role[] All = [Recorder, Web];

        /// <summary>The executable, beside whatever is asking - the layout every install uses.</summary>
        public string? Path()
        {
            var name = OperatingSystem.IsWindows() ? $"{Exe}.exe" : Exe;
            var candidate = System.IO.Path.Combine(AppContext.BaseDirectory, name);

            return File.Exists(candidate) ? candidate : null;
        }
    }

    // ------------------------------------------------------------------ which manager

    /// <summary>
    /// Which init this host has, read from the filesystem rather than by running anything - the
    /// rule <see cref="HostFirewall.Tool"/> arrived at, for the same reason: <c>systemctl</c>
    /// lives in a directory a service user's PATH omits, so a check built on "does it run" would
    /// answer "no systemd" on a host that is entirely run by it.
    /// </summary>
    public static string Manager()
    {
        if (OperatingSystem.IsWindows()) return "windows-task";

        // The test systemd's own documentation gives: this directory exists if and only if
        // systemd is the running init. Its absence in a WSL distro is not a mistake, it is the
        // answer - and it is why nothing here tries to install a unit.
        return Directory.Exists("/run/systemd/system") ? "systemd" : "none";
    }

    // ------------------------------------------------------------------ the account question

    /// <summary>
    /// The cameras whose password only opens for the account that saved it.
    ///
    /// <para><b>This is the whole of what makes autostart harder than a checkbox.</b> An entry
    /// triggered at start-up runs before anybody logs in, which on Windows means it runs as
    /// SYSTEM - and a <c>dpapi-user</c> secret is wrapped to one user's own master key, which
    /// SYSTEM does not have. On this fleet that is <b>all fourteen cameras</b>, including the four
    /// Reolinks whose password is empty and was encrypted anyway.</para>
    ///
    /// <para>What that failure looks like is why it is a refusal rather than a warning. The task
    /// is created, it runs at boot, the recorder starts, <c>BuildPlans</c> skips every camera with
    /// <c>password unreadable</c>, and <c>run</c> exits saying <i>"Nothing left to record"</i> -
    /// into a scheduled task's standard error, which is nowhere. No heartbeat is written, so the
    /// light in the menu bar stays grey, which is indistinguishable from nobody having installed
    /// anything at all. Somebody reboots the NVR, sees the grey light they saw before, and has no
    /// reason to think an install failed.</para>
    ///
    /// <para>Both remedies exist already and neither is this code's to choose:
    /// <c>config passwd &lt;camera&gt; --machine</c> re-encodes to a scope any account on this
    /// host can read, which is precisely what <c>dpapi-machine</c> was built for; or the entry
    /// runs at log on as the account that saved them, which keeps the narrower scope and costs a
    /// logon.</para>
    ///
    /// <para>Enabled cameras only. A disabled camera is not recorded whoever runs the recorder,
    /// so counting it here would be an objection to an install on the grounds of a camera nobody
    /// is using.</para>
    /// </summary>
    /// <summary>
    /// The web app's secrets that a service running as SYSTEM could not read.
    ///
    /// <para>Named by file rather than counted, because the remedy differs: the account store is
    /// rewritten by anything that changes an account, and the certificate by <c>cert --new</c> -
    /// which also changes its fingerprint, so it is worth knowing which one is in the way.</para>
    ///
    /// <para>A file that does not exist is not a problem. There is nothing to read.</para>
    /// </summary>
    /// <summary>
    /// Re-applies the hardened ACL to the web app's two secrets, which as of 2026-08-22 includes
    /// SYSTEM - so a service started before anybody logs in can read them.
    ///
    /// <para><b>Explicit, never a side effect of installing.</b> Widening an ACL on an account
    /// store is the sort of thing that should appear in a command somebody typed, not in the
    /// small print of something else. It is logged for the same reason.</para>
    ///
    /// <para>It grants nothing SYSTEM could not already take. SYSTEM holds SeBackupPrivilege and
    /// can take ownership of any file on the machine; what this ACL keeps out is other ordinary
    /// accounts, and that does not change. Returns the files it rewrote.</para>
    /// </summary>
    public static List<string> GrantSystem()
    {
        var done = new List<string>();

        foreach (var path in new[] { Users.ResolvePath(), WebCertificate.ResolvePath() })
        {
            if (!File.Exists(path)) continue;
            if (SecureFile.ReadableBySystem(path) == true) continue;

            if (SecureFile.Harden(path)) done.Add(path);
        }

        return done;
    }

    public static List<string> WebSecretsSystemCannotRead()
    {
        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath())!;

        return new[] { Users.ResolvePath(), WebCertificate.ResolvePath() }
            .Where(p => SecureFile.ReadableBySystem(p) == false)
            .Select(p => p.StartsWith(beside, StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(p)
                : p)
            .ToList();
    }

    public static List<string> AccountBoundCameras(OpenTrueViewConfig config) =>
        config.Cameras
            .Where(c => c.Enabled && c.Password.Enc == "dpapi-user")
            .Select(c => c.Id)
            .ToList();

    // --------------------------------------------- the same question, asked when a password moves

    /// <summary>How far the account asking can see whether a start-up entry is armed on this host.</summary>
    public enum BootEntry
    {
        /// <summary>Nothing brings the recorder back at boot - no entry, or one that waits for a logon.</summary>
        No,

        /// <summary>There is one, it is switched on, and it fires at start-up as SYSTEM.</summary>
        Yes,

        /// <summary>
        /// There is an entry and this account cannot read it, which is <b>not</b> the same as
        /// <see cref="No"/>. See <see cref="AutostartReport.Unreadable"/> - on this host that is
        /// the ordinary state of an ordinary console, not a fault.
        /// </summary>
        CannotTell
    }

    public static BootEntry BootEntryOf(AutostartReport report) =>
        report.Unreadable ? BootEntry.CannotTell
        : report is { Armed: true, AtBoot: true } ? BootEntry.Yes
        : BootEntry.No;

    /// <summary>
    /// What <see cref="BootEntryHere"/> answers, when something has to decide for it.
    ///
    /// <para>Only the self-test sets this, and it sets it back. It exists because the check worth
    /// having about the warning below is that it is still <b>reached</b> from the paths that write
    /// a password - and a check that reads this host's real Task Scheduler answers one way on a
    /// machine with a boot entry and another on a machine without one, which is a check that
    /// passes or fails for reasons that have nothing to do with the code.</para>
    /// </summary>
    internal static BootEntry? PretendBootEntry;

    /// <summary>
    /// The recorder's own entry, read now. One <c>schtasks</c> call, which is affordable on a path
    /// that has just probed a camera over the network or prompted for a password.
    /// </summary>
    public static BootEntry BootEntryHere()
    {
        if (PretendBootEntry is { } pretend) return pretend;

        try { return BootEntryOf(Report(Role.Recorder)); }
        catch { return BootEntry.CannotTell; }
    }

    /// <summary>
    /// A camera whose password has just been written user-scoped, on a site whose recorder starts
    /// at boot as SYSTEM - which cannot open one.
    ///
    /// <para><b>This is a hole in a guard rather than a missing guard, and the shape is worth
    /// keeping.</b> <see cref="Blockers"/> refuses to arm a start-up entry over cameras SYSTEM
    /// cannot read, and it asks that of the fleet that exists <i>at the moment somebody
    /// installs</i>. Arm it on a site with no cameras yet - which is precisely what a first
    /// install is - and there is nothing to refuse over, so the entry is created honestly and
    /// correctly. Every camera added afterwards defaults to a user-scoped password the entry
    /// cannot use, and nothing anywhere says so: the recorder comes up, skips that camera, and
    /// reports the rest as armed. A working-looking site with one camera that never records.</para>
    ///
    /// <para>So the question is asked again at the only other moment its answer can change: when
    /// a password is written. Same inversion as <c>Auth.UnreachableLoginAssets</c> and
    /// <c>Auth.UndecidedEndpoints</c> - when correctness depends on somebody remembering to
    /// re-run a check, run it at the point of change instead.</para>
    ///
    /// <para><b>Why "cannot tell" is neither silence nor the full warning.</b> A task created from
    /// an elevated console cannot be queried by an ordinary one, and that is the state this host
    /// is in - so the console where somebody types <c>config add</c> usually cannot see the entry
    /// it is about to undermine. Warning anyway, on every add, for ever, is the crying-wolf
    /// direction this project already rejects for the retention warning. What settles it without
    /// Task Scheduler is <b>the rest of the fleet</b>: a site holding other camera passwords at
    /// machine scope has made that choice deliberately, and the only reason to make it is an
    /// entry that runs as SYSTEM.</para>
    ///
    /// <para>An empty password stored in the clear and a vault variable both open for SYSTEM, so
    /// only <c>dpapi-user</c> is ever a problem - which is also why a fleet of Reolinks carries no
    /// signal either way and the inference above is a fallback rather than the answer.</para>
    /// </summary>
    /// <param name="userScoped">The cameras just written whose password is bound to one account.</param>
    /// <param name="otherEnc">How every <i>other</i> enabled camera is held, to infer from.</param>
    /// <param name="boot">What the asking account can see of the recorder's start-up entry.</param>
    /// <param name="atAConsole">
    /// Only the remedy changes, never the judgement - the same split <see cref="Blockers"/> makes,
    /// and for the same reason.
    /// </param>
    public static string? PasswordScopeWarning(
        IReadOnlyList<string> userScoped,
        IReadOnlyList<string> otherEnc,
        BootEntry boot,
        bool atAConsole = true)
    {
        if (userScoped.Count == 0) return null;

        var certain = boot == BootEntry.Yes;
        var inferred = boot == BootEntry.CannotTell && otherEnc.Any(e => e == "dpapi-machine");

        if (!certain && !inferred) return null;

        var one = userScoped.Count == 1;

        var opening = certain
            ? "The recorder here starts at boot, so it runs as SYSTEM."
            : "This site holds its other camera passwords at machine scope, which is only ever " +
              "done for a recorder that starts at boot as SYSTEM, and this console cannot read " +
              "the entry to be certain either way.";

        // 'all' rather than a list of commands, because the one time this fires with several
        // cameras in it is a subnet add, and a site that has just added a subnet is a site whose
        // whole fleet wants the same answer. --rescope leaves alone anything it should.
        var command = one
            ? $"    config passwd {userScoped[0]} --rescope machine --apply"
            : "    config passwd all --rescope machine --apply";

        var remedy = atAConsole
            ? "Move them without retyping anything:\n\n" +
              command + "\n\n" +
              "That is a real widening - a machine-scoped secret opens for anything running on " +
              "this host - and it is the trade the boot entry already cost every other camera here."
            : "Re-enter each of them with \"service account\" ticked. That is a real widening - a " +
              "machine-scoped secret opens for anything running on this host - and it is the " +
              "trade the boot entry already cost every other camera here.";

        return
            $"{opening} These were just stored so that only the account that saved them can open " +
            "them, and SYSTEM is not that account:\n\n" +
            $"{Listed(userScoped)}\n\n" +
            (one
                ? "After the next restart the recorder would skip this one camera and go on " +
                  "reporting the others as armed - a site that looks like it is working, with a " +
                  "camera that never records."
                : "After the next restart the recorder would skip every one of them. If that is " +
                  "the whole fleet it writes no heartbeat at all, and the light stays grey exactly " +
                  "as if nothing had been installed.") + "\n\n" +
            remedy;
    }

    /// <summary>
    /// The <c>enc</c> of every enabled camera except the ones just written, for
    /// <see cref="PasswordScopeWarning"/> to infer from.
    /// </summary>
    public static List<string> OtherScopes(OpenTrueViewConfig config, IReadOnlyList<string> exceptIds) =>
        config.Cameras
            .Where(c => c.Enabled && !exceptIds.Contains(c.Id, StringComparer.OrdinalIgnoreCase))
            .Select(c => c.Password.Enc)
            .ToList();

    /// <summary>Of the cameras just written, the ones a start-up entry could not open.</summary>
    public static List<string> UserScopedAmong(OpenTrueViewConfig config, IReadOnlyList<string> ids) =>
        config.Cameras
            .Where(c => c.Enabled
                        && ids.Contains(c.Id, StringComparer.OrdinalIgnoreCase)
                        && c.Password.Enc == "dpapi-user")
            .Select(c => c.Id)
            .ToList();
    /// <summary>
    /// Everything that would make an install a lie, in the order somebody should read them.
    ///
    /// <para>Separated from the installing so the self-test can drive it: both of these are
    /// judgements about a fleet and a path, and neither needs Task Scheduler to decide.</para>
    /// </summary>
    /// <param name="accountBound">Cameras whose password is bound to one account.</param>
    /// <param name="atLogon">The entry would run as the current account rather than as SYSTEM.</param>
    /// <param name="configInForce">The config this command is looking at.</param>
    /// <param name="configTheEntryWouldUse">The config the entry would resolve at boot.</param>
    /// <param name="atAConsole">
    /// Whether the reader is at a console. <b>Only the remedy changes</b>, never the judgement:
    /// telling somebody looking at a web page to run <c>config passwd --machine</c> is the same
    /// fault as handing out <c>w32tm</c> on a host that has never heard of it, or spelling a
    /// command <c>OpenTrueView.Probe.exe</c> on Linux - advice that cannot be followed, printed at the
    /// exact moment somebody is stuck. Both surfaces have the remedy; they spell it differently,
    /// the way <see cref="HostFirewall.AllowCommand"/> spells one rule in four dialects.
    /// </param>
    public static List<string> Blockers(
        IReadOnlyList<string> accountBound,
        bool atLogon,
        string configInForce,
        string configTheEntryWouldUse,
        bool atAConsole = true,
        Role? role = null,
        IReadOnlyList<string>? unreadableBySystem = null,
        bool? ffmpegForAService = null,
        IReadOnlyList<string>? pixelOnlyCameras = null,
        bool fleetIsEmpty = false)
    {
        var blockers = new List<string>();

        // The third thing the move to SYSTEM cost, after the camera passwords and users.json -
        // and the only one that was found by the property going unrecorded rather than by asking
        // in advance. This check is that question asked in advance.
        //
        // Deliberately shaped exactly like the password one above, because the failure is the same
        // failure: the task gets created, it runs at every boot, the recorder starts and arms
        // every camera, and the ones that depend on pixel detection quietly never cut a clip. An
        // install that is indistinguishable from a working one is why this is a refusal and not a
        // note.
        //
        // Only for a start-up entry: at log on it runs as the account whose PATH this was checked
        // against, so there is nothing to warn about. Only when it would actually bite: a fleet
        // with no pixel-only camera loses thumbnails and keeps its footage, and refusing to
        // install over that would be crying wolf. And never on a null, which means the machine
        // PATH could not be read - unsure is not a reason to refuse.
        if (!atLogon
            && (role ?? Role.Recorder) == Role.Recorder
            && ffmpegForAService == false
            && pixelOnlyCameras is { Count: > 0 })
            blockers.Add(
                "FFmpeg is not where an account other than yours would find it, and a start-up " +
                "entry runs as SYSTEM, which gets none of your environment:\n\n" +
                $"{Listed(pixelOnlyCameras)}\n\n" +
                "Those cameras have pixel detection as their only trigger, so every one of their " +
                "detectors would fail to start and they would cut no clips at all - while the " +
                "recorder went on reporting them as armed. The web app loses its thumbnails and " +
                "review frames the same way.\n\n" +
                (atAConsole
                    ? "Put FFmpeg somewhere every account can reach - copy it out of any user " +
                      "profile rather than pointing the machine PATH into one, because a service " +
                      "that depends on a user's AppData breaks when that profile is touched. Then " +
                      "check it with:\n\n" +
                      "    config check\n\n" +
                      "or install it to run at log on instead, which uses your own PATH."
                    : "Have somebody at the console put FFmpeg on the machine PATH, or choose " +
                      "\"When I log on\" instead, which uses that account's own PATH."));

        // The web app's version of the same question. It does not read camera passwords, so the
        // check above says nothing about it - what it reads is the account store and the
        // certificate's private key, and those are hardened to their owner plus Administrators.
        // SYSTEM is neither, so a start-up entry would come up unable to read its own accounts and
        // conclude the site has none: it would offer to create a first administrator on a site
        // that already has one. Nothing about that looks broken, which is why it is a refusal.
        if (!atLogon && role == Role.Web && unreadableBySystem is { Count: > 0 })
            blockers.Add(
                "A start-up entry runs as SYSTEM, and these are protected in a way SYSTEM cannot " +
                "read:\n\n" +
                string.Join("\n", unreadableBySystem.Select(f => "    " + f)) + "\n\n" +
                "The web app would start, bind its port, find no accounts it could read, and offer " +
                "to create a first administrator on a site that already has one.\n\n" +
                (atAConsole
                    ? "Let SYSTEM read them, which is not a weakening - SYSTEM can read any file " +
                      "on this machine anyway:\n\n" +
                      "    autostart --grant-system\n\n" +
                      "  Or install it to run at log on instead, which needs none of that."
                    : "Choose \"When I log on\" instead, or have somebody re-harden those files at " +
                      "the console."));

        // First, because it is the one that produces a working-looking install of nothing.
        if (!atLogon && (role ?? Role.Recorder) == Role.Recorder && accountBound.Count > 0)
            blockers.Add(
                $"{accountBound.Count} camera(s) hold a password that only opens for the account " +
                "that saved it, and a start-up entry runs as SYSTEM before anybody logs in:\n\n" +
                $"{Listed(accountBound)}\n\n" +
                "The recorder would start every morning, skip all of them and exit - writing no " +
                "heartbeat, so the light would stay grey exactly as if nothing had been installed.\n\n" +
                (atAConsole
                    ? "Either re-encode them to a scope any account on this host can read:\n\n" +
                      "    config passwd <camera> --machine        (once per camera)\n\n" +
                      "or have it run when that account logs on instead, which keeps the narrower " +
                      "scope and costs a logon:\n\n" +
                      "    autostart --install --at-logon"
                    // The control is named as the Settings page names it. A remedy that sends
                    // somebody looking for a tick-box called something else is the same fault as
                    // a command they cannot run.
                    : "Either re-enter each of those passwords above with \"service account\" " +
                      "ticked - which is a real trade rather than a formality, because a " +
                      "machine-scoped secret opens for anything running here. Or choose " +
                      "\"When I log on\" instead, which keeps the narrower scope and costs a " +
                      "logon."));

        // The one state in which the refusal above cannot fire - and a first install is exactly
        // that state, which is how an installer would arm an entry over a precondition nobody has
        // created yet. Every camera added afterwards takes a user-scoped password by default, the
        // entry silently cannot open it, and the check that exists to catch that has already run
        // and passed. Adding the cameras first is not an inconvenience: it is what makes the
        // refusal above able to do its job at all.
        //
        // At log on there is nothing to be wrong about, because the account that will read those
        // secrets is the account that will write them.
        if (!atLogon && (role ?? Role.Recorder) == Role.Recorder && fleetIsEmpty)
            blockers.Add(
                "There are no cameras configured yet, so there is nothing for a start-up entry " +
                "to record and nothing to check it against.\n\n" +
                "A start-up entry runs as SYSTEM, and the one thing that can make it useless is a " +
                "camera password only its own account can open. That is checked here - against " +
                "the cameras that exist. On an empty site the check passes because there is " +
                "nothing to fail, and every camera added afterwards defaults to exactly the " +
                "password scope it would have refused.\n\n" +
                (atAConsole
                    ? "Add the cameras first, then arm it:\n\n" +
                      "    config add <host>            (or config add-subnet 192.168.20)\n" +
                      "    autostart --install\n\n" +
                      "It will then either arm, or tell you which passwords to move first."
                    : "Add the cameras first, then choose \"As a service, at boot\" again. It " +
                      "will then either arm, or say which passwords have to move first."));

        // Second, because it aims a correct install at the wrong property.
        if (!PathsEqual(configInForce, configTheEntryWouldUse))
            blockers.Add(
                "This is looking at a different config than the entry would use.\n\n" +
                $"    now         {configInForce}\n" +
                $"    at boot     {configTheEntryWouldUse}\n\n" +
                "Task Scheduler has no way to set an environment variable, so the entry cannot " +
                "carry OPENTRUEVIEW_CONFIG the way a systemd unit's Environment= line does. It resolves " +
                "the config the ordinary way instead, from a working directory with no opentrueview.json " +
                "in it, which lands on the installed path. Installing from a scratch environment " +
                "would therefore arm the live fleet without saying so.\n\n" +
                "Clear OPENTRUEVIEW_CONFIG and try again, from the install this is meant to arm.");

        return blockers;
    }

    /// <summary>
    /// The camera ids, indented so both surfaces treat them as a block, and broken across lines
    /// so a fourteen-camera fleet does not run off the side of a console.
    ///
    /// <para>Named rather than counted, always. "14 cameras" is a number somebody has to go and
    /// resolve into a list before they can act on it, and the list is the work.</para>
    /// </summary>
    private static string Listed(IReadOnlyList<string> ids)
    {
        var rows = ids.Chunk(7).ToList();

        return string.Join("\n", rows.Select((row, i) =>
            "    " + string.Join(", ", row) + (i < rows.Count - 1 ? "," : "")));
    }

    private static bool PathsEqual(string a, string b)
    {
        try
        {
            return string.Equals(
                Path.GetFullPath(a), Path.GetFullPath(b),
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);
        }
        catch
        {
            return string.Equals(a, b, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// The config an installed entry would resolve at boot, which is not necessarily the one this
    /// process is using.
    ///
    /// <para>The entry's working directory is the install directory, and an install directory
    /// deliberately has no <c>opentrueview.json</c> in it - so rules one and two of the resolution
    /// order both fall through and it lands on the installed path. That is the only way Task
    /// Scheduler can express "pinned", and it is worth being explicit that it is a consequence of
    /// the working directory rather than a fourth resolution rule.</para>
    /// </summary>
    public static string ConfigTheEntryWouldUse() =>
        ConfigFor(RecorderControl.ExecutablePath());

    /// <summary>
    /// The config an entry running <paramref name="exe"/> would resolve, by running the same
    /// three rules that <see cref="OpenTrueViewConfig.ResolvePath"/> does - minus the environment
    /// variable, which an entry cannot carry.
    /// </summary>
    public static string ConfigFor(string? exe)
    {
        if (exe is { Length: > 0 })
        {
            var beside = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(exe))!, "opentrueview.json");

            // Rule two. Returning the installed path regardless would be describing the
            // resolution order rather than running it.
            if (File.Exists(beside)) return beside;
        }

        return OpenTrueViewConfig.InstalledPath;
    }

    // ------------------------------------------------------------------ reading what is there

    public static AutostartReport Report(Role? role = null) => Manager() switch
    {
        "windows-task" => WindowsReport(role ?? Role.Recorder),
        "systemd" => SystemdReport(role ?? Role.Recorder),
        _ => new AutostartReport { Manager = "none" }
    };

    private const string TaskNs = "http://schemas.microsoft.com/windows/2004/02/mit/task";

    private static AutostartReport WindowsReport(Role role)
    {
        var xml = Run("schtasks", $"/query /tn \"{role.TaskName}\" /xml ONE", out var queryCode);

        // Denied is not absent. See AutostartReport.Unreadable - reading these the same way is
        // how this reported "nothing brings it back" about an entry that was armed and running.
        if (Denied(xml, queryCode))
            return new AutostartReport
            {
                Manager = "windows-task",
                Unreadable = true,
                Faults =
                {
                    $"There is an entry called '{role.TaskName}' and this account cannot read it, so " +
                    "whether it is armed cannot be said from here. That is what a task created from an " +
                    "elevated console looks like to an ordinary one. Run this from an administrator " +
                    "prompt to see it, or look in Task Scheduler."
                }
            };

        if (xml is null || !xml.Contains("<Task", StringComparison.Ordinal))
            return new AutostartReport { Manager = "windows-task", Installed = false };

        try
        {
            XNamespace ns = TaskNs;
            var doc = XDocument.Parse(xml.Trim().TrimStart('﻿'));
            var task = doc.Root!;

            var settings = task.Element(ns + "Settings");
            var principal = task.Element(ns + "Principals")?.Element(ns + "Principal");
            var exec = task.Element(ns + "Actions")?.Element(ns + "Exec");
            var triggers = task.Element(ns + "Triggers");

            var enabled = settings?.Element(ns + "Enabled")?.Value is not "false";
            var user = Describe(principal?.Element(ns + "UserId")?.Value);
            var command = exec?.Element(ns + "Command")?.Value;
            var arguments = exec?.Element(ns + "Arguments")?.Value;

            var boot = triggers?.Element(ns + "BootTrigger");
            var logon = triggers?.Element(ns + "LogonTrigger");

            var report = new AutostartReport
            {
                Manager = "windows-task",
                Installed = true,
                Armed = enabled && (boot is not null || logon is not null),
                AtBoot = enabled && boot is not null,
                RunsAs = user,
                Trigger = boot is not null ? "at start-up"
                        : logon is not null ? $"when {user} logs on"
                        : null,
                Command = command is null ? null : $"{command} {arguments}".TrimEnd(),

                // From the entry's own executable, not from this process's. See the field.
                Config = ConfigFor(command)
            };

            if (!enabled)
                report.Faults.Add(
                    "The task is there and switched off, which is not autostart. Switch it on in " +
                    "Task Scheduler, or run 'autostart --install' again.");

            if (boot is null && logon is null)
                report.Faults.Add(
                    "The task has no start-up or log-on trigger, so nothing runs it after a restart.");

            // A task left behind after the install moved is an entry that does nothing, and Task
            // Scheduler reports it as a perfectly healthy task until the day it runs.
            if (command is { Length: > 0 } && !File.Exists(command))
                report.Faults.Add(
                    $"It would run {command}, and there is nothing there. The install has moved " +
                    "since this was created.");

            // Task Scheduler's own default is three days, after which it stops whatever is
            // running. See TaskXml - this is the one that would work for a week and then not.
            var limit = settings?.Element(ns + "ExecutionTimeLimit")?.Value;
            if (limit is { Length: > 0 } && limit != "PT0S")
                report.Faults.Add(
                    $"Its execution time limit is {limit}, so Task Scheduler stops the recorder after " +
                    "that long and the property quietly stops being recorded. Run 'autostart --install' " +
                    "to replace it with one that has no limit.");

            if (settings?.Element(ns + "StopIfGoingOnBatteries")?.Value is "true")
                report.Faults.Add(
                    "It stops if the host goes on battery, which on a UPS means a mains blip ends the " +
                    "recording rather than being the thing the UPS was bought to survive.");

            if (logon is not null)
                report.Notes.Add(
                    "It runs at log on rather than at start-up, so the recorder comes back when that " +
                    "account signs in and not before.");

            // A note rather than a fault, deliberately: this site's recorder genuinely runs out of
            // a Debug build today, so refusing would refuse the install that exists. But an entry
            // pointing into build output is one that a clean or a rebuild breaks - and the coupling
            // runs both ways, because a running recorder holds a lock on the DLL the build is
            // trying to replace.
            if (command is { Length: > 0 } && LooksLikeBuildOutput(command))
                report.Notes.Add(
                    "It points into a build output directory, so a clean or a rebuild of the solution " +
                    "moves the ground under it. Publish somewhere stable before relying on this.");

            return report;
        }
        catch (Exception ex)
        {
            return new AutostartReport
            {
                Manager = "windows-task",
                Installed = true,
                Faults =
                {
                    $"There is a task called '{role.TaskName}' and its definition could not be read " +
                    $"({ex.Message}). Look at it in Task Scheduler."
                }
            };
        }
    }

    /// <summary>
    /// The account, as a person would say it.
    ///
    /// <para><b>Task Scheduler normalises what it is given.</b> An entry registered with the
    /// principal <c>MPMS-CAM\Camera</c> reads back as
    /// <c>S-1-5-21-1810292657-1622978294-615905392-1001</c> - and, in the same file, the trigger's
    /// own <c>UserId</c> stays as the name. So the readback is not the string that was written,
    /// and a report that echoed it would answer "who does this run as" with a SID.</para>
    ///
    /// <para>The three built-in accounts are spelled out from a table rather than looked up,
    /// because they are the answer when nobody is logged in and that is the case this feature is
    /// about. Everything else is asked of Windows, and a SID that will not translate is printed
    /// as itself - a deleted account is a real state and one worth seeing rather than hiding
    /// behind a failed lookup.</para>
    /// </summary>
    /// <summary>
    /// Whether a <c>schtasks</c> run failed because this account may not look, as opposed to
    /// because there is nothing there.
    ///
    /// <para>Separated out so it can be pinned: the two failures look alike and are a world apart
    /// in meaning. A missing task says <i>The system cannot find the file specified</i>; one this
    /// token may not read says <i>Access is denied</i> - and reading the second as the first is
    /// how a boot entry that was armed and running got reported as absent.</para>
    ///
    /// <para>A zero exit code is never a denial, whatever the text happens to contain.</para>
    /// </summary>
    public static bool Denied(string? output, int code) =>
        code != 0 && (output ?? "").Contains("Access is denied", StringComparison.OrdinalIgnoreCase);

    private static string? Describe(string? user) => user switch
    {
        null or "" => null,
        "S-1-5-18" => "SYSTEM",
        "S-1-5-19" => "LOCAL SERVICE",
        "S-1-5-20" => "NETWORK SERVICE",
        var sid when sid.StartsWith("S-1-", StringComparison.Ordinal) => Translate(sid),
        var other => other
    };

    /// <summary>
    /// Whether a path is inside a build's output rather than an install.
    ///
    /// <para>Matched on the directory names either configuration produces, not on the whole path,
    /// because the interesting case is a repository anywhere at all. It is only ever a note, so
    /// erring towards saying it is cheap and missing one costs nothing that was not already
    /// there.</para>
    /// </summary>
    public static bool LooksLikeBuildOutput(string path)
    {
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);

        return parts.Any(p => p.Equals("bin", StringComparison.OrdinalIgnoreCase))
               && parts.Any(p => p.Equals("Debug", StringComparison.OrdinalIgnoreCase)
                              || p.Equals("Release", StringComparison.OrdinalIgnoreCase));
    }

    private static string Translate(string sid)
    {
        if (!OperatingSystem.IsWindows()) return sid;

        try
        {
            return new System.Security.Principal.SecurityIdentifier(sid)
                .Translate(typeof(System.Security.Principal.NTAccount))
                .Value;
        }
        catch
        {
            return sid;
        }
    }

    private static AutostartReport SystemdReport(Role role)
    {
        // is-enabled exits non-zero for "disabled" and for "not found" alike, so the text decides
        // rather than the exit code - the same reading HostFirewall makes of firewall-cmd.
        var state = Run("systemctl", $"is-enabled {role.UnitName}")?.Trim();
        var active = Run("systemctl", $"is-active {role.UnitName}")?.Trim();

        var known = state is { Length: > 0 }
                    && !state.Contains("No such file", StringComparison.OrdinalIgnoreCase);

        var armed = state is "enabled" or "enabled-runtime";

        var report = new AutostartReport
        {
            Manager = "systemd",
            Installed = known,
            Armed = armed,
            AtBoot = armed,
            Trigger = armed ? "at start-up" : null,
            Command = $"{role.UnitName} - {state ?? "not installed"}, currently {active ?? "unknown"}"
        };

        if (known && !armed)
            report.Faults.Add(
                $"The unit is installed and says '{state}', so it will not start after a reboot:\n" +
                $"      sudo systemctl enable --now {role.UnitName}");

        return report;
    }

    // ------------------------------------------------------------------ installing

    /// <summary>
    /// Creates the entry, or explains why it did not.
    ///
    /// <para>Off Windows this reports rather than installs - see the class note - and the message
    /// is the install guide's own three commands, so there is one account of how a unit gets
    /// loaded and it is the one that has been reviewed.</para>
    /// </summary>
    /// <summary>
    /// The command line a web entry should carry for these bindings, and every reason not to
    /// arm it. Empty bindings mean the default - the app's own loopback binding - which is what
    /// every entry installed before this existed does.
    ///
    /// <para><b>The refusals are the point of this method.</b> A boot entry is created once and
    /// runs unattended for ever, so a binding the app would refuse at start-up produces a task
    /// that fails at every boot, with the site looking exactly as it does when nothing was
    /// installed - the shape this project has met four times and the reason
    /// <see cref="Blockers"/> exists for the recorder. So the same rules that will decide at
    /// start-up decide here: <see cref="WebExposure.Refusals"/> for accounts and plain HTTP off
    /// loopback, and <see cref="ApiBinding.Refusals"/> for a port claimed by both lists. Running
    /// them here rather than describing them means the two can never disagree.</para>
    ///
    /// <para>Quoted per argument, because a listen URL is somebody's typing and a bare
    /// <c>--urls</c> value with a space in it would silently arm a different binding - the same
    /// class of fault as every other quoting trap this project has recorded.</para>
    /// </summary>
    public static (string Arguments, List<string> Refusals) WebArguments(
        IReadOnlyList<string> siteUrls, IReadOnlyList<string> apiUrls, Users users,
        IReadOnlyList<string>? cameraUrls = null, IReadOnlyList<string>? acmeUrls = null)
    {
        var refusals = new List<string>();
        cameraUrls ??= [];
        acmeUrls ??= [];

        foreach (var url in acmeUrls)
            if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || !WebServerInfo.IsListenable(url))
                refusals.Add($"--acme-http-urls {url}: Let's Encrypt's check is plain http, usually http://0.0.0.0:80.");

        foreach (var url in siteUrls.Concat(apiUrls).Concat(cameraUrls))
            if (!WebServerInfo.IsListenable(url))
                refusals.Add($"'{url}' is not something the server can listen on. It wants a scheme, " +
                             "a host and usually a port: https://0.0.0.0:5443, https://+:5443.");

        if (refusals.Count > 0) return ("", refusals);

        // The bindings the app will really have, judged by the code that will really judge them.
        var all = siteUrls.Concat(apiUrls).Concat(cameraUrls).ToList();
        if (all.Count > 0) refusals.AddRange(WebExposure.Refusals(all, users));
        refusals.AddRange(ApiBinding.Refusals(siteUrls, apiUrls));

        // Judged against the site the app will really have: none named means its own loopback
        // default, which is what a camera binding on 127.0.0.1 pairs with.
        if (cameraUrls.Count > 0)
            refusals.AddRange(CameraPage.Refusals(
                siteUrls.Count > 0 ? siteUrls : ["http://127.0.0.1:5087"], apiUrls, cameraUrls));

        var parts = new List<string>();
        if (siteUrls.Count > 0) parts.Add($"--urls \"{string.Join(';', siteUrls)}\"");
        if (apiUrls.Count > 0) parts.Add($"--api-urls \"{string.Join(';', apiUrls)}\"");
        if (cameraUrls.Count > 0) parts.Add($"--camera-urls \"{string.Join(';', cameraUrls)}\"");
        if (acmeUrls.Count > 0) parts.Add($"--acme-http-urls \"{string.Join(';', acmeUrls)}\"");

        return (string.Join(' ', parts), refusals);
    }

    public static (bool Installed, string Message) Install(bool atLogon, Role? role = null) =>
        OperatingSystem.IsWindows()
            ? InstallWindows(atLogon, role ?? Role.Recorder)
            : (false, SystemdInstructions(role ?? Role.Recorder));

    private static string SystemdInstructions(Role role) =>
        $"""
        Installing a unit needs root and a file copied into /etc/systemd/system, and neither is
        something OpenTrueView should do behind somebody's back. It has also never been exercised:
        the only Linux on this project is a WSL distro that does not run systemd, so an installer
        written here could not be tried here - which is how deploy/systemd/ came to hold four
        units nobody has ever loaded.

        The units are written and reviewed. deploy/systemd/README.md is the install, and the part
        that arms the recorder is three commands:

            sudo cp deploy/systemd/{role.UnitName} /etc/systemd/system/
            sudo systemctl daemon-reload
            sudo systemctl enable --now {role.UnitName}

        Then run 'autostart' again, which reads what systemd thinks rather than what the copy was
        meant to do.
        """;

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static (bool, string) InstallWindows(bool atLogon, Role role)
    {
        if (role.Path() is not { } exe)
            return (false,
                """
                The recorder executable is not beside this one, so there is nothing to point an entry at.

                  Install the published build first. 'dotnet run' is not something to put in a
                  scheduled task: it rebuilds on every invocation and only resolves from the
                  repository root, so a task running it would be a task that stops working the
                  first time somebody moves the source.
                """);

        var account = atLogon ? $"{Environment.UserDomainName}\\{Environment.UserName}" : "S-1-5-18";
        var temp = Path.Combine(Path.GetTempPath(), $"opentrueview-autostart-{Environment.ProcessId}.xml");

        try
        {
            // UTF-16, which is what schtasks writes itself and what it expects back. A UTF-8 file
            // is refused with a parse error that names a line number rather than an encoding.
            File.WriteAllText(temp, TaskXml(role, exe, account, atLogon), new UnicodeEncoding(false, true));

            var output = Run("schtasks", $"/create /tn \"{role.TaskName}\" /xml \"{temp}\" /f", out var code);

            if (code != 0)
            {
                var said = (output ?? "").Trim();

                // What it said, always - including under the access-denied heading. The first
                // version swallowed it there and asserted the cause instead, and the assertion
                // was wrong: a log-on entry needs no elevation, so "you need an administrator
                // prompt" sent somebody to fetch one for a failure that had nothing to do with
                // privilege. A message that explains an error it has not read is a message that
                // will eventually explain the wrong error.
                if (said.Contains("Access is denied", StringComparison.OrdinalIgnoreCase))
                    return (false,
                        $"Task Scheduler refused it:\n\n    {said}\n\n" +
                        (atLogon
                            ? "  A log-on entry does not normally need elevation, so this is worth reading\n" +
                              "  rather than assuming: something other than privilege is in the way."
                            : "  An entry that runs at start-up runs as SYSTEM, and creating one usually\n" +
                              "  needs an elevated console. Run this again from an administrator prompt,\n" +
                              "  or install one that runs at log on instead:\n\n" +
                              "      autostart --install --at-logon"));

                return (false, $"Task Scheduler refused it:\n\n    {said}");
            }

            // Read back rather than trust the exit code - the rule this project applies to every
            // setting it writes to a camera, and Task Scheduler is no more honest than an encoder:
            // it will accept a principal and substitute another.
            var back = WindowsReport(role);

            // Created, and this account cannot read it back - which is the ordinary outcome of
            // installing a SYSTEM entry from an elevated console. Saying so is better than either
            // of the lies available: "it does not read back as autostart" (it does, to somebody
            // who can read it) or a confident success nothing checked.
            if (back.Unreadable)
                return (true,
                    $"""
                    Installed. {role.What}, {(atLogon ? "when that account logs on" : "at start-up")}.

                    Task Scheduler will not let this account read the entry back, which is normal for
                    one created from an elevated console - so this is the exit code's word rather
                    than a readback. Check it in Task Scheduler, or run 'autostart' elevated.
                    """);

            if (!back.Armed)
                return (false,
                    "The task was created and does not read back as autostart:\n\n  " +
                    string.Join("\n  ", back.Faults.DefaultIfEmpty("it has no trigger")));

            return (true,
                $"""
                Installed. {char.ToUpperInvariant(role.What[0]) + role.What[1..]} - starting {back.Trigger}, as {back.RunsAs}.
                It will use {ConfigTheEntryWouldUse()}.

                Nothing has been started by this - it takes effect at the next restart. Start it now
                from the light in the menu bar, or from the machine page.
                """);
        }
        catch (Exception ex)
        {
            return (false, $"The entry could not be installed: {ex.Message}");
        }
        finally
        {
            try { File.Delete(temp); } catch { }
        }
    }

    /// <summary>
    /// The task definition, written out rather than assembled from <c>schtasks</c> switches -
    /// because the four settings that decide whether this survives a month have no switch at all,
    /// and three of their defaults are wrong for a recorder.
    ///
    /// <list type="bullet">
    /// <item><b><c>ExecutionTimeLimit</c> defaults to three days</b>, after which Task Scheduler
    ///       stops the task. A recorder installed with a bare <c>schtasks /create</c> would
    ///       therefore record the property for three days and then stop, on a timer, with nothing
    ///       anywhere saying why - the exact shape of failure this project keeps meeting. It is
    ///       <c>PT0S</c> here, which means no limit.</item>
    /// <item><b><c>StopIfGoingOnBatteries</c> and <c>DisallowStartIfOnBatteries</c> default to
    ///       true.</b> An NVR on a UPS presents as a machine on battery the moment the mains
    ///       flickers, so the defaults turn the thing bought to keep it recording into the thing
    ///       that stops it.</item>
    /// <item><b><c>MultipleInstancesPolicy</c></b> is <c>IgnoreNew</c>, so pressing Run in Task
    ///       Scheduler while one is going does not start a second recorder on one fleet - which
    ///       is what <see cref="RecorderControl.Start"/> refuses for the same reasons.</item>
    /// <item><b><c>RestartOnFailure</c></b> is the outer supervisor, matching the systemd unit's
    ///       <c>Restart=always</c>. The recorder absorbs a camera dropping; this absorbs the
    ///       process itself going.</item>
    /// </list>
    ///
    /// <para>The half-minute delay is the poor relation of the unit file's
    /// <c>After=network-online.target</c>. It is not load-bearing - the recorder's own supervisor
    /// retries a camera it cannot reach - but starting into a network stack that is not up yet
    /// means fourteen failures in the log of every boot, and a log with routine failures in it is
    /// a log nobody reads.</para>
    /// </summary>
    /// <summary>
    /// Internal rather than private so the self-test can read what would be registered without
    /// registering it - installing a task needs elevation and rewrites this host's own boot
    /// entry, which is not a thing a test run should do.
    /// </summary>
    internal static string TaskXml(Role role, string exe, string account, bool atLogon)
    {
        var dir = Path.GetDirectoryName(exe)!;

        var trigger = atLogon
            ? $"""
                   <LogonTrigger>
                     <Enabled>true</Enabled>
                     <UserId>{Esc(account)}</UserId>
                     <Delay>PT30S</Delay>
                   </LogonTrigger>
               """
            : """
                   <BootTrigger>
                     <Enabled>true</Enabled>
                     <Delay>PT30S</Delay>
                   </BootTrigger>
               """;

        // LeastPrivilege at log on: the recorder writes to the footage root and beside the config
        // and needs nothing else, so asking for elevation would put a consent prompt between
        // somebody logging in and the property being recorded.
        var runLevel = atLogon ? "LeastPrivilege" : "HighestAvailable";

        return $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="{TaskNs}">
          <RegistrationInfo>
            <Description>OpenTrueView: {role.What}. Created by OpenTrueView's own 'autostart' command.</Description>
            <URI>\{role.TaskName}</URI>
          </RegistrationInfo>
          <Triggers>
        {trigger}
          </Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>{Esc(account)}</UserId>
              <RunLevel>{runLevel}</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <AllowHardTerminate>false</AllowHardTerminate>
            <StartWhenAvailable>true</StartWhenAvailable>
            <RunOnlyIfNetworkAvailable>false</RunOnlyIfNetworkAvailable>
            <IdleSettings>
              <StopOnIdleEnd>false</StopOnIdleEnd>
              <RestartOnIdle>false</RestartOnIdle>
            </IdleSettings>
            <AllowStartOnDemand>true</AllowStartOnDemand>
            <Enabled>true</Enabled>
            <Hidden>false</Hidden>
            <RunOnlyIfIdle>false</RunOnlyIfIdle>
            <WakeToRun>false</WakeToRun>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>5</Priority>
            <RestartOnFailure>
              <Interval>PT1M</Interval>
              <Count>3</Count>
            </RestartOnFailure>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{Esc(exe)}</Command>
              <Arguments>{Esc(role.Arguments)}</Arguments>
              <WorkingDirectory>{Esc(dir)}</WorkingDirectory>
            </Exec>
          </Actions>
        </Task>
        """;
    }

    private static string Esc(string value) =>
        value.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    // ------------------------------------------------------------------ removing

    public static (bool Removed, string Message) Remove(Role? roleOrNull = null)
    {
        var role = roleOrNull ?? Role.Recorder;

        if (!OperatingSystem.IsWindows())
            return (false,
                $"""
                Off Windows this is systemd's to do, and it needs root:

                    sudo systemctl disable --now {role.UnitName}

                  The disable is what stops it coming back after a reboot. The --now also stops the
                  one that is running, which closes any open clip before it goes.
                """);

        var seen = WindowsReport(role);

        // Unreadable is not absent, so it is not a reason to refuse - the delete may well work
        // where the query did not, and refusing here would leave somebody unable to remove an
        // entry this tool had just installed.
        if (!seen.Installed && !seen.Unreadable)
            return (false, $"There is no '{role.TaskName}' entry to remove.");

        var output = Run("schtasks", $"/delete /tn \"{role.TaskName}\" /f", out var code);

        if (code != 0)
            return (false,
                $"Task Scheduler refused it:\n\n  {(output ?? "").Trim()}\n\n" +
                "  An entry that runs as SYSTEM needs an elevated console to delete, the same way it\n" +
                "  needed one to create.");

        return (true,
            """
            Removed. The recorder will not come back after a restart.

            Anything running now is left alone - this changes what happens next time, not what is
            happening.
            """);
    }

    // ------------------------------------------------------------------ running things

    private static string? Run(string exe, string args) => Run(exe, args, out _);

    /// <summary>
    /// Bounded, because the web app reaches this from a request and a hung <c>schtasks</c> must
    /// not hold a page open. Standard error is folded in: these tools put their refusals there and
    /// their answers on stdout, and both are things to show somebody.
    /// </summary>
    private static string? Run(string exe, string args, out int code)
    {
        code = -1;

        try
        {
            using var process = Process.Start(new ProcessStartInfo(exe, args)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            });

            if (process is null) return null;

            var stdout = process.StandardOutput.ReadToEnd();
            var stderr = process.StandardError.ReadToEnd();

            if (!process.WaitForExit(8000)) { try { process.Kill(true); } catch { } return null; }

            code = process.ExitCode;
            return string.IsNullOrWhiteSpace(stdout) ? stderr : stdout + stderr;
        }
        catch
        {
            return null;
        }
    }
}

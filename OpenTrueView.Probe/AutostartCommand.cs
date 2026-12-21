namespace OpenTrueView.Probe;

/// <summary>
/// The <c>autostart</c> verb: does the recorder come back after this machine restarts, and if
/// not, what would make it.
///
/// <para>In the recorder rather than the web app for the reason <c>users</c> and <c>cert</c> are:
/// the thing being arranged must not be the only way to inspect the arrangement. Somebody working
/// out why the property stopped being recorded overnight should not have to start a web server to
/// find out - and the answer may well be that a task was never installed, in which case there is
/// nothing running to ask.</para>
/// </summary>
public static class AutostartCommand
{
    public static void Usage()
    {
        Console.WriteLine("""
          autostart                            does this site come back after a reboot? Both the
                                               recorder and the web app, unless --web names one
          autostart [--web] --install [--at-logon]
                                               make it  (--at-logon runs as this account instead
                                               of SYSTEM, which is what a fleet with user-scoped
                                               camera passwords needs, and what a web app whose
                                               secrets SYSTEM cannot read needs)
          autostart --web --install [--urls <url[;url]>] [--api-urls <url[;url]>]
                                    [--camera-urls <url[;url]>]
                                               carry a binding into the entry, so it survives a
                                               reboot. --api-urls serves only the token-checked
                                               API there - no page, no sign-in form, no cookie.
                                               --camera-urls passes one camera's own web page
                                               through, to an administrator who opened it.
                                    [--acme-http-urls http://0.0.0.0:80]
                                               answer Let's Encrypt's check on port 80, for a
                                               certificate proved that way - nothing else there
                                               Omitted means the app's own loopback binding
          autostart [--web] --remove           stop it coming back
        """);
    }

    public static int Run(string[] args)
    {
        // Which of the two entries. Defaults to the recorder, because that is what somebody
        // asking about autostart on an NVR means - the pages are for a person and a person can
        // start them, the recording is the part that has to happen at four in the morning.
        var role = args.Contains("--web") ? Autostart.Role.Web : Autostart.Role.Recorder;

        if (args.Contains("--grant-system")) return GrantSystem();
        if (args.Contains("--remove") || args.Contains("--uninstall")) return Remove(role);
        if (args.Contains("--install")) return Install(args.Contains("--at-logon"), role, args);

        return Show(role, alsoShowTheOther: !args.Contains("--web"));
    }

    // ------------------------------------------------------------------ show

    private static int Show(Autostart.Role role, bool alsoShowTheOther)
    {
        var code = ShowOne(role);

        // Both, unless one was asked for by name. "Does this site come back on its own" is a
        // question about the site rather than about one entry, and answering it with half the
        // answer is how somebody ends up with a recorder that returns and no pages to see it on.
        if (alsoShowTheOther && Autostart.Manager() == "windows-task")
        {
            Console.WriteLine("  " + new string('-', 74) + "\n");
            ShowOne(Autostart.Role.Web);
        }

        return code;
    }

    private static int ShowOne(Autostart.Role role)
    {
        var report = Autostart.Report(role);

        Console.WriteLine($"  {role.TaskName.ToUpperInvariant()}  -  {role.What}");

        Console.WriteLine();

        if (report.Manager == "none")
        {
            Console.WriteLine("""
              This host is not run by anything this recognises - no Windows Task Scheduler and no
              systemd - so there is nothing here that can bring the recorder back after a restart,
              and nothing to report on.

              Whatever does start things on this host wants a line running the built executable
              with 'run', from a directory with no opentrueview.json in it.
            """);
            return 0;
        }

        var manager = report.Manager == "systemd" ? "systemd" : "Windows Task Scheduler";

        Console.WriteLine(report.Armed
            ? $"  after a reboot   YES - {report.Trigger}"
            : report.Unreadable
                ? "  after a reboot   CANNOT TELL - the entry is there and unreadable from here"
                : report.Installed
                    ? "  after a reboot   NO - there is an entry and it will not run"
                    : $"  after a reboot   NO - nothing starts {(role == Autostart.Role.Web ? "the web app" : "the recorder")}");

        Console.WriteLine($"  managed by       {manager}");

        if (report.RunsAs is { Length: > 0 }) Console.WriteLine($"  runs as          {report.RunsAs}");
        if (report.Command is { Length: > 0 }) Console.WriteLine($"  runs             {report.Command}");

        if (report.Installed && report.Manager == "windows-task")
            // The entry's own answer, not this process's - see AutostartReport.Config.
            Console.WriteLine($"  with the config  {report.Config ?? Autostart.ConfigTheEntryWouldUse()}");

        Console.WriteLine();

        foreach (var note in report.Notes) Console.WriteLine($"{Marked(".", note)}\n");
        foreach (var fault in report.Faults) Console.WriteLine($"{Marked("!", fault)}\n");

        if (report.Armed && report.Faults.Count == 0)
        {
            if (role == Autostart.Role.Recorder)
                Console.WriteLine("""
                  Worth knowing what this does and does not cover. It starts the recorder; it does not
                  watch it. A recorder that dies mid-morning is what the amber light in the menu bar is
                  for - a heartbeat that is present and stale, which means it did not stop, it died.
                """);

            var flag = role == Autostart.Role.Web ? " --web" : "";
            Console.WriteLine($"\n  Remove it with:  {Executable.Probe} autostart{flag} --remove\n");
            return 0;
        }

        // Not offered when the entry cannot be read: there may well be one already, and inviting
        // somebody to install a second over the top of something they cannot see is how a working
        // arrangement gets replaced by a guess.
        if (!report.Installed && !report.Unreadable) Offer(role);

        return 0;
    }

    /// <summary>
    /// The two ways to install it, side by side, with this fleet's own numbers in the row that
    /// decides between them.
    ///
    /// <para>Both are printed rather than one recommended, because the difference between them is
    /// where a site keeps its camera passwords - and moving fourteen of them to machine scope so
    /// that any account on this host can read them is a decision about how this site holds its
    /// credentials. That is the site's, the same way a detection zone and a motion threshold are.
    /// What this can do is put the cost of each on the screen.</para>
    /// </summary>
    private static void Offer(Autostart.Role role)
    {
        if (Autostart.Manager() == "systemd")
        {
            Console.WriteLine(Block(Autostart.Install(atLogon: false, role).Message) + "\n");
            return;
        }

        var me = $"{Environment.UserDomainName}\\{Environment.UserName}";

        if (role == Autostart.Role.Web)
        {
            var unreadable = Autostart.WebSecretsSystemCannotRead();

            Console.WriteLine("  Two ways to install it, and they differ in the account it ends up running as:\n");
            Console.WriteLine("                          at start-up                  at log on");
            Console.WriteLine("    comes back            immediately, no logon        when somebody signs in");
            Console.WriteLine($"    runs as               SYSTEM                       {me}");
            Console.WriteLine(unreadable.Count > 0
                ? $"    its own secrets       {unreadable.Count} UNREADABLE".PadRight(50) + "fine"
                : "    its own secrets       readable".PadRight(50) + "fine");
            Console.WriteLine("    needs                 an administrator prompt      nothing");

            if (unreadable.Count > 0)
            {
                Console.WriteLine();
                Console.WriteLine(Para(
                    $"SYSTEM cannot read {string.Join(" or ", unreadable)}, which are hardened to their " +
                    "owner plus Administrators. A start-up entry would bind its port, find no accounts " +
                    "it could read, and offer to create a first administrator on a site that already " +
                    "has one. Anything that rewrites those files re-hardens them and adds SYSTEM."));
            }

            Console.WriteLine();
            Console.WriteLine(Para(
                "Worth a thought either way: this is an HTTP server, and at start-up it runs as SYSTEM. " +
                "It is bound to loopback, so nothing off this machine can reach it - but if the wall is " +
                "ever put on the property network, the account it runs as is worth revisiting at the " +
                "same time."));

            Console.WriteLine($"""

                      {Executable.Probe} autostart --web --install               at start-up
                      {Executable.Probe} autostart --web --install --at-logon    at log on

                """);
            return;
        }

        var bound = OpenTrueViewConfig.Exists()
            ? Autostart.AccountBoundCameras(OpenTrueViewConfig.Load())
            : [];

        var total = OpenTrueViewConfig.Exists() ? OpenTrueViewConfig.Load().Cameras.Count(c => c.Enabled) : 0;

        Console.WriteLine("  Two ways to install it, and they differ in the account the recorder ends up");
        Console.WriteLine("  running as - which on this fleet is the whole question:\n");

        Console.WriteLine("                          at start-up                  at log on");
        Console.WriteLine("    comes back            immediately, no logon        when somebody signs in");
        Console.WriteLine($"    runs as               SYSTEM                       {me}");

        // A fleet with no cameras in it yet is a real state - a fresh 'config init' - and "all 0
        // fine" is not an answer to anything.
        Console.WriteLine(total == 0
            ? "    camera passwords      no cameras configured yet    the same"
            : bound.Count > 0
                ? $"    camera passwords      {bound.Count} of {total} UNREADABLE          all {total} fine"
                : $"    camera passwords      all {total} fine{new string(' ', 18 - total.ToString().Length)}all {total} fine");

        Console.WriteLine("    needs                 an administrator prompt      nothing");

        if (bound.Count > 0)
        {
            Console.WriteLine();
            Console.WriteLine(Para(
                $"Those {bound.Count} hold a dpapi-user password, which only opens for the account that " +
                "saved it. A start-up entry runs before anybody logs in, as SYSTEM, which does not have " +
                "that key - so the recorder would start every morning, skip all of them, exit, and write " +
                "no heartbeat. The light in the menu bar would stay grey, exactly as it does now, and " +
                "nothing anywhere would say the install had failed."));

            Console.WriteLine();
            Console.WriteLine(Para(
                "'config passwd <camera> --machine' re-encodes one to a scope any account on this host " +
                "can read, which is what that encoding exists for. It is a real trade - a machine-scoped " +
                "secret opens for anything running here, not only for the recorder - so it is worth " +
                "meaning rather than doing to get past a message."));
        }

        Console.WriteLine($"""

              {Executable.Probe} autostart --install               at start-up
              {Executable.Probe} autostart --install --at-logon    at log on

        """);
    }

    // ------------------------------------------------------------------ install and remove

    /// <summary>
    /// The values following a flag, split on ';'. Absent flag and empty value are both "none",
    /// because <c>--urls</c> with nothing after it is a typo rather than a request for no
    /// binding, and arming a different entry than somebody typed is the whole failure mode here.
    /// </summary>
    private static List<string> ListAfter(string[] args, string flag)
    {
        var at = Array.FindIndex(args, a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));

        var value = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith('-')
            ? args[at + 1]
            : args.FirstOrDefault(a => a.StartsWith(flag + "=", StringComparison.OrdinalIgnoreCase))
                  ?[(flag.Length + 1)..];

        return (value ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();
    }

    private static int Install(bool atLogon, Autostart.Role role, string[] args)
    {
        if (!OpenTrueViewConfig.Exists())
        {
            Console.Error.WriteLine("\nThere is no config, so there is no site to arm. Run 'config init' first.\n");
            return 1;
        }

        var config = OpenTrueViewConfig.Load();

        // The binding, for the web entry only. A recorder takes no --urls, and quietly ignoring
        // one would arm an entry that does not do what was typed - which is this command's own
        // cardinal sin, since nobody looks at a boot entry again until the morning it matters.
        var siteUrls = ListAfter(args, "--urls");
        var apiUrls = ListAfter(args, "--api-urls");
        var cameraUrls = ListAfter(args, "--camera-urls");
        var acmeUrls = ListAfter(args, "--acme-http-urls");

        if (role.Key != "web" && (siteUrls.Count > 0 || apiUrls.Count > 0 || cameraUrls.Count > 0 || acmeUrls.Count > 0))
        {
            Console.Error.WriteLine(
                "\nNot installed. --urls and --api-urls describe where the web app listens, and this " +
                "is the recorder's entry, which listens nowhere.\n\n" +
                "  Did you mean:  autostart --web --install ...\n");
            return 1;
        }

        if (siteUrls.Count > 0 || apiUrls.Count > 0 || cameraUrls.Count > 0 || acmeUrls.Count > 0)
        {
            var (arguments, refusals) = Autostart.WebArguments(siteUrls, apiUrls, Users.Load(), cameraUrls, acmeUrls);

            if (refusals.Count > 0)
            {
                Console.Error.WriteLine(
                    "\nNot installed. A boot entry runs unattended for ever, so a binding the web app " +
                    "would refuse at start-up is a task that fails at every boot on a site that looks " +
                    "exactly like one where nothing was installed:\n");
                foreach (var refusal in refusals) Console.Error.WriteLine($"{Marked("!", refusal)}\n");
                return 1;
            }

            role = role.WithArguments(arguments);
        }

        var blockers = Autostart.Blockers(
            Autostart.AccountBoundCameras(config),
            atLogon,
            OpenTrueViewConfig.ResolvePath(),
            Autostart.ConfigTheEntryWouldUse(),
            atAConsole: true,
            role,
            Autostart.WebSecretsSystemCannotRead(),
            Ffmpeg.Probe().ForAService,
            Ffmpeg.CamerasThatWouldRecordNothing(config),
            fleetIsEmpty: !config.Cameras.Any(c => c.Enabled));

        if (blockers.Count > 0)
        {
            Console.Error.WriteLine("\nNot installed. This would not do what it looks like it does:\n");
            foreach (var blocker in blockers) Console.Error.WriteLine($"{Marked("!", blocker)}\n");
            return 1;
        }

        var (installed, message) = Autostart.Install(atLogon, role);

        Console.WriteLine();
        Console.WriteLine(Indent(message));

        // Always stated, including the default - a reinstall that drops a binding somebody set
        // earlier is otherwise silent, and the next thing to read it is a reboot.
        // Keyed on the role rather than compared to the constant: a role carrying a binding is a
        // record copy, so it is deliberately not equal to Role.Web.
        if (installed && role.Key == "web")
        {
            Console.WriteLine();
            Console.WriteLine(Indent(role.Arguments is { Length: > 0 } bound
                ? $"listening      {bound}"
                : "listening      the app's own default, which is loopback only - nothing on this\n" +
                  "               host is reachable from the network because of this entry"));
        }

        Console.WriteLine();

        if (installed)
            EventLog.Write(EventLog.AutostartChanged, Actor.AtTheConsole(), role.Key,
                $"{role.Key} will start {(atLogon ? "at log on" : "at start-up")}" +
                (role.Arguments is { Length: > 0 } args2 ? $", listening on {args2}" : ""));

        return installed ? 0 : 1;
    }

    /// <summary>
    /// Lets a SYSTEM-run web app read its own account store and certificate.
    ///
    /// <para>Its own command rather than a step inside <c>--install</c>, because it changes who
    /// can read a file full of password verifiers and that should be something somebody typed.</para>
    /// </summary>
    private static int GrantSystem()
    {
        var done = Autostart.GrantSystem();

        Console.WriteLine();

        if (done.Count == 0)
        {
            Console.WriteLine(Para(
                "Nothing to do - SYSTEM can already read the account store and the certificate, " +
                "or neither exists yet."));
            Console.WriteLine();
            return 0;
        }

        foreach (var path in done) Console.WriteLine($"  re-hardened  {path}");

        Console.WriteLine();
        Console.WriteLine(Para(
            "SYSTEM is now on those files, which is what a web app started before anybody logs in " +
            "needs. It grants nothing SYSTEM could not already take - it holds SeBackupPrivilege " +
            "and can take ownership of anything here - and what the ACL keeps out is other " +
            "ordinary accounts, which is unchanged."));
        Console.WriteLine();

        EventLog.Write(EventLog.AutostartChanged, Actor.AtTheConsole(), "grant-system",
            $"SYSTEM granted read on {string.Join(", ", done.Select(Path.GetFileName))}");

        return 0;
    }

    private static int Remove(Autostart.Role role)
    {
        var (removed, message) = Autostart.Remove(role);

        Console.WriteLine($"\n{Indent(message)}\n");

        if (removed)
            EventLog.Write(EventLog.AutostartChanged, Actor.AtTheConsole(), role.Key,
                $"{role.Key} will no longer start by itself");

        return removed ? 0 : 1;
    }

    // ------------------------------------------------------------------ layout

    /// <summary>
    /// Keeps a multi-line message under the two-space indent it started at.
    ///
    /// <para>It re-indents and never re-flows, because <see cref="Autostart"/>'s messages carry
    /// their own line breaks on purpose: most of them contain a command somebody will copy, and
    /// word-wrapping a command line is how a copied command stops working.</para>
    /// </summary>
    private static string Wrap(string text) => text.Replace("\n", "\n  ");

    private static string Indent(string text) => "  " + text.Replace("\n", "\n  ");

    /// <summary>
    /// A note or a fault under its marker, wrapped if it is prose and left alone if it is not.
    ///
    /// <para>The rule is the presence of a line break: a message that already has one put it
    /// there on purpose, around a command or a list, and re-flowing those is how a copied command
    /// stops working. One that has none is a paragraph and should look like one.</para>
    /// </summary>
    internal static string Marked(string marker, string text)
    {
        var body = Block(text, indent: "     ");
        return $"  {marker}  " + body[5..];
    }

    /// <summary>
    /// Renders a message that mixes prose with things that must be copied exactly.
    ///
    /// <para>The messages in <see cref="Autostart"/> are written as paragraphs separated by blank
    /// lines, with commands and lists indented. The rule here is that <b>a chunk that starts
    /// indented is left alone and everything else is wrapped</b> - so a command line survives
    /// intact and a paragraph reaches the right-hand margin, without either surface having to
    /// hold a second copy of the text laid out its own way.</para>
    ///
    /// <para>Written as one string with its own blank lines rather than as a list of parts
    /// because the web app renders the same string into a <c>pre-wrap</c> block, where the blank
    /// lines are the paragraphs and the indents are the code. One text, two renderings.</para>
    /// </summary>
    internal static string Block(string text, string indent = "  ")
    {
        var chunks = text.Replace("\r\n", "\n").Split("\n\n");

        return string.Join("\n\n", chunks.Select(chunk =>
            chunk.StartsWith(' ')
                ? string.Join("\n", chunk.Split('\n').Select(l => indent + l))
                : Para(chunk, indent)));
    }

    /// <summary>
    /// Word-wraps a paragraph written as one long string, at the width the rest of this tool
    /// uses. For prose only - see <see cref="Wrap"/> for why the two are separate.
    /// </summary>
    internal static string Para(string text, string indent = "  ", int width = 78)
    {
        var lines = new List<string>();
        var line = new System.Text.StringBuilder();
        var room = width - indent.Length;

        foreach (var word in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (line.Length > 0 && line.Length + 1 + word.Length > room)
            {
                lines.Add(line.ToString());
                line.Clear();
            }

            if (line.Length > 0) line.Append(' ');
            line.Append(word);
        }

        if (line.Length > 0) lines.Add(line.ToString());

        return string.Join("\n", lines.Select(l => indent + l));
    }
}

namespace CamWatch.Probe;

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
          autostart                            does the recorder come back after a reboot?
          autostart --install [--at-logon]     make it  (--at-logon runs as this account instead
                                               of SYSTEM, which is what a fleet with user-scoped
                                               camera passwords needs)
          autostart --remove                   stop it coming back
        """);
    }

    public static int Run(string[] args)
    {
        if (args.Contains("--remove") || args.Contains("--uninstall")) return Remove();
        if (args.Contains("--install")) return Install(args.Contains("--at-logon"));

        return Show();
    }

    // ------------------------------------------------------------------ show

    private static int Show()
    {
        var report = Autostart.Report();

        Console.WriteLine();

        if (report.Manager == "none")
        {
            Console.WriteLine("""
              This host is not run by anything this recognises - no Windows Task Scheduler and no
              systemd - so there is nothing here that can bring the recorder back after a restart,
              and nothing to report on.

              Whatever does start things on this host wants a line running the built executable
              with 'run', from a directory with no camwatch.json in it.
            """);
            return 0;
        }

        var manager = report.Manager == "systemd" ? "systemd" : "Windows Task Scheduler";

        Console.WriteLine(report.Armed
            ? $"  after a reboot   YES - {report.Trigger}"
            : report.Installed
                ? "  after a reboot   NO - there is an entry and it will not run"
                : "  after a reboot   NO - nothing brings the recorder back");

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
            Console.WriteLine("""
              Worth knowing what this does and does not cover. It starts the recorder; it does not
              watch it. A recorder that dies mid-morning is what the amber light in the menu bar is
              for - a heartbeat that is present and stale, which means it did not stop, it died.
            """);

            Console.WriteLine($"\n  Remove it with:  {Executable.Probe} autostart --remove\n");
            return 0;
        }

        if (!report.Installed) Offer();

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
    private static void Offer()
    {
        if (Autostart.Manager() == "systemd")
        {
            Console.WriteLine(Block(Autostart.Install(atLogon: false).Message) + "\n");
            return;
        }

        var bound = CamWatchConfig.Exists()
            ? Autostart.AccountBoundCameras(CamWatchConfig.Load())
            : [];

        var total = CamWatchConfig.Exists() ? CamWatchConfig.Load().Cameras.Count(c => c.Enabled) : 0;
        var me = $"{Environment.UserDomainName}\\{Environment.UserName}";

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

    private static int Install(bool atLogon)
    {
        if (!CamWatchConfig.Exists())
        {
            Console.Error.WriteLine("\nThere is no config, so there is no fleet to arm. Run 'config init' first.\n");
            return 1;
        }

        var blockers = Autostart.Blockers(
            Autostart.AccountBoundCameras(CamWatchConfig.Load()),
            atLogon,
            CamWatchConfig.ResolvePath(),
            Autostart.ConfigTheEntryWouldUse());

        if (blockers.Count > 0)
        {
            Console.Error.WriteLine("\nNot installed. This would not do what it looks like it does:\n");
            foreach (var blocker in blockers) Console.Error.WriteLine($"{Marked("!", blocker)}\n");
            return 1;
        }

        var (installed, message) = Autostart.Install(atLogon);

        Console.WriteLine();
        Console.WriteLine(installed ? Indent(message) : Indent(message));
        Console.WriteLine();

        if (installed)
            EventLog.Write(EventLog.AutostartChanged, Actor.AtTheConsole(), null,
                $"the recorder will start {(atLogon ? "at log on" : "at start-up")}");

        return installed ? 0 : 1;
    }

    private static int Remove()
    {
        var (removed, message) = Autostart.Remove();

        Console.WriteLine($"\n{Indent(message)}\n");

        if (removed)
            EventLog.Write(EventLog.AutostartChanged, Actor.AtTheConsole(), null,
                "the recorder will no longer start by itself");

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
    private static string Marked(string marker, string text)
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
    private static string Block(string text, string indent = "  ")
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
    private static string Para(string text, string indent = "  ", int width = 78)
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

namespace OpenTrueView.Probe;

/// <summary>
/// The <c>log</c> verb: what was done to this site, and by whom.
///
/// <para>Called <c>log</c> rather than <c>events</c> because <c>events</c> is already the verb for
/// watching a camera's ONVIF notifications, and those are a different thing entirely - one is what
/// a camera saw, this is what a person did. Two meanings on one word in a tool that already has
/// four kinds of "event" would be a bad trade for a slightly better name.</para>
/// </summary>
public static class LogCommand
{
    public static void Usage()
    {
        Console.WriteLine("""
          log [--days n] [--who name] [--did slug]   what was done to this site, and by whom
        """);
    }

    public static int Run(string[] args)
    {
        var path = EventLog.ResolvePath();

        if (args.Contains("--path"))
        {
            Console.WriteLine(path);
            return 0;
        }

        var days = Value(args, "--days") is { } d && int.TryParse(d, out var n) ? n : 14;
        var who = Value(args, "--who");
        var did = Value(args, "--did");
        var limit = Value(args, "--limit") is { } l && int.TryParse(l, out var max) ? max : 500;

        var entries = EventLog.Read(days, who, did, limit, path);

        Console.WriteLine($"\n{path}\n");

        if (entries.Count == 0)
        {
            Console.WriteLine(File.Exists(path)
                ? $"  Nothing in the last {days} days.\n"
                : """
                    Nothing has been logged yet.

                    This records the things that are hard to reconstruct afterwards - a hold released,
                    the storage root moved, a camera removed, a password changed, a run of failed
                    sign-ins, an export handed over. Recording clips and sweeping retention are not
                    events; they are the job, and the footage tree already accounts for them.

                  """);
            return 0;
        }

        var actorWidth = Math.Max(6, entries.Max(e => e.Actor.Length));
        var didWidth = Math.Max(6, entries.Max(e => e.Did.Length));

        Console.WriteLine($"  {"when",-19}  {"who".PadRight(actorWidth)}  {"did".PadRight(didWidth)}  what");
        Console.WriteLine($"  {new string('-', 19)}  {new string('-', actorWidth)}  {new string('-', didWidth)}  ----");

        var day = "";

        foreach (var entry in entries)
        {
            // A blank line between days, because the question this answers is nearly always
            // "what happened around then" and a wall of timestamps hides where a day begins.
            var thisDay = entry.At.LocalDateTime.ToString("yyyy-MM-dd");
            if (day.Length > 0 && thisDay != day) Console.WriteLine();
            day = thisDay;

            Console.WriteLine(
                $"  {entry.At.LocalDateTime:yyyy-MM-dd HH:mm:ss}  " +
                $"{entry.Actor.PadRight(actorWidth)}  {entry.Did.PadRight(didWidth)}  {entry.What}");

            if (entry.Note is { Length: > 0 })
                Console.WriteLine($"  {new string(' ', 19)}  {new string(' ', actorWidth)}  " +
                                  $"{new string(' ', didWidth)}  {entry.Note}");
        }

        Console.WriteLine($"\n  {entries.Count} entries over {days} days.");

        // A single wrong password is a typo. Several against one account is the thing worth
        // noticing, and it is invisible in a list of individually unremarkable lines.
        var refusals = entries
            .Where(e => e.Did == EventLog.SignInRefused)
            .GroupBy(e => e.What ?? "?", StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() >= 3)
            .ToList();

        foreach (var run in refusals)
            Console.WriteLine($"  !  {run.Count()} refused sign-ins for '{run.Key}', " +
                              $"last at {run.Max(e => e.At).LocalDateTime:yyyy-MM-dd HH:mm}");

        Console.WriteLine();
        return 0;
    }

    private static string? Value(string[] args, string flag)
    {
        var at = Array.IndexOf(args, flag);
        return at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith('-') ? args[at + 1] : null;
    }
}

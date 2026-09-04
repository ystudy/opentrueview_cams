using System.Globalization;

namespace OpenTrueView.Probe;

/// <summary>
/// The <c>export</c> verb: cutting a piece of the archive out to hand to somebody.
///
/// <para>A dry run by default, like <c>retention</c> and <c>config tune</c>, and for the same
/// reason each of those is: it says what the file would contain before writing one. Here that
/// matters more than usual, because the thing being previewed is what a gap in the footage would
/// do to it.</para>
/// </summary>
public static class ExportCommand
{
    public static void Usage()
    {
        Console.WriteLine("""
          export <clip-id> [out.mp4]           hand over one whole clip or segment
          export <camera> <from> <to> [out.mp4]   a window: "2026-08-20 14:20:00" "+20m"
                                               [--continuous] [--h264] [--stamp] [--allow-gaps]
                                               [--write] [--by <name>] [--reason <text>]

          --stamp draws the camera and a running clock onto the picture. It re-encodes,
          because there is no way to draw on a picture without encoding it again, so the
          ordinary export is left as the camera's own bytes.
        """);
    }

    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var config = OpenTrueViewConfig.Load();

        var positional = new List<string>();
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i].StartsWith("--"))
            {
                // The flags that take a value swallow the next argument.
                if (args[i] is "--by" or "--reason") i++;
                continue;
            }

            positional.Add(args[i]);
        }

        if (positional.Count == 0)
        {
            Usage();
            Console.WriteLine("\nClip ids come from 'clips'; segment ids from the review timeline.");
            return 2;
        }

        var tier = args.Contains("--continuous") ? ExportTier.Continuous : ExportTier.Clips;
        var mode = args.Contains("--h264") ? ExportMode.H264 : ExportMode.Copy;
        var stamp = args.Contains("--stamp");

        // Coerced here as well as inside WriteAsync, because Describe runs first: a dry run that
        // said "copy - the camera's own pictures" and then produced a re-encoded file would be
        // this file's oldest fault in the one place that must not have it.
        if (stamp) mode = ExportMode.H264;

        ExportPlan plan;
        string? output;

        // "export <camera> <from> <to>" needs three; anything shorter is an id.
        if (positional.Count >= 3 && config.Find(positional[0]) is not null)
        {
            if (When(positional[1]) is not { } from)
                return Bad($"'{positional[1]}' is not a time. Try \"2026-08-20 14:20:00\".");

            if (When(positional[2], from) is not { } to)
                return Bad($"'{positional[2]}' is not a time or a duration. Try \"+20m\" or \"14:40:00\".");

            plan = await Export.PlanAsync(config, positional[0], from, to, tier, ct);
            output = positional.Count > 3 ? positional[3] : null;
        }
        else
        {
            plan = await Export.PlanForAsync(config, positional[0], ct);
            output = positional.Count > 1 ? positional[1] : null;
        }

        if (plan.Problems.Count > 0)
        {
            foreach (var problem in plan.Problems) Console.Error.WriteLine($"ERROR: {problem}");
            return 1;
        }

        Describe(plan, mode, stamp);

        if (!args.Contains("--write"))
        {
            Console.WriteLine("\nThis was a dry run. Add --write to produce the file.");
            if (plan.Gaps.Count > 0)
            {
                Console.WriteLine("You will also need --allow-gaps, because the footage either side of");
                Console.WriteLine("each gap above will run together with nothing in the file to mark it.");
            }

            return 0;
        }

        output ??= Default(plan);

        try
        {
            var result = await Export.WriteAsync(
                config, plan, output, mode,
                acknowledgeGaps: args.Contains("--allow-gaps"),
                by: Value(args, "--by") ?? Environment.UserName,
                reason: Value(args, "--reason"),
                stamp: stamp,
                ct: ct);

            SiteEvents.Exported(Actor.AtTheConsole(), plan, result, Value(args, "--reason"));

            Console.WriteLine($"\nWrote {result.Path}");

            // Said the same way the manifest says it: a spliced file is never described as a range.
            Console.WriteLine(plan.Gaps.Count == 0
                ? $"  {result.Bytes / 1024.0 / 1024:0.##} MB, {result.Seconds:0.##}s continuous, " +
                  $"{result.Starts.LocalDateTime:yyyy-MM-dd HH:mm:ss} to {result.Ends.LocalDateTime:HH:mm:ss}"
                : $"  {result.Bytes / 1024.0 / 1024:0.##} MB, {result.Seconds:0.##}s of footage from between " +
                  $"{result.Starts.LocalDateTime:yyyy-MM-dd HH:mm:ss} and " +
                  $"{Export.LastMoment(plan).LocalDateTime:HH:mm:ss}, spliced across {plan.Gaps.Count} gap(s)");
            Console.WriteLine($"  {result.ManifestPath}");
            Console.WriteLine("\nThe manifest is also written into the file's own metadata, so it survives");
            Console.WriteLine("being emailed on its own. Consider 'hold' on the source, so the original");
            Console.WriteLine("this was cut from does not expire while the matter is open.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"\nERROR: {ex.Message}");
            return 1;
        }
    }

    private static void Describe(ExportPlan plan, ExportMode mode, bool stamped)
    {
        var span = (plan.To - plan.From).TotalSeconds;

        Console.WriteLine($"{plan.Camera} ({plan.CameraName})   " +
                          $"{(plan.Tier == ExportTier.Continuous ? "continuous substream" : "motion clips")}\n");
        Console.WriteLine($"  window   {plan.From.LocalDateTime:yyyy-MM-dd HH:mm:ss} to " +
                          $"{plan.To.LocalDateTime:yyyy-MM-dd HH:mm:ss}  ({span:0.#}s)");
        Console.WriteLine($"  sources  {plan.Pieces.Count} file(s), {plan.SourceBytes / 1024.0 / 1024:0.#} MB");
        Console.WriteLine($"  mode     {(mode == ExportMode.Copy
            ? "copy - the camera's own pictures, no re-encode"
            : "H.264 re-encode - for a player that cannot decode H.265")}");

        if (stamped)
            Console.WriteLine("  caption  the camera and a running clock, drawn onto the picture");

        if (plan.Gaps.Count == 0)
        {
            Console.WriteLine($"  gaps     none - the window is covered continuously");
            return;
        }

        Console.WriteLine($"\n  ! {plan.Gaps.Count} gap(s): {plan.CoveredSeconds:0.#}s of {span:0.#}s " +
                          "requested is actually covered by footage\n");

        foreach (var gap in plan.Gaps) Console.WriteLine($"      {gap.Describe()}");

        Console.WriteLine("\n  Each gap is time no footage exists for, not time in which nothing");
        Console.WriteLine("  happened. In the exported file the two sides run together with nothing");
        Console.WriteLine("  to mark the join, so it is written into the manifest instead.");
    }

    private static string Default(ExportPlan plan) =>
        $"{plan.Camera}-{plan.From.LocalDateTime:yyyyMMdd-HHmmss}-" +
        $"{plan.To.LocalDateTime:HHmmss}{(plan.Tier == ExportTier.Continuous ? "-sub" : "")}.mp4";

    /// <summary>
    /// A wall clock, or <c>+90s</c> / <c>+20m</c> / <c>+2h</c> relative to a start.
    /// Local time throughout, because that is what somebody reading a timeline is looking at.
    /// </summary>
    public static DateTimeOffset? When(string text, DateTimeOffset? relativeTo = null)
    {
        text = text.Trim();

        if (relativeTo is { } start && text.StartsWith('+'))
        {
            var value = text[1..];
            var unit = value.Length > 0 ? char.ToLowerInvariant(value[^1]) : ' ';

            if (unit is 's' or 'm' or 'h') value = value[..^1];
            else unit = 's';

            if (!double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var n))
                return null;

            return start + unit switch
            {
                'h' => TimeSpan.FromHours(n),
                'm' => TimeSpan.FromMinutes(n),
                _ => TimeSpan.FromSeconds(n)
            };
        }

        foreach (var format in new[]
                 {
                     "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss",
                     "yyyy-MM-dd HH:mm", "yyyy-MM-dd"
                 })
            if (DateTime.TryParseExact(text, format, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var parsed))
                return new DateTimeOffset(parsed, TimeZoneInfo.Local.GetUtcOffset(parsed));

        // A bare time of day means that time on the day the window already started.
        if (relativeTo is { } day &&
            DateTime.TryParseExact(text, ["HH:mm:ss", "HH:mm"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var timeOnly))
        {
            var on = day.LocalDateTime.Date + timeOnly.TimeOfDay;

            // Before the start means it is the following morning, which is what somebody exporting
            // 23:50 to 00:10 means and is exactly the window an overnight incident falls in.
            if (on <= day.LocalDateTime) on = on.AddDays(1);

            return new DateTimeOffset(on, TimeZoneInfo.Local.GetUtcOffset(on));
        }

        return null;
    }

    private static string? Value(string[] args, string flag)
    {
        var i = Array.IndexOf(args, flag);
        return i >= 0 && args.Length > i + 1 ? args[i + 1] : null;
    }

    private static int Bad(string message)
    {
        Console.Error.WriteLine($"ERROR: {message}");
        return 1;
    }
}

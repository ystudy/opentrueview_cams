namespace OpenTrueView.Probe;

/// <summary>
/// <c>ptz [camera]</c> - what this fleet can move, asked of the cameras.
///
/// <para><b>The survey is the default and moving is the flag</b>, which is the opposite way round
/// from most verbs here and is deliberate. Every other camera command in this project reads;
/// <c>--move</c> changes where a security camera is pointing, and it leaves it there. So the bare
/// verb is safe to run against the whole fleet at any hour, and the thing that acts on the
/// property has to be asked for by name.</para>
///
/// <para>What the survey cannot tell you is the interesting part, and it says so on every run: a
/// camera that describes a PTZ head is a camera that will <i>accept</i> move commands, not one
/// that has a motor. Only a real move settles that, which is what <c>--move</c> is for and why it
/// is not something this runs on its own.</para>
/// </summary>
public static class PtzCommand
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        var config = OpenTrueViewConfig.Load();

        var which = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;

        if (which is not null && config.Find(which) is null)
        {
            Console.Error.WriteLine($"No camera '{which}'. Try 'config list'.");
            return 1;
        }

        var goTo = Flag(args, "--goto");

        if (goTo is not null)
        {
            if (which is null)
            {
                Console.Error.WriteLine("--goto needs a camera.");
                return 1;
            }

            return await GotoAsync(config, config.Find(which)!, goTo, ct);
        }

        var move = Flag(args, "--move");

        if (move is not null)
        {
            if (which is null)
            {
                Console.Error.WriteLine("--move needs a camera. It moves one, deliberately.");
                return 1;
            }

            var power = (int?)Number(args, "--power");

            if (power is { } p && (p < PtzPower.Lowest || p > PtzPower.Highest))
            {
                Console.Error.WriteLine(
                    $"--power is {PtzPower.Lowest} to {PtzPower.Highest}. Leave it out to use this " +
                    $"camera's own setting - 'config set {which} ptzPower <n>'.");
                return 1;
            }

            return await MoveAsync(config, config.Find(which)!, move,
                Number(args, "--speed"), power, Number(args, "--for") ?? 0.5, ct);
        }

        var cameras = which is null
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : [config.Find(which)!];

        Console.WriteLine($"  {cameras.Count} camera(s) - asking each one what it can move\n");

        var reports = new List<CameraPtzReport>();

        // Sequential, like the audio survey and for the same reason: every camera here is already
        // carrying sessions from the recorder and from Blue Iris, and opening fourteen
        // conversations at once to answer a question nobody is waiting on would be spending the
        // fleet's budget for speed.
        foreach (var cam in cameras)
        {
            if (ct.IsCancellationRequested) break;
            reports.Add(await CameraPtz.InspectAsync(config, cam, ct));
        }

        Console.WriteLine("  camera    name              moves    how       pan/tilt  zoom   presets  switched on  power");
        Console.WriteLine("  --------  ----------------  -------  --------  --------  -----  -------  -----------  -----");

        foreach (var r in reports)
        {
            var moves = r.Addressable ? "YES" : r.OnvifService ? "no*" : "no";

            Console.WriteLine(
                $"  {r.Camera,-8}  {Clip(r.Name, 16),-16}  {moves,-7}  " +
                $"{(r.Via is PtzVia.None ? "-" : r.Via.ToString().ToUpperInvariant()),-8}  " +
                $"{(r.Addressable ? r.PanTilts ? "yes" : "no" : "-"),-8}  " +
                $"{(r.Addressable ? r.Zooms ? "yes" : "no" : "-"),-5}  " +
                $"{(r.Presets.Count > 0 ? r.Presets.Count.ToString() : "-"),-7}  " +
                $"{(r.Enabled ? "yes" : "no"),-11}  " +
                // Printed for every camera rather than only the armed ones: a site turning
                // movement on wants to see what it is about to turn on at, not find out by
                // pressing an arrow.
                $"{r.Power}/{PtzPower.Highest}");
        }

        if (reports.Any(r => !r.Addressable && r.OnvifService))
            Console.WriteLine("\n  * lists an ONVIF PTZ service that has nothing movable behind it.");

        // ---- the detail, only where there is something to say ---------------------------

        foreach (var r in reports.Where(r => r.OnvifService || r.Addressable || r.Problems.Count > 0))
        {
            Console.WriteLine($"\n  {r.Camera}  {r.Name}");

            if (r.Native is { } head)
                Console.WriteLine($"      head          {head.Describe}" +
                                  (head.Presets ? ", presets" : ""));

            foreach (var n in r.Nodes)
            {
                Console.WriteLine($"      node          {n.Token}" +
                                  (n.HomeSupported ? ", home" : "") +
                                  (n.MaximumPresets > 0 ? $", up to {n.MaximumPresets} preset slots" : ""));

                if (n.ContinuousPanTilt is { } cpt) Console.WriteLine($"      pan/tilt      continuous {cpt.Summary}");
                if (n.AbsolutePanTilt is { } apt)   Console.WriteLine($"      pan/tilt      absolute   {apt.Summary}");
                if (n.ContinuousZoom is { } cz)     Console.WriteLine($"      zoom          continuous {cz.Summary}");
                if (n.AbsoluteZoom is { } az)       Console.WriteLine($"      zoom          absolute   {az.Summary}");

                if (n.AuxiliaryCommands.Count > 0)
                    Console.WriteLine($"      also          {string.Join(", ", n.AuxiliaryCommands)}");
            }

            if (r.OnvifService && r.Nodes.Count == 0)
                Console.WriteLine("      node          none - it lists the ONVIF service and reports nothing to move");

            if (r.OnvifService && r.Nodes.Count > 0 && r.ProfileToken is null)
                Console.WriteLine("      !             no profile is pinned for this camera, so no ONVIF move " +
                                  "could name one");

            if (r.OnvifService && r.Nodes.Count > 0 && r.BoundToProfiles == 0)
                Console.WriteLine("      !             its PTZ configuration is bound into no media profile, so " +
                                  "every ONVIF move would fault");

            if (r.Status is { } s)
                Console.WriteLine($"      pointing at   pan {Show(s.Pan)}, tilt {Show(s.Tilt)}, zoom {Show(s.Zoom)}" +
                                  (s.PanTiltState is null && s.ZoomState is null
                                      ? "  (it reports no move status)"
                                      : $"  ({s.PanTiltState ?? "?"}/{s.ZoomState ?? "?"})"));

            foreach (var p in r.Presets.Take(8))
                Console.WriteLine($"      preset        {p.Token}  {p.Name}");

            if (r.Presets.Count > 8)
                Console.WriteLine($"      preset        ... and {r.Presets.Count - 8} more");

            if (r.LooksLikeAStub)
                Console.WriteLine(
                    "      !             this looks like firmware advertising PTZ it has no motor for: a position\n" +
                    "                    pinned at the origin, no move status, and a clock at the epoch. That is a\n" +
                    "                    hint and not a verdict - only a real move settles it.");

            foreach (var p in r.Problems)
                Console.WriteLine($"      !             {p}");
        }

        // ---- what the fleet can do, and what it is allowed to ---------------------------
        //
        // Capability and consent apart, always, the same way the audio survey reports them. What a
        // camera CAN do is hardware and is not the site's decision; what it MAY do is entirely the
        // site's, and one number covering both is how somebody reads "four cameras move" as "four
        // cameras are armed".

        var onvif = reports.Count(r => r.Via is PtzVia.Onvif);
        var native = reports.Count(r => r.Via is PtzVia.Reolink);
        var enabled = reports.Count(r => r.Enabled);

        Console.WriteLine($"\n  can be moved      {onvif + native} of {reports.Count} - " +
                          $"{onvif} over ONVIF, {native} over the camera's own API");
        Console.WriteLine($"  switched on       {enabled} of {reports.Count}");

        if (reports.Any(r => r.Via is PtzVia.Reolink))
            Console.WriteLine("""

                    Some of these answered on their own API and NOT on ONVIF - they have a motor
                    their ONVIF does not mention at all. Which transport a camera takes is decided
                    by asking it, never by its model name, so a firmware update that adds a proper
                    ONVIF PTZ service is picked up without anybody editing a list.
                    """);

        Console.WriteLine("""

                    Every line above is what the CAMERA says. Neither protocol offers a way to ask
                    whether a motor actually turns, and this fleet has met that gap in both
                    directions at once - a fixed dome advertising every ONVIF axis it has, and four
                    real PTZ domes advertising none.

                    What settles it is moving one and looking:

                        ptz <camera> --move left --for 1

                    That points a live security camera somewhere else and leaves it there, so it is
                    off by default and per camera:

                        config set <camera> ptzControl true

                    How far one press moves it is the other per-camera setting. 5 of 10 is the
                    built-in and is what every move did before the setting existed; 1 is the
                    gentlest nudge this will send:

                        config set <camera> ptzPower 3
                    """);

        return 0;
    }

    // ---------------------------------------------------------------- moving

    private static async Task<int> MoveAsync(
        OpenTrueViewConfig config, CameraConfig cam, string where, double? speed, int? power,
        double seconds, CancellationToken ct)
    {
        if (!Enum.TryParse<PtzDirection>(where, ignoreCase: true, out var direction))
        {
            Console.Error.WriteLine($"'{where}' is not a direction. Try: left, right, up, down, in, out.");
            return 1;
        }

        if (CameraPtz.RefuseMove(config, cam, atAConsole: true) is { } refusal)
        {
            Console.Error.WriteLine(refusal.Reason);
            return 1;
        }

        var hold = TimeSpan.FromSeconds(seconds);

        if (hold > CameraPtz.LongestNudge)
        {
            Console.WriteLine(
                $"  {seconds:0.#}s is longer than one nudge may run; it will move for " +
                $"{CameraPtz.LongestNudge.TotalSeconds:0.#}s and stop.");
            hold = CameraPtz.LongestNudge;
        }

        // What was ASKED for. What it becomes is printed afterwards, because it depends on the
        // transport and the transport is not known until the move is under way.
        var asked = speed is { } s
            ? $"at {s:0.##} (a raw speed, sent as typed)"
            : $"at power {power ?? config.PtzPowerFor(cam)} of {PtzPower.Highest}" +
              (power is null ? " - this camera's own setting" : "");

        Console.WriteLine($"  {cam.Id} {cam.Name}: {direction.ToString().ToLowerInvariant()} " +
                          $"{asked} for up to {hold.TotalSeconds:0.#}s");

        try
        {
            var result = await CameraPtz.NudgeAsync(
                config, cam, direction, speed, power, hold, Actor.AtTheConsole(), ct);

            Console.WriteLine($"  moved and stopped, {result.Took.TotalSeconds:0.0}s end to end.");
            Console.WriteLine($"  it went out as {result.Effort.Describe}");

            // Said at the moment it happens rather than left in the documentation. A power below
            // this transport's measured floor is the one case where what the camera was told is
            // not what was typed, and somebody tuning a camera by pressing and looking needs to
            // know that the number stopped being the variable.
            if (result.Effort.Adjusted)
                Console.WriteLine($"""

                      Powers below {PtzPower.PowerOf(PtzPower.ReolinkPanFloor)} pan this camera no faster, because it
                      ignores a slow pan outright - accepted, answered, and not a degree of
                      movement. They shorten the nudge instead, so a lower power is still a
                      smaller move. Tilt and zoom have no such floor.
                    """);

            Console.WriteLine("""

                  Whether the picture changed is the only thing that says this camera has a motor.
                  Look at it. A camera that took the command and did not move is a state this
                  fleet's cameras have been in for four other settings.
                """);
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"  refused: {ex.Message}");
            return 1;
        }
    }

    private static async Task<int> GotoAsync(
        OpenTrueViewConfig config, CameraConfig cam, string preset, CancellationToken ct)
    {
        if (CameraPtz.RefuseMove(config, cam, atAConsole: true) is { } refusal)
        {
            Console.Error.WriteLine(refusal.Reason);
            return 1;
        }

        Console.WriteLine($"  {cam.Id} {cam.Name}: going to preset {preset}");

        try
        {
            await CameraPtz.GotoPresetAsync(config, cam, preset, Actor.AtTheConsole(), ct);
            Console.WriteLine("  sent. A preset lands somewhere definite, which a timed nudge does not.");
            return 0;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine($"  refused: {ex.Message}");
            return 1;
        }
    }

    // ---------------------------------------------------------------- args

    private static string? Flag(string[] args, string name)
    {
        var i = Array.FindIndex(args, a => a.Equals(name, StringComparison.OrdinalIgnoreCase));
        return i >= 0 && i + 1 < args.Length && !args[i + 1].StartsWith('-') ? args[i + 1] : null;
    }

    private static double? Number(string[] args, string name) =>
        double.TryParse(Flag(args, name), System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : null;

    private static string Show(double? v) =>
        v is null ? "?" : v.Value.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    private static string Clip(string s, int width) =>
        s.Length <= width ? s : s[..(width - 1)] + "…";
}

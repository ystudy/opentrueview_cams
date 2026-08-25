namespace OpenTrueView.Probe;

/// <summary>
/// <c>audio [camera]</c> - what this fleet can do with sound, asked of the cameras.
///
/// <para>The two halves are deliberately reported apart, because they are separate decisions with
/// separate costs. <b>Listening</b> is a per-camera opt-in this site already owns and has switched
/// off everywhere; <b>talking</b> is hardware, and no amount of code makes it possible on a camera
/// with nothing to play sound through.</para>
/// </summary>
public static class AudioCommand
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct = default)
    {
        var config = OpenTrueViewConfig.Load();

        var which = args.Length > 1 && !args[1].StartsWith('-') ? args[1] : null;
        var raw = args.Contains("--sdp");

        if (which is not null && config.Find(which) is null)
        {
            Console.Error.WriteLine($"No camera '{which}'. Try 'config list'.");
            return 1;
        }

        var cameras = which is null
            ? config.Cameras.Where(c => c.Enabled).ToList()
            : [config.Find(which)!];

        if (raw)
        {
            foreach (var cam in cameras) await CameraAudio.DumpAsync(cam, ct);
            return 0;
        }

        Console.WriteLine($"  {cameras.Count} camera(s) - asking each one what it will send and what it will accept\n");

        var reports = new List<CameraAudioReport>();

        // Sequential on purpose. Every camera here is already carrying sessions from the recorder
        // and from Blue Iris, and a survey that opened fourteen connections at once to answer a
        // question nobody is waiting on would be spending the fleet's session budget for speed.
        foreach (var cam in cameras)
        {
            if (ct.IsCancellationRequested) break;
            reports.Add(await CameraAudio.InspectAsync(config, cam, ct));
        }

        Console.WriteLine("  camera    name              microphone                                    speaker   talk back");
        Console.WriteLine("  --------  ----------------  --------------------------------------------  --------  ---------");

        foreach (var r in reports)
        {
            var mic = r.Inbound.Count == 0
                ? "none"
                : string.Join(", ", r.Inbound
                    .GroupBy(t => t.Summary)
                    .Select(g => $"{g.Key} [{string.Join("+", g.Select(t => t.Tier))}]"));

            var speaker = r.OutputsUnknown is not null ? "?"
                : r.Outputs.Count == 0 ? "none"
                : r.Outputs.Count.ToString();

            Console.WriteLine(
                $"  {r.Camera,-8}  {Clip(r.Name, 16),-16}  {Clip(mic, 44),-44}  {speaker,-8}  " +
                (r.CanTalk ? "YES"
                 : r.Backchannel && r.OutputsUnknown is not null ? "maybe"
                 : r.Backchannel ? "no speaker"
                 : "no"));
        }

        // ---- the detail, only where there is something to say --------------------------

        foreach (var r in reports.Where(r => r.BackchannelDetail is not null
                                          || r.OutputsUnknown is not null
                                          || r.Problems.Count > 0))
        {
            Console.WriteLine($"\n  {r.Camera}  {r.Name}");

            if (r.BackchannelDetail is not null)
                Console.WriteLine($"      backchannel   {r.BackchannelDetail}");

            if (r.OutputsUnknown is not null)
                Console.WriteLine($"      speaker       {r.OutputsUnknown}");

            foreach (var p in r.Problems)
                Console.WriteLine($"      !             {p}");
        }

        // ---- the two answers, said in words --------------------------------------------

        var canListen = reports.Count(r => r.CanListen);
        var understood = reports.Count(r => r.Inbound.Any(t => t.Understood));
        var recording = reports.Count(r => r.Recording);
        var canTalk = reports.Count(r => r.CanTalk);
        var speakers = reports.Count(r => r.Outputs.Count > 0);
        var backchannels = reports.Count(r => r.Backchannel);

        Console.WriteLine($"\n  listening   {canListen} of {reports.Count} camera(s) offer a microphone track, " +
                          $"{understood} in a format this can record.");
        Console.WriteLine($"              {recording} are switched on. It is per camera and off by default, " +
                          "because several states are");
        Console.WriteLine("              two-party consent and a lobby desk is not the same decision as a car park.");

        if (recording < canListen)
            Console.WriteLine($"              Switch one on with:  config set <camera> recordAudio true");

        Console.WriteLine($"\n  talking     {canTalk} of {reports.Count} camera(s) could be talked through - " +
                          $"{speakers} have a speaker, {backchannels} offer a backchannel.");

        if (canTalk == 0)
            Console.WriteLine("              Both halves have to be yes, and they are asked separately: a camera can\n" +
                              "              have a socket for a speaker nobody fitted, or take audio only over its\n" +
                              "              own HTTP API rather than over RTSP.");

        return 0;
    }

    private static string Clip(string s, int width) =>
        s.Length <= width ? s : s[..(width - 1)] + "…";
}

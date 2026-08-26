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

        // ---- what the fleet can do, and what it is doing -------------------------------
        //
        // Capability and consent are reported apart, always. What a camera CAN do is hardware and
        // is not the site's decision; what it MAY do is entirely the site's, and folding the two
        // into one number is how somebody reads "five cameras talk" as "five cameras are armed".

        var canListen = reports.Count(r => r.CanListen);
        var canTalk = reports.Count(r => r.CanTalk);
        var canIntercom = reports.Count(r => r.CanIntercom);
        var speakers = reports.Count(r => r.Outputs.Count > 0);
        var backchannels = reports.Count(r => r.Backchannel);

        var recording = reports.Count(r => r.Recording);
        var listening = reports.Count(r => r.Listening);
        var talking = reports.Count(r => r.Talking);

        Console.WriteLine($"\n  can listen    {canListen} of {reports.Count} offer a microphone; " +
                          $"{reports.Count(r => r.Inbound.Any(t => t.Understood))} in a format this understands");
        Console.WriteLine($"  can talk      {canTalk} - {speakers} have a speaker AND " +
                          $"{backchannels} offer a backchannel, and it takes both");

        if (canIntercom > 0)
            Console.WriteLine($"  can do both   {canIntercom} could be an intercom - heard and answered on the " +
                              "one camera, which is what a doorbell is:\n" +
                              "                " +
                              string.Join(", ", reports.Where(r => r.CanIntercom).Select(r => $"{r.Camera} {r.Name}")));

        Console.WriteLine($"\n  switched on   recording {recording}, listening {listening}, talking {talking} " +
                          $"of {reports.Count}");
        Console.WriteLine("                Three switches because they are three different acts. Recording KEEPS");
        Console.WriteLine("                what was heard on the retention clock; listening plays it once and keeps");
        Console.WriteLine("                nothing; talking puts a sound INTO the room. Several states are two-party");
        Console.WriteLine("                consent, so each is per camera, off by default, with no site default.");

        // Printed for a camera that can actually do the thing, and never for one that cannot -
        // advice to switch on a speaker that is not fitted is advice somebody follows and then
        // spends an afternoon on.
        var toArm = reports.FirstOrDefault(r => r.CanIntercom && !(r.Listening && r.Talking))
                 ?? reports.FirstOrDefault(r => r.CanListen && !r.Listening);

        if (toArm is not null)
        {
            Console.WriteLine($"\n                config set {toArm.Camera} listenAudio true    hear it");

            if (toArm.CanTalk)
                Console.WriteLine($"                config set {toArm.Camera} talkAudio true      answer it");

            Console.WriteLine($"                config set {toArm.Camera} recordAudio true    and keep what it heard");
        }

        return 0;
    }

    private static string Clip(string s, int width) =>
        s.Length <= width ? s : s[..(width - 1)] + "…";
}

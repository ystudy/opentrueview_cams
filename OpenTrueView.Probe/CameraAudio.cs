namespace OpenTrueView.Probe;

/// <summary>What one tier of one camera offers in the way of sound, read off the wire.</summary>
public sealed record AudioTrackFacts(string Tier, string Codec, int Rate, int Channels, string? Direction)
{
    /// <summary>Whether this project can turn those packets into MP4 samples today.</summary>
    public bool Understood { get; init; }

    public string Summary =>
        $"{Codec} {Rate} Hz" + (Channels > 1 ? $", {Channels} ch" : "") +
        (Direction is null ? "" : $", {Direction}");
}

/// <summary>Whether a camera can be listened to, and whether it can be talked through.</summary>
public sealed record CameraAudioReport(string Camera, string Name, string Host)
{
    /// <summary>Microphone tracks the camera offers, per tier. Empty means it sends no sound.</summary>
    public List<AudioTrackFacts> Inbound { get; init; } = [];

    /// <summary>Speakers, or sockets for one. Empty means talkback is impossible on this camera.</summary>
    public IReadOnlyList<AudioOutput> Outputs { get; init; } = [];

    /// <summary>Why the outputs are unknown rather than absent, when they are.</summary>
    public string? OutputsUnknown { get; init; }

    /// <summary>
    /// Whether the camera offered a backchannel media section when asked for one. This is the
    /// answer that decides talkback, and it is measured rather than inferred from a model name.
    /// </summary>
    public bool Backchannel { get; init; }

    /// <summary>What the camera said when asked - the status code, or the section it added.</summary>
    public string? BackchannelDetail { get; init; }

    /// <summary>
    /// Every format the backchannel offered. A menu rather than a format: cam-24 lists thirty-one
    /// and expects the client to pick. Which one to send is a decision with real consequences -
    /// L16 at 64 kHz is a megabit of uncompressed audio from a phone - so it is made where the
    /// sending happens and not here.
    /// </summary>
    public IReadOnlyList<SdpFormat> BackchannelFormats { get; init; } = [];

    /// <summary>Whether this site has opted this camera in to recording its microphone.</summary>
    public bool Recording { get; init; }

    /// <summary>Whether somebody may listen to it live.</summary>
    public bool Listening { get; init; }

    /// <summary>Whether somebody may talk through it.</summary>
    public bool Talking { get; init; }

    /// <summary>
    /// Whether this camera could be a doorbell: heard and answered, both at once.
    ///
    /// <para>Reported because it is the pattern people actually recognise, and because it is the
    /// one that needs <b>both</b> a microphone and a speaker on the same unit - which is not
    /// implied by either half. cam-21 can be talked through and has no microphone at all, so it
    /// can announce and can never answer.</para>
    /// </summary>
    public bool CanIntercom => CanTalk && CanListen;

    /// <summary>Anything that went wrong on the way to the answers above.</summary>
    public List<string> Problems { get; init; } = [];

    public bool CanListen => Inbound.Count > 0;
    public bool CanTalk => Backchannel && Outputs.Count > 0;
}

/// <summary>
/// The sound survey: what each camera will send us, and what it will accept from us.
///
/// <para><b>It exists because nothing had ever asked.</b> This project could record a camera's
/// microphone from the day audio was built, and the fleet's inbound tracks were surveyed once on
/// the wire - but the other direction had never been put to a camera at all, and "these cameras
/// probably have no speaker" is exactly the kind of assumption this fleet has punished repeatedly.
/// A talkback feature written against it would be a week of work aimed at hardware that may not
/// exist.</para>
///
/// <para><b>Two independent questions, and both have to be yes.</b> An ONVIF audio output says the
/// camera has something to play sound through; an RTSP backchannel says it will accept sound over
/// the protocol we already speak. A camera can have the first and not the second - some vendors
/// only take audio over their own HTTP API - and the second without the first would be a camera
/// advertising a socket for a speaker nobody fitted. So both are asked and both are reported,
/// separately, and <see cref="CameraAudioReport.CanTalk"/> is the conjunction.</para>
///
/// <para><b>Nothing is inferred from an absence.</b> The backchannel is asked for with a
/// <c>Require</c> header precisely so a camera which has none must answer 551 rather than
/// silently returning its ordinary SDP. And the plain DESCRIBE is taken first and diffed against
/// the second, so "the backchannel is the section that appeared" needs no opinion about which SDP
/// direction attribute ONVIF chose - which is genuinely easy to get backwards.</para>
/// </summary>
public static class CameraAudio
{
    /// <summary>
    /// Long enough for a DESCRIBE on the slowest camera here - `.45` drops about one device call
    /// in three - and short enough that fourteen cameras is not a coffee break. No SETUP and no
    /// PLAY, so this costs the camera a connection and not a session slot.
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(12);

    public static async Task<CameraAudioReport> InspectAsync(
        OpenTrueViewConfig config, CameraConfig cam, CancellationToken ct = default)
    {
        var problems = new List<string>();
        var inbound = new List<AudioTrackFacts>();

        var report = new CameraAudioReport(cam.Id, cam.Name, cam.Host)
        {
            Recording = config.AudioEnabledFor(cam),
            Listening = config.ListenEnabledFor(cam),
            Talking = config.TalkEnabledFor(cam),
            Problems = problems,
            Inbound = inbound
        };

        var pass = cam.Password.Reveal(problems.Add);

        if (pass is null)
        {
            problems.Add("this camera's password could not be read, so nothing below could be asked");
            return report;
        }

        // ---- what it will send us, per tier, because they differ ------------------------
        //
        // Per tier and not once: on this fleet cam-22 offers audio on its main stream and none on
        // its substream, so a survey that asked one tier would report that camera as silent or as
        // fitted depending on which tier it happened to pick. Which tier a listener gets is which
        // tier they are watching.

        foreach (var (tier, profile) in new[] { ("substream", cam.View), ("main", cam.Record) })
        {
            if (profile is not { Uri.Length: > 0 }) continue;

            // One profile spelled twice is one question, not two.
            if (tier == "main" && cam.View?.Uri == profile.Uri) continue;

            try
            {
                foreach (var media in await DescribeAsync(profile.Uri, cam.Username, pass, false, ct))
                {
                    if (!media.IsAudio) continue;

                    inbound.Add(new AudioTrackFacts(
                        tier, media.Codec ?? "?", media.ClockRate, media.Channels, media.Direction)
                    {
                        // Asked of the real chooser rather than by matching codec names here, so
                        // this cannot come to disagree with what the recorder would actually do.
                        Understood = AudioDepacketiser.For(media) is not null
                    });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                problems.Add($"{tier}: {ex.Message}");
            }
        }

        // ---- whether it has anything to play sound through ------------------------------

        try
        {
            var onvif = new OnvifDevice(
                cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

            await onvif.ResolveServicesAsync(ct);
            report = report with { Outputs = await onvif.GetAudioOutputsAsync(ct) };
        }
        catch (SoapFaultException fault)
        {
            // A camera without the feature faults rather than returning an empty list, and that
            // is a clean no rather than a failure - said in its own words, so a fault that means
            // something else is not quietly read as "no speaker".
            report = report with { OutputsUnknown = $"the camera refused the question: {fault.Message}" };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            report = report with { OutputsUnknown = ex.Message };
        }

        // ---- whether it will let us push sound back -------------------------------------

        var talkTo = cam.Record ?? cam.View;

        if (talkTo is { Uri.Length: > 0 })
        {
            // What that same URI offers without asking for a backchannel, so the comparison is
            // against the same tier rather than against the whole fleet-wide count.
            var tierAsked = cam.View?.Uri == talkTo.Uri ? "substream" : "main";
            var before = inbound.Count(t => t.Tier == tierAsked);

            try
            {
                var media = await DescribeAsync(talkTo.Uri, cam.Username, pass, true, ct);
                var audio = media.Where(m => m.IsAudio).ToList();

                if (audio.Count > before)
                {
                    var added = audio[^1];

                    report = report with
                    {
                        Backchannel = true,
                        BackchannelFormats = added.Formats,
                        BackchannelDetail =
                            (added.Formats.Count == 0
                                ? "offers a section naming no usable format"
                                : added.Formats.Count == 1
                                    ? $"offers {added.Formats[0].Summary}"
                                    : $"offers {added.Formats.Count} formats, " +
                                      $"{string.Join(", ", added.Formats.Take(4).Select(f => f.Summary))}" +
                                      (added.Formats.Count > 4 ? ", ..." : "")) +
                            (added.Direction is null ? "" : $" ({added.Direction})")
                    };
                }
                else
                {
                    // Accepting the Require header and adding nothing is a third answer, and it is
                    // the ambiguous one: the camera claims to understand backchannel and offers
                    // none. Reported as itself rather than rounded to no.
                    report = report with
                    {
                        BackchannelDetail = "it accepted the request and offered no extra audio section"
                    };
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                report = report with { BackchannelDetail = ex.Message };
            }
        }

        return report;
    }

    /// <summary>
    /// The raw SDP a camera answers with when asked for a backchannel, printed as it arrived.
    ///
    /// <para>A diagnostic rather than a report, and it earned its place immediately: cam-24
    /// answered the survey with a backchannel section carrying no codec name and no rate, which
    /// is either a camera declaring a static payload type and no rtpmap - legal, and something
    /// this parser had never had to handle - or a section shaped in some way nobody had seen.
    /// Reading the bytes is the only way to tell those apart.</para>
    /// </summary>
    public static async Task DumpAsync(CameraConfig cam, CancellationToken ct = default)
    {
        var pass = cam.Password.Reveal(w => Console.WriteLine($"  ! {w}"));
        if (pass is null) { Console.WriteLine($"  {cam.Id}: password unreadable"); return; }

        var uri = (cam.Record ?? cam.View)?.Uri;
        if (uri is null) { Console.WriteLine($"  {cam.Id}: no stream"); return; }

        Console.WriteLine($"\n===== {cam.Id} {cam.Name} - DESCRIBE with the backchannel Require header =====\n");

        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);

        using var client = new RtspClient(new Uri(uri), cam.Username, pass, keepalive: false);
        await client.ConnectAsync(limit.Token);

        try
        {
            Console.WriteLine(await client.DescribeBodyAsync(limit.Token, backchannel: true));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.WriteLine($"  refused: {ex.Message}");
        }
        finally { await client.TeardownAsync(CancellationToken.None); }
    }

    private static async Task<List<SdpMedia>> DescribeAsync(
        string uri, string? user, string pass, bool backchannel, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(Patience);

        // Keepalive off: nothing here reaches PLAY, so there is no session to keep alive and the
        // loop would outlive the question.
        using var client = new RtspClient(new Uri(uri), user, pass, keepalive: false);

        await client.ConnectAsync(limit.Token);

        try { return await client.DescribeAsync(limit.Token, backchannel); }
        finally { await client.TeardownAsync(CancellationToken.None); }
    }
}

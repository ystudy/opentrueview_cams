namespace OpenTrueView.Probe;

/// <summary>
/// One payload type a media section offers, resolved through its rtpmap.
///
/// <para>Video sections and microphone tracks offer exactly one of these, which is why nothing
/// here needed the idea until now. A <b>backchannel</b> offers a menu: cam-24 lists
/// <b>thirty-one</b> - L16, PCMA, PCMU, G.726 and AAC at five rates each - and expects the client
/// to pick one and send that payload type. A reader that keeps only the last rtpmap it sees ends
/// up on whichever entry the camera happened to print last, and on that camera the last five are
/// <c>a=rtpmap:122 /0</c> padding with no encoding name and no rate at all.</para>
/// </summary>
public sealed record SdpFormat(int PayloadType, string? Codec, int ClockRate, int Channels = 1)
{
    /// <summary>Whether this entry names something. The <c>/0</c> padding does not.</summary>
    public bool IsUsable => !string.IsNullOrWhiteSpace(Codec) && ClockRate > 0;

    public string Summary => $"{Codec ?? "?"}/{ClockRate}" + (Channels > 1 ? $"/{Channels}" : "");
}

/// <summary>
/// One media section of an SDP body. We care about very little of SDP - the codec, its
/// clock rate, the control URL to SETUP, and the out-of-band parameter sets, which are the
/// only way to know how to decode the first frames before an in-band SPS arrives.
/// </summary>
public sealed record SdpMedia(
    string Kind,
    int PayloadType,
    string? Codec,
    int ClockRate,
    string? Control,
    IReadOnlyList<byte[]> ParameterSets)
{
    public bool IsVideo => Kind.Equals("video", StringComparison.OrdinalIgnoreCase);
    public bool IsAudio => Kind.Equals("audio", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Channel count from the rtpmap, e.g. <c>PCMA/8000/2</c>. Absent means one, per RFC 4566.
    /// </summary>
    public int Channels { get; init; } = 1;

    /// <summary>
    /// The whole fmtp line, unparsed.
    ///
    /// <para>Video never needed it - the parameter sets are pulled out and nothing else in that
    /// line matters. AAC does: RFC 3640 puts the AU header layout (<c>sizelength</c>,
    /// <c>indexlength</c>, <c>indexdeltalength</c>) and the AudioSpecificConfig (<c>config</c>)
    /// there, and without them the payload cannot be split into access units at all.</para>
    /// </summary>
    public string? Fmtp { get; init; }

    /// <summary>One value from the fmtp line, or null.</summary>
    public string? FmtpValue(string key)
    {
        if (Fmtp is null) return null;

        foreach (var part in Fmtp.Split(';', StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;
            if (part[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return part[(eq + 1)..].Trim();
        }

        return null;
    }

    /// <summary>
    /// The direction attribute on this media section - <c>sendonly</c>, <c>recvonly</c>,
    /// <c>sendrecv</c> - or null where the camera stated none.
    ///
    /// <para>Video never needed it, because a camera that offers video is offering to send it.
    /// It matters for audio and only for audio: an ONVIF <b>backchannel</b> - the track a client
    /// pushes voice up to a camera's speaker - appears as an extra audio section carrying one of
    /// these, and it is the only thing in the SDP that distinguishes it from the microphone track
    /// sitting next to it. Which spelling means which way round is genuinely easy to get
    /// backwards, so nothing here interprets it: it is reported, and the backchannel is detected
    /// by asking twice and diffing, which cannot be got backwards.</para>
    /// </summary>
    public string? Direction { get; init; }

    /// <summary>
    /// Every payload type this section offers, in the order the <c>m=</c> line lists them - which
    /// RFC 4566 makes the offerer's order of preference.
    ///
    /// <para><see cref="Codec"/> and the fields beside it are the <b>first usable</b> entry, which
    /// is the same answer as before for every section that offers one format, and a correct answer
    /// instead of a junk one for a backchannel that offers thirty. Choosing <i>which</i> of a menu
    /// to actually send is not a parsing decision and is deliberately not made here.</para>
    /// </summary>
    public IReadOnlyList<SdpFormat> Formats { get; init; } = [];

    public string Summary => $"{Codec ?? "?"} {ClockRate} Hz" + (Channels > 1 ? $", {Channels} ch" : "");
}

/// <summary>
/// A deliberately small SDP reader. Cameras emit a narrow, boring subset of RFC 4566 and
/// parsing it by hand keeps the NuGet list empty, in line with the project's licence rules.
/// </summary>
public static class Sdp
{
    public static List<SdpMedia> Parse(string body)
    {
        var media = new List<SdpMedia>();

        string? kind = null;
        var offered = new List<int>();                  // the m= line's payload types, in order
        var maps = new Dictionary<int, SdpFormat>();    // what each rtpmap said about one of them
        string? control = null;
        string? fmtp = null;
        string? direction = null;
        var paramSets = new List<byte[]>();
        string? sessionControl = null;

        void Flush()
        {
            if (kind is null) return;

            // Resolved in the m= line's order, which RFC 4566 makes the offerer's preference.
            // An entry with no rtpmap falls back to the RFC 3551 static table - that is not a
            // contradiction of the rule below it, which says an rtpmap beats the table; here
            // there is no rtpmap to beat it with, and the table is the only thing that knows.
            var formats = new List<SdpFormat>();

            foreach (var pt in offered)
            {
                if (maps.TryGetValue(pt, out var mapped))
                {
                    if (mapped.IsUsable) formats.Add(mapped);
                }
                else if (Static(pt) is { } known) formats.Add(known);
            }

            var primary = formats.FirstOrDefault();

            media.Add(new SdpMedia(
                kind,
                primary?.PayloadType ?? (offered.Count > 0 ? offered[0] : -1),
                primary?.Codec,
                primary?.ClockRate ?? 90000,
                control ?? sessionControl,
                paramSets)
            {
                Channels = primary?.Channels ?? 1,
                Fmtp = fmtp,
                Direction = direction,
                Formats = formats
            });

            kind = null;
            offered = [];
            maps = [];
            control = null; fmtp = null; direction = null;
            paramSets = [];
        }

        foreach (var raw in body.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length < 2 || line[1] != '=') continue;

            var value = line[2..];

            switch (line[0])
            {
                case 'm':
                    Flush();
                    // "audio 0 RTP/AVP 97 100 101 8 0" - every format after the transport, not
                    // just the first. A backchannel puts its whole menu here.
                    var mp = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    kind = mp.Length > 0 ? mp[0] : "?";

                    for (var i = 3; i < mp.Length; i++)
                        if (int.TryParse(mp[i], out var pt)) offered.Add(pt);
                    break;

                case 'a':
                    if (value.StartsWith("rtpmap:", StringComparison.OrdinalIgnoreCase))
                    {
                        // "rtpmap:96 H265/90000"
                        var rest = value["rtpmap:".Length..];
                        var sp = rest.IndexOf(' ');
                        if (sp > 0 && int.TryParse(rest[..sp].Trim(), out var mappedPt))
                        {
                            var enc = rest[(sp + 1)..].Split('/');
                            var name = enc[0].Trim();
                            var rate = 0;
                            var chans = 1;

                            // The rate on the rtpmap wins over anything implied by the payload
                            // type, always. cam-23 on this fleet declares payload type 0 at
                            // 16000 Hz, and RFC 3551 defines type 0 as PCMU at 8000 - so a
                            // reader taking the rate from the static type would write that
                            // camera's audio at half speed with nothing complaining. Same shape
                            // as Media1 reporting an H.265 encoder as H264, and the same rule:
                            // what the camera says it is about to send beats what a table says
                            // it must be.
                            if (enc.Length > 1 && int.TryParse(enc[1], out var cr)) rate = cr;
                            if (enc.Length > 2 && int.TryParse(enc[2], out var ch) && ch > 0) chans = ch;

                            maps[mappedPt] = new SdpFormat(mappedPt, name, rate, chans);
                        }
                    }
                    else if (value.StartsWith("control:", StringComparison.OrdinalIgnoreCase))
                    {
                        var c = value["control:".Length..].Trim();
                        if (kind is null) sessionControl = c; else control = c;
                    }
                    else if (value.StartsWith("fmtp:", StringComparison.OrdinalIgnoreCase))
                    {
                        // Kept whole as well as mined for parameter sets: AAC needs the rest of
                        // it, and a second pass over a string is cheaper than a second parser.
                        var f = value["fmtp:".Length..].Trim();
                        var sp2 = f.IndexOf(' ');
                        fmtp = sp2 > 0 ? f[(sp2 + 1)..].Trim() : f;

                        ReadParameterSets(value, paramSets);
                    }
                    else if (value.Equals("sendonly", StringComparison.OrdinalIgnoreCase)
                          || value.Equals("recvonly", StringComparison.OrdinalIgnoreCase)
                          || value.Equals("sendrecv", StringComparison.OrdinalIgnoreCase)
                          || value.Equals("inactive", StringComparison.OrdinalIgnoreCase))
                    {
                        direction = value.ToLowerInvariant();
                    }
                    break;
            }
        }

        Flush();
        return media;
    }

    /// <summary>
    /// The RFC 3551 static payload types, for a section that offers one and describes it with no
    /// rtpmap - which is legal, and which cam-24's backchannel menu relies on for PCMU and PCMA.
    ///
    /// <para>This does not weaken the rule stated at the rtpmap above. That rule is that a camera's
    /// own rtpmap beats the table when the two disagree, and it stays: this is consulted only for a
    /// payload type the camera declared and then said nothing else about.</para>
    /// </summary>
    private static SdpFormat? Static(int pt) => pt switch
    {
        0  => new SdpFormat(0,  "PCMU", 8000),
        3  => new SdpFormat(3,  "GSM",  8000),
        4  => new SdpFormat(4,  "G723", 8000),
        5  => new SdpFormat(5,  "DVI4", 8000),
        6  => new SdpFormat(6,  "DVI4", 16000),
        7  => new SdpFormat(7,  "LPC",  8000),
        8  => new SdpFormat(8,  "PCMA", 8000),
        9  => new SdpFormat(9,  "G722", 8000),
        10 => new SdpFormat(10, "L16",  44100, 2),
        11 => new SdpFormat(11, "L16",  44100),
        14 => new SdpFormat(14, "MPA",  90000),
        15 => new SdpFormat(15, "G728", 8000),
        18 => new SdpFormat(18, "G729", 8000),
        26 => new SdpFormat(26, "JPEG", 90000),
        31 => new SdpFormat(31, "H261", 90000),
        32 => new SdpFormat(32, "MPV",  90000),
        33 => new SdpFormat(33, "MP2T", 90000),
        34 => new SdpFormat(34, "H263", 90000),
        _  => null
    };

    /// <summary>
    /// H.264 carries its parameter sets in one comma-separated "sprop-parameter-sets"; H.265
    /// splits them across sprop-vps / sprop-sps / sprop-pps. Both are base64 of raw NAL units.
    /// Order matters for the fMP4 sample entry, so VPS is read before SPS before PPS.
    /// </summary>
    private static void ReadParameterSets(string fmtp, List<byte[]> into)
    {
        foreach (var part in fmtp.Split(';', StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=');
            if (eq <= 0) continue;

            var key = part[..eq].Trim();
            var val = part[(eq + 1)..].Trim();

            var isSet = key.EndsWith("sprop-parameter-sets", StringComparison.OrdinalIgnoreCase)
                     || key.EndsWith("sprop-vps", StringComparison.OrdinalIgnoreCase)
                     || key.EndsWith("sprop-sps", StringComparison.OrdinalIgnoreCase)
                     || key.EndsWith("sprop-pps", StringComparison.OrdinalIgnoreCase);
            if (!isSet) continue;

            foreach (var b64 in val.Split(',', StringSplitOptions.RemoveEmptyEntries))
            {
                try { into.Add(Convert.FromBase64String(b64.Trim())); }
                catch (FormatException) { /* a malformed sprop is not worth aborting the stream for */ }
            }
        }
    }
}

namespace OpenTrueView.Probe;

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
        var payloadType = -1;
        string? codec = null;
        var clockRate = 90000;
        var channels = 1;
        string? control = null;
        string? fmtp = null;
        var paramSets = new List<byte[]>();
        string? sessionControl = null;

        void Flush()
        {
            if (kind is null) return;

            media.Add(new SdpMedia(kind, payloadType, codec, clockRate, control ?? sessionControl, paramSets)
            {
                Channels = channels,
                Fmtp = fmtp
            });

            kind = null; payloadType = -1; codec = null; clockRate = 90000; channels = 1;
            control = null; fmtp = null;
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
                    // "video 0 RTP/AVP 96"
                    var mp = value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                    kind = mp.Length > 0 ? mp[0] : "?";
                    payloadType = mp.Length > 3 && int.TryParse(mp[3], out var pt) ? pt : -1;
                    break;

                case 'a':
                    if (value.StartsWith("rtpmap:", StringComparison.OrdinalIgnoreCase))
                    {
                        // "rtpmap:96 H265/90000"
                        var rest = value["rtpmap:".Length..];
                        var sp = rest.IndexOf(' ');
                        if (sp > 0)
                        {
                            var enc = rest[(sp + 1)..].Split('/');
                            codec = enc[0].Trim();

                            // The rate on the rtpmap wins over anything implied by the payload
                            // type, always. cam-23 on this fleet declares payload type 0 at
                            // 16000 Hz, and RFC 3551 defines type 0 as PCMU at 8000 - so a
                            // reader taking the rate from the static type would write that
                            // camera's audio at half speed with nothing complaining. Same shape
                            // as Media1 reporting an H.265 encoder as H264, and the same rule:
                            // what the camera says it is about to send beats what a table says
                            // it must be.
                            if (enc.Length > 1 && int.TryParse(enc[1], out var cr)) clockRate = cr;
                            if (enc.Length > 2 && int.TryParse(enc[2], out var ch) && ch > 0) channels = ch;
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
                    break;
            }
        }

        Flush();
        return media;
    }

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

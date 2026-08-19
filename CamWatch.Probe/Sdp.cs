namespace CamWatch.Probe;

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
        string? control = null;
        var paramSets = new List<byte[]>();
        string? sessionControl = null;

        void Flush()
        {
            if (kind is null) return;
            media.Add(new SdpMedia(kind, payloadType, codec, clockRate, control ?? sessionControl, paramSets));
            kind = null; payloadType = -1; codec = null; clockRate = 90000; control = null;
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
                            if (enc.Length > 1 && int.TryParse(enc[1], out var cr)) clockRate = cr;
                        }
                    }
                    else if (value.StartsWith("control:", StringComparison.OrdinalIgnoreCase))
                    {
                        var c = value["control:".Length..].Trim();
                        if (kind is null) sessionControl = c; else control = c;
                    }
                    else if (value.StartsWith("fmtp:", StringComparison.OrdinalIgnoreCase))
                    {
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

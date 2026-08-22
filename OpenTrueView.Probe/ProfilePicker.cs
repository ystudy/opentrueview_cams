namespace OpenTrueView.Probe;

public sealed record ProfileChoice(
    StreamProfile? Record,
    StreamProfile? View,
    List<string> Notes);

/// <summary>
/// Turns a camera's advertised profile list into the two streams OpenTrueView actually uses.
///
/// This exists because the obvious rule - "profile 0 is the main stream, profile 1 is the
/// substream" - is wrong on this fleet. Measured across fourteen cameras: the second profile
/// ranges from 1280x720 down to 320x240, and on several units the *third* profile is the
/// better live-wall stream. Choosing per camera is the only thing that works, so the choice
/// is made once here, at config time, and pinned into the file.
/// </summary>
public static class ProfilePicker
{
    /// <summary>
    /// Upper bound on a live-wall stream, in pixels. 1280x720 is already generous for one
    /// tile of a sixteen-up grid; the point of the substream is that decoding sixteen of them
    /// at once stays cheap.
    /// </summary>
    private const long ViewPixelCap = 1280L * 720;

    /// <summary>
    /// Below this, a stream is too coarse to be worth putting on a wall or running motion
    /// detection over. 640x360 is the line because that is what the four Reolinks manage and
    /// it works; the five cameras stuck at 352x240 or 320x240 fall under it - which is a fact
    /// about the fleet to report, not a reason to refuse.
    /// </summary>
    private const long ViewPixelFloor = 640L * 360;

    public static ProfileChoice Pick(IReadOnlyList<StreamProfile> profiles)
    {
        var notes = new List<string>();
        var usable = profiles.Where(p => !string.IsNullOrWhiteSpace(p.StreamUri)).ToList();

        if (usable.Count == 0)
            return new ProfileChoice(null, null, ["camera advertised no profile with an RTSP URL"]);

        // Record: the biggest picture available. Evidence comes off the main stream; that is
        // the whole point of the dual-stream design.
        var record = usable
            .OrderByDescending(p => Area(p))
            .ThenByDescending(p => p.Bitrate)
            .First();

        // View: the largest stream that still fits under the wall budget. Falling back to the
        // smallest available means a camera whose every profile is 4K still gets a view
        // stream - it just costs what it costs, and the note below says so.
        var candidates = usable.Where(p => !ReferenceEquals(p, record)).ToList();

        var view =
            candidates.Where(p => Area(p) <= ViewPixelCap).OrderByDescending(Area).FirstOrDefault()
            ?? candidates.OrderBy(Area).FirstOrDefault()
            ?? record;

        if (candidates.Count == 0)
            notes.Add("only one profile, so the live wall shares the main stream - expensive with several cameras");
        else if (Area(view) > ViewPixelCap)
            notes.Add($"no profile under {ViewPixelCap / 1000}k pixels; the view stream is {view.Width}x{view.Height}");
        else if (Area(view) < ViewPixelFloor)
            notes.Add($"best substream is only {view.Width}x{view.Height} - thin for the live wall, " +
                      "and too coarse for pixel-difference motion detection");

        // GOP is the number the whole pre-roll design turns on, and nothing in the surveyed
        // fleet complied. Worth saying at the moment the camera is added, while whoever is
        // installing it still has the camera's own web UI open.
        if (record.GovLength > 0 && record.FrameRate > 0)
        {
            var gopSeconds = record.GovLength / record.FrameRate;
            if (gopSeconds > 1.5)
                notes.Add($"record GOP is {gopSeconds:0.0}s, so pre-roll can overshoot by that much. " +
                          $"Set the camera's I-frame interval to {Math.Round(record.FrameRate)} " +
                          $"(1x its frame rate) in its own web UI.");
        }
        else
        {
            notes.Add("camera did not report a GOP length, so pre-roll accuracy is unknown until measured " +
                      $"- run 'stream {record.StreamUri}' to see the real keyframe spacing");
        }

        if (record.FrameRate is > 0 and < 6)
            notes.Add($"main stream runs at {record.FrameRate:0.#} fps - a person crossing the frame gives " +
                      "only a handful of samples, which is thin for identification");

        // Browser HEVC playback rides on hardware decode with no software fallback, so which
        // cameras can offer H.264 at all decides how much of the wall works on an old desktop.
        if (!usable.Any(p => p.Encoding?.Contains("264") == true))
            notes.Add("every profile is HEVC, so clients without hardware H.265 decode will need " +
                      "transcoding at the relay rather than an H.264 fallback stream");

        return new ProfileChoice(record, view, notes);
    }

    private static long Area(StreamProfile p) => (long)p.Width * p.Height;

    /// <summary>
    /// Removes credentials that a camera embedded in the stream URL it handed us.
    ///
    /// `.17` returns <c>rtsp://host/stream1?username=admin&amp;password=&lt;md5&gt;</c>, and that
    /// hash is what the camera accepts - so storing the URL verbatim puts a working credential
    /// in <c>opentrueview.json</c> in the clear and quietly defeats the DPAPI protection for that
    /// camera. Verified that `.17` streams perfectly well with the credentials stripped and
    /// ordinary RTSP Digest auth instead, which is what <see cref="RtspClient"/> does anyway.
    ///
    /// Also strips <c>user:pass@host</c> userinfo, which some firmware uses instead.
    /// </summary>
    public static string StripCredentials(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return "";
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return url;

        string[] secretParams = ["username", "password", "user", "pwd", "pass", "auth", "token"];

        var kept = uri.Query.TrimStart('?')
            .Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(pair => !secretParams.Contains(
                pair.Split('=', 2)[0], StringComparer.OrdinalIgnoreCase))
            .ToList();

        var builder = new UriBuilder(uri)
        {
            UserName = "",
            Password = "",
            Query = string.Join('&', kept)
        };

        // UriBuilder re-adds the default port; keep the URL as the camera wrote it otherwise.
        var result = builder.Uri.ToString();
        return result;
    }

    public static ProfileRef ToRef(StreamProfile p) => new()
    {
        Token = p.Token,
        Name = p.Name,
        Uri = StripCredentials(p.StreamUri),
        Codec = p.Encoding,
        Width = p.Width,
        Height = p.Height,
        Fps = p.FrameRate,
        GovLength = p.GovLength,
        Bitrate = p.Bitrate,
        EncoderToken = p.EncoderToken
    };
}

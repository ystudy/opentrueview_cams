using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>One reading of one camera's clock, as it was written down at the time.</summary>
public sealed record ClockSample
{
    /// <summary>This host's clock when the reading was taken. The reference for everything here.</summary>
    public DateTimeOffset At { get; init; }

    public string Camera { get; init; } = "";

    /// <summary>Camera UTC minus host UTC, in seconds. Positive means the camera is ahead.</summary>
    public double Drift { get; init; }

    /// <summary>
    /// What the camera's own <i>face</i> read against what ours did, in seconds - its local wall
    /// clock, which is the number burnt into the picture.
    ///
    /// <para>It is a separate field from <see cref="Drift"/> because on this fleet the two differ
    /// by an hour and answer different questions. A camera whose UTC is correct still shows the
    /// wrong time on screen if its zone or its daylight-saving flag is wrong, and most of this
    /// fleet is exactly that: the ONVIF daylight-saving flag double-counts against a zone string
    /// that already carries the rules, so setting UTC right leaves every overlay an hour behind
    /// until November. UTC is what says whether two angles line up; the face is what a reviewer is
    /// looking at.</para>
    /// </summary>
    public double? Face { get; init; }

    /// <summary>NTP or Manual, as the camera reported it. Kept because it explains the drift.</summary>
    public string Mode { get; init; } = "";

    public string? TimeZone { get; init; }

    [JsonIgnore]
    public TimeSpan DriftSpan => TimeSpan.FromSeconds(Drift);

    [JsonIgnore]
    public TimeSpan? FaceSpan => Face is { } f ? TimeSpan.FromSeconds(f) : null;
}

/// <summary>
/// What a camera's clock read at a moment, worked out from the readings around it.
/// </summary>
/// <param name="Drift">Camera minus host at that moment, or null when nothing covers it.</param>
/// <param name="From">The reading it came from.</param>
/// <param name="Gap">How far that reading is from the moment being asked about.</param>
/// <param name="Corrected">
/// True when the readings bracketing this moment disagree by more than <see
/// cref="ClockReading.Acceptable"/> - somebody corrected the clock in between, and which side of
/// the correction this moment fell on is not recorded anywhere.
/// </param>
public sealed record ClockEstimate(
    TimeSpan? Drift, ClockSample? From, TimeSpan Gap, bool Corrected)
{
    public static readonly ClockEstimate Unknown = new(null, null, TimeSpan.Zero, false);

    public bool Known => Drift is not null;

    /// <summary>
    /// What the camera's own screen read at that moment, against ours. This is the number that
    /// reconciles the page's clock with the overlay burnt into the picture; <see cref="Drift"/> is
    /// the one that says whether two cameras' footage lines up. See <see cref="ClockSample.Face"/>.
    /// </summary>
    public TimeSpan? Face => From?.FaceSpan;

    /// <summary>
    /// How much this is worth. It is a nearest-reading answer and never an interpolation, so the
    /// honest statement of confidence is how long ago that reading was taken and whether the clock
    /// is known to have moved since.
    /// </summary>
    public string Confidence => this switch
    {
        { Known: false } => "no reading covers this moment",
        { Corrected: true } => "the clock was corrected around this time - this is the nearer reading, "
                             + "but which side of the correction this moment fell on was not recorded",
        { Gap.TotalMinutes: < 60 } => $"measured {Describe(Gap)} from this moment",
        { Gap.TotalHours: < 36 } => $"nearest reading is {Describe(Gap)} away",
        _ => $"nearest reading is {Describe(Gap)} away - a clock can wander a long way in that time"
    };

    private static string Describe(TimeSpan gap) => gap switch
    {
        { TotalMinutes: < 1 } => "seconds",
        { TotalMinutes: < 90 } => $"{gap.TotalMinutes:0} min",
        { TotalHours: < 36 } => $"{gap.TotalHours:0.0} h",
        _ => $"{gap.TotalDays:0} days"
    };
}

/// <summary>
/// Every reading this site has taken of a camera's clock, kept so that footage can be placed
/// against the camera's own time long after the camera's clock has been corrected.
///
/// <para><b>Why a history rather than a reading.</b> <see cref="CameraClock.ReadAsync"/> answers
/// what a camera's clock says <i>now</i>. Footage is from <i>then</i>, and on this fleet those are
/// not close: three cameras were 3,130, 7,200 and 7,748 days out until 2026-08-20, so a clip
/// recorded the day before carries a burnt-in overlay reading 2018 or 2005. Showing today's
/// "under 1 s" beside it would not be an approximation - it would be a straightforward lie about
/// evidence. So a reading is written down when it is taken, and a question about a moment is
/// answered from the readings that existed around that moment.</para>
///
/// <para><b>It never interpolates, and that is the design rather than a simplification.</b> A
/// clock that is corrected does not slide from 7,748 days out to nothing - it steps, in one SOAP
/// call, at a moment nobody recorded to the second. Averaging across that step invents a drift the
/// camera never had, for every moment in between. So the answer is always the <i>nearest</i>
/// reading, and when the two readings either side of a moment disagree by more than five seconds
/// the estimate says so instead of choosing confidently.</para>
///
/// <para>Beside <c>opentrueview.json</c> with the accounts, the certificate and the event log, and for
/// the same reason: not under the footage root, because the footage root can move and this is a
/// record about the site rather than about a disk.</para>
/// </summary>
public static class ClockHistory
{
    /// <summary>
    /// How often an unchanged clock is worth writing down again. The health page reads clocks on
    /// every load, so without this a fleet check every minute would put fourteen identical lines a
    /// minute into the file - and a history nobody can read is not a history. A drift that has
    /// <i>moved</i> is never coalesced, however recent the last sample: see <see cref="Record"/>.
    /// </summary>
    public static readonly TimeSpan Coalesce = TimeSpan.FromHours(1);

    /// <summary>Two files, bounded, the same arrangement as the event log.</summary>
    public const long RollAtBytes = 2 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private static readonly Lock Gate = new();

    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_CLOCKLOG") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath());
        return Path.Combine(beside ?? ".", "clocks.jsonl");
    }

    private static string RolledPath(string path) => path + ".1";

    /// <summary>
    /// Write a reading down, unless one just like it was written recently. Returns the sample if
    /// it was kept, and null if it was coalesced away or there was nothing to keep.
    ///
    /// <para>Like the event log this never throws. A camera health check must not fail because a
    /// log file is locked.</para>
    /// </summary>
    public static ClockSample? Record(string camera, ClockReading reading, string? path = null)
    {
        if (reading.Drift is not { } drift) return null;
        if (camera is not { Length: > 0 }) return null;

        var sample = new ClockSample
        {
            At = DateTimeOffset.Now,
            Camera = camera,
            Drift = Math.Round(drift.TotalSeconds, 3),
            Face = reading.LocalDrift is { } face ? Math.Round(face.TotalSeconds, 3) : null,
            Mode = reading.Mode,
            TimeZone = reading.TimeZone
        };

        try
        {
            lock (Gate)
            {
                var last = Newest(camera, path);

                // Coalesce only what is genuinely the same answer. A clock that has moved past the
                // point where two cameras stop lining up is the whole reason this file exists, so
                // it is written whatever the interval - the step is the interesting entry, and one
                // recorded an hour late is one that places an hour of footage against the wrong
                // side of it.
                if (last is not null
                    && sample.At - last.At < Coalesce
                    && Math.Abs(sample.Drift - last.Drift) <= ClockReading.Acceptable.TotalSeconds
                    && Steady(last.Face, sample.Face)
                    && last.Mode == sample.Mode)
                    return null;

                Append(sample, path);
                return sample;
            }
        }
        catch
        {
            return null;
        }

        // The face moves without the drift moving - a zone change, a daylight-saving transition,
        // or somebody fixing the flag that double-counts on this fleet. Every one of those changes
        // what is burnt into the picture while UTC stays exactly where it was, so a coalescing rule
        // watching only UTC would let a step in the overlay pass unrecorded. One appearing where
        // the other was absent counts as a change too, for the same reason.
        static bool Steady(double? was, double? now) =>
            was is { } a && now is { } b
                ? Math.Abs(a - b) <= ClockReading.Acceptable.TotalSeconds
                : was is null && now is null;
    }

    private static void Append(ClockSample sample, string? path)
    {
        path ??= ResolvePath();

        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        Roll(path);

        var line = JsonSerializer.Serialize(sample, Json) + "\n";

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                // Shared for reading while it is being written, which is the lesson the soak taught
                // about the recorder applied one file further out: a file held exclusively is a
                // file nothing else on the machine can read, and the web app reads this one while
                // the CLI is appending to it.
                using var file = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                using var writer = new StreamWriter(file);
                writer.Write(line);
                return;
            }
            catch (IOException) when (attempt < 4)
            {
                Thread.Sleep(20 * (attempt + 1));
            }
        }
    }

    private static void Roll(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length < RollAtBytes) return;

            var rolled = RolledPath(path);
            if (File.Exists(rolled)) File.Delete(rolled);
            File.Move(path, rolled);
        }
        catch
        {
            // A history that cannot roll is a history that grows, which is much the better failure.
        }
    }

    /// <summary>Oldest first, which is the order a history is read in.</summary>
    public static List<ClockSample> Read(string? camera = null, int? days = null, string? path = null)
    {
        path ??= ResolvePath();

        var since = days is { } d ? DateTimeOffset.Now.Date.AddDays(-(d - 1)) : (DateTimeOffset?)null;
        var found = new List<ClockSample>();

        foreach (var file in new[] { RolledPath(path), path })
        {
            if (!File.Exists(file)) continue;

            foreach (var line in ReadLines(file))
            {
                if (line.Length == 0) continue;

                ClockSample? sample;
                try { sample = JsonSerializer.Deserialize<ClockSample>(line, Json); }
                catch (JsonException) { continue; }

                if (sample is null || sample.Camera.Length == 0) continue;
                if (camera is { Length: > 0 } && !sample.Camera.Equals(camera, StringComparison.OrdinalIgnoreCase)) continue;
                if (since is { } start && sample.At < start) continue;

                found.Add(sample);
            }
        }

        found.Sort((a, b) => a.At.CompareTo(b.At));
        return found;
    }

    private static IEnumerable<string> ReadLines(string file)
    {
        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);

        while (reader.ReadLine() is { } line) yield return line;
    }

    private static ClockSample? Newest(string camera, string? path)
    {
        var all = Read(camera, path: path);
        return all.Count == 0 ? null : all[^1];
    }

    /// <summary>
    /// What this camera's clock was doing at <paramref name="moment"/>, from the readings around
    /// it. Never interpolated - see the class note.
    /// </summary>
    public static ClockEstimate EstimateAt(string camera, DateTimeOffset moment, string? path = null)
        => EstimateAt(Read(camera, path: path), moment);

    /// <summary>The same, against samples already read. Pure, so the self-test can drive it.</summary>
    public static ClockEstimate EstimateAt(IReadOnlyList<ClockSample> samples, DateTimeOffset moment)
    {
        ClockSample? before = null;
        ClockSample? after = null;

        foreach (var s in samples)
        {
            if (s.At <= moment) { if (before is null || s.At > before.At) before = s; }
            else { if (after is null || s.At < after.At) after = s; }
        }

        if (before is null && after is null) return ClockEstimate.Unknown;

        var nearest = before is null ? after!
                    : after is null ? before
                    : moment - before.At <= after.At - moment ? before : after;

        // Bracketed by two readings that disagree means the clock was corrected somewhere between
        // them and nothing recorded when. Say so rather than choosing confidently: a reviewer told
        // the overlay was 7,748 days out when in fact it had just been fixed is worse off than one
        // told the readings disagree.
        var corrected = before is not null && after is not null
                     && Math.Abs(after.Drift - before.Drift) > ClockReading.Acceptable.TotalSeconds;

        var gap = (moment - nearest.At).Duration();
        return new ClockEstimate(nearest.DriftSpan, nearest, gap, corrected);
    }
}

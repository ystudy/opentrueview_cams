using System.Globalization;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>Which tier an export is cut from. Never both - see <see cref="Export"/>.</summary>
public enum ExportTier
{
    /// <summary>Motion clips off the main stream. The evidence.</summary>
    Clips,

    /// <summary>The continuous substream. What was recorded when no detector fired.</summary>
    Continuous
}

public enum ExportMode
{
    /// <summary>Remux. No re-encode, so the pictures handed over are the camera's own.</summary>
    Copy,

    /// <summary>
    /// Re-encode to H.264 for a recipient who cannot decode HEVC, which is ten of these fourteen
    /// cameras. Opt-in, and recorded in the manifest, because it is no longer the original bytes.
    /// </summary>
    H264
}

/// <summary>One source file, and the slice of the requested window it covers.</summary>
public sealed record ExportPiece(string Path, DateTimeOffset Started, double Seconds, long Bytes)
{
    public DateTimeOffset Ended => Started + TimeSpan.FromSeconds(Seconds);
}

/// <summary>Time inside the requested window that nothing was recorded for.</summary>
public sealed record ExportGap(DateTimeOffset From, DateTimeOffset To)
{
    public double Seconds => (To - From).TotalSeconds;

    public string Describe() =>
        $"{From.LocalDateTime:HH:mm:ss} to {To.LocalDateTime:HH:mm:ss} " +
        $"({Seconds:0.#}s with nothing recorded)";
}

/// <summary>
/// What an export would contain, worked out without running anything. The page and the CLI both
/// show this before doing the work, the same way <c>retention</c> and <c>config tune</c> do.
/// </summary>
public sealed record ExportPlan
{
    public string Camera { get; init; } = "";
    public string CameraName { get; init; } = "";
    public ExportTier Tier { get; init; }
    public DateTimeOffset From { get; init; }
    public DateTimeOffset To { get; init; }

    public List<ExportPiece> Pieces { get; init; } = [];
    public List<ExportGap> Gaps { get; init; } = [];

    /// <summary>Problems that stop this being exported at all.</summary>
    public List<string> Problems { get; init; } = [];

    /// <summary>
    /// At least one source clip was still being recorded when this plan was made. The export is
    /// complete as far as it goes - what had been flushed is what was cut - but the original will
    /// have grown since, so the manifest says so rather than leaving somebody to discover that the
    /// two files disagree about their length.
    /// </summary>
    public bool SourceStillRecording { get; init; }

    public long SourceBytes => Pieces.Sum(p => p.Bytes);

    public bool Any => Pieces.Count > 0;

    /// <summary>How much of the requested window is actually covered by footage.</summary>
    public double CoveredSeconds => (To - From).TotalSeconds - Gaps.Sum(g => g.Seconds);
}

/// <summary>What was written.</summary>
public sealed record ExportResult
{
    public string Path { get; init; } = "";
    public string ManifestPath { get; init; } = "";
    public long Bytes { get; init; }

    /// <summary>Measured off the finished file, never assumed from the request.</summary>
    public DateTimeOffset Starts { get; init; }

    public double Seconds { get; init; }
    public DateTimeOffset Ends => Starts + TimeSpan.FromSeconds(Seconds);

    public ExportMode Mode { get; init; }
    public ExportPlan Plan { get; init; } = new();
    public string Manifest { get; init; } = "";
}

/// <summary>
/// Cutting a piece of the archive out to hand to somebody - an insurer, a lawyer, the police.
///
/// <para><b>This is the other half of the legal hold.</b> The hold is what stops the original
/// expiring; the export is what actually gets handed over. Neither is much use without the other,
/// which is why they were built one after another.</para>
///
/// <para><b>It does not break the no-transcode rule.</b> That rule governs the <i>recording</i>
/// path, and this is not on it: the default is a remux, the archive is never written to, and the
/// original stays exactly where it was. The one place a re-encode is offered is
/// <see cref="ExportMode.H264"/>, for a recipient who cannot decode HEVC - which is ten of the
/// fourteen cameras here, and is a real problem rather than a hypothetical one. It is opt-in and
/// it is stated on the manifest, because a re-encoded picture is no longer the camera's own.</para>
///
/// <para><b>One tier per export.</b> Clips and continuous are different pictures of the same
/// moment - 3840x2160 against 352x240 - and splicing them into one file would put a resolution
/// change mid-evidence and make the file's own provenance a thing somebody has to work out. The
/// reviewer picks; the export says which.</para>
/// </summary>
public static class Export
{
    /// <summary>
    /// A gap smaller than this is the seam between two consecutive segments rather than a fault:
    /// the recorder closes a segment on a keyframe and opens the next one on the following frame,
    /// so a fraction of a second between them is normal and is not worth refusing over.
    /// </summary>
    public static readonly TimeSpan SeamTolerance = TimeSpan.FromSeconds(1.5);

    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ------------------------------------------------------------------ planning

    /// <summary>
    /// Works out what would be exported. Pure, apart from reading the footage tree, so the plan
    /// can be shown before anybody commits to writing a file.
    /// </summary>
    /// <param name="measure">
    /// How to find the flushed length of a clip that has not closed yet. Defaults to asking
    /// ffprobe. Injectable for the same reason the retention sweep takes its clock and its
    /// free-space probe: what is worth pinning is what the planner does with the answer, and a
    /// check that needed FFmpeg on the machine would be a check that fails where nothing is
    /// wrong - which is a check people learn to skip.
    /// </param>
    public static async Task<ExportPlan> PlanAsync(
        OpenTrueViewConfig config, string cameraId, DateTimeOffset from, DateTimeOffset to,
        ExportTier tier, CancellationToken ct = default,
        Func<string, CancellationToken, Task<double>>? measure = null)
    {
        var problems = new List<string>();
        var stillRecording = false;

        if (config.Find(cameraId) is not { } cam)
            return new ExportPlan { Camera = cameraId, From = from, To = to, Tier = tier,
                                    Problems = [$"No camera '{cameraId}'."] };

        if (to <= from) problems.Add("The end of the window is not after its start.");

        var pieces = new List<ExportPiece>();

        // A window can straddle midnight, and both indexes are per local day - so walk every day
        // the window touches rather than only the day it starts on. An export of 23:50 to 00:10
        // that silently stopped at midnight would be the same class of lie as a closed-up gap.
        for (var day = DateOnly.FromDateTime(from.LocalDateTime.Date);
             day <= DateOnly.FromDateTime(to.LocalDateTime.Date);
             day = day.AddDays(1))
        {
            if (tier == ExportTier.Continuous)
            {
                foreach (var segment in ContinuousIndex.Query(config, cam.Id, day))
                    if (segment.Started < to && segment.Ended > from)
                        pieces.Add(new ExportPiece(segment.Path, segment.Started, segment.Seconds, segment.Bytes));
            }
            else
            {
                foreach (var clip in ClipIndex.Query(config, cam.Id, day, day, limit: 0))
                {
                    var seconds = clip.Seconds;

                    // A clip still being written carries no length, because the length is the one
                    // thing not knowable until it closes. Measure what has been flushed rather
                    // than refuse: the recorder opens every file FileShare.Read and a fragmented
                    // MP4 reads up to its last complete fragment, so everything already recorded
                    // is available now. Whatever the window asks for beyond that becomes an
                    // ordinary gap below - declared, never a silently short file.
                    //
                    // One process launch, on a path that already runs ffprobe for the keyframe and
                    // ffmpeg twice. It is emphatically not something the archive listing may do.
                    if (seconds <= 0 && clip.FromSidecar)
                    {
                        seconds = await (measure ?? DurationAsync)(clip.Path, ct);
                        if (clip.Recording) stillRecording = true;
                    }

                    // With no sidecar at all the start is reconstructed from the filename, which
                    // is stamped at the trigger - so the footage began a whole pre-roll earlier
                    // and the entry is late by it. Cutting a wall-clock window against that start
                    // hands over footage of the wrong moment under the right label, which is the
                    // one thing an evidence export must not do.
                    if (seconds <= 0)
                    {
                        if (clip.Recording)
                            problems.Add($"{Path.GetFileName(clip.Path)} is being recorded by a build " +
                                         "that writes no index entry until a clip closes, so where its " +
                                         "footage begins is not known to the second. It can be exported " +
                                         "once it closes.");

                        continue;
                    }

                    if (clip.Started < to && clip.Started + TimeSpan.FromSeconds(seconds) > from)
                        pieces.Add(new ExportPiece(clip.Path, clip.Started, seconds, clip.Bytes));
                }
            }
        }

        pieces.Sort((a, b) => a.Started.CompareTo(b.Started));

        if (pieces.Count == 0)
        {
            problems.Add($"No {(tier == ExportTier.Continuous ? "continuous footage" : "clips")} " +
                         $"for {cam.Id} between {from.LocalDateTime:yyyy-MM-dd HH:mm:ss} and " +
                         $"{to.LocalDateTime:HH:mm:ss}.");

            // Naming the other tier is only advice where that tier exists. No camera keeps its
            // substream by default, so on a motion-first fleet "try the continuous tier" sends
            // somebody to a second refusal - which reads as the system not knowing its own
            // footage rather than as the site not recording that tier.
            if (tier == ExportTier.Continuous && !config.ContinuousEnabledFor(cam))
                problems.Add($"{cam.Id} does not keep its substream, so there is no continuous " +
                             "footage for it at all. Its motion clips are the whole of what exists.");
        }

        return new ExportPlan
        {
            Camera = cam.Id,
            CameraName = cam.Name ?? cam.Id,
            Tier = tier,
            From = from,
            To = to,
            Pieces = pieces,
            Gaps = GapsIn(pieces, from, to),
            Problems = problems,
            SourceStillRecording = stillRecording
        };
    }

    /// <summary>The whole of one clip or one segment, which is the common case from the archive.</summary>
    public static async Task<ExportPlan> PlanForAsync(
        OpenTrueViewConfig config, string id, CancellationToken ct = default,
        Func<string, CancellationToken, Task<double>>? measure = null)
    {
        if (ClipIndex.Find(config, id) is { } clip)
        {
            // An open clip has no end of its own yet, so ask for everything from its start to now
            // and let the planner measure what has actually been flushed. Asking for clip.Ended -
            // which equals its start while the length is zero - would be a window of no duration.
            var ends = clip.Seconds > 0 ? clip.Ended : DateTimeOffset.Now;
            return await PlanAsync(config, clip.Camera, clip.Started, ends, ExportTier.Clips, ct, measure);
        }

        if (ContinuousIndex.Find(config, id) is { } segment)
            return await PlanAsync(config, segment.Camera, segment.Started, segment.Ended,
                                   ExportTier.Continuous, ct, measure);

        return new ExportPlan { Problems = [$"No clip or segment with the id '{id}'."] };
    }

    /// <summary>
    /// Time inside the window that no piece covers.
    ///
    /// <para>This is the part that matters most in an evidence file. Concatenation splices whatever
    /// it is given into one continuous-looking stream, so six minutes when a camera was down
    /// becomes an invisible cut that a viewer reads as six minutes of nothing happening. The
    /// difference between <i>nothing happened</i> and <i>nothing was recorded</i> is the whole
    /// difference between footage that exonerates and footage that misleads - the review page
    /// already refuses to smooth it over, and an exported file has far less excuse, because
    /// whoever ends up watching it will not have this system in front of them to ask.</para>
    /// </summary>
    public static List<ExportGap> GapsIn(List<ExportPiece> pieces, DateTimeOffset from, DateTimeOffset to)
    {
        var gaps = new List<ExportGap>();
        if (pieces.Count == 0) return gaps;

        var cursor = from;

        foreach (var piece in pieces.OrderBy(p => p.Started))
        {
            if (piece.Started - cursor > SeamTolerance)
                gaps.Add(new ExportGap(cursor, piece.Started));

            if (piece.Ended > cursor) cursor = piece.Ended;
        }

        if (to - cursor > SeamTolerance) gaps.Add(new ExportGap(cursor, to));

        return gaps;
    }

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Writes the export and its manifest.
    ///
    /// <para><paramref name="acknowledgeGaps"/> has to be true if the window has any. That is
    /// deliberately a refusal rather than a warning: a spliced file cannot be un-handed-over, and
    /// "a gap must never be silently closed up" is only true if it is impossible to do by
    /// accident.</para>
    /// </summary>
    /// <param name="stamp">
    /// Burn the camera and a running wall clock onto the picture.
    ///
    /// <para>Opt-in, and it <b>forces the re-encode</b>, because there is no way to draw on a
    /// picture without encoding it again - so a stamped export is no longer the camera's own
    /// bytes, and the manifest says so beside the same sentence <see cref="ExportMode.H264"/>
    /// already earns. That is the whole reason it is not the default: the ordinary export stays
    /// exactly what the camera encoded, which is the stronger position to hand anybody.</para>
    ///
    /// <para>The clock drawn is <b>this recorder's</b>, which is the point rather than a detail.
    /// Twelve of the fourteen cameras here burn their own clock an hour behind, measured; a
    /// caption taken from the camera would be confidently wrong on most of the fleet.</para>
    /// </param>
    public static async Task<ExportResult> WriteAsync(
        OpenTrueViewConfig config, ExportPlan plan, string outputPath,
        ExportMode mode = ExportMode.Copy, bool acknowledgeGaps = false,
        string? by = null, string? reason = null, bool stamp = false,
        CancellationToken ct = default)
    {
        // Drawing on the picture means encoding it again, so asking for both a stamp and an
        // untouched copy is asking for two different files. The stamp wins and the manifest
        // records the re-encode - quietly producing an unstamped file, or a stamped one still
        // described as copied, are both worse than saying which happened.
        if (stamp && mode == ExportMode.Copy) mode = ExportMode.H264;

        if (plan.Problems.Count > 0)
            throw new InvalidOperationException(string.Join(" ", plan.Problems));

        if (plan.Gaps.Count > 0 && !acknowledgeGaps)
            throw new InvalidOperationException(
                $"That window has {plan.Gaps.Count} gap(s) where nothing was recorded, so the export " +
                "would splice footage from either side of them into one continuous-looking file:\n" +
                string.Join("\n", plan.Gaps.Select(g => "    " + g.Describe())) +
                "\n  Every gap is written into the manifest, but the file itself cannot show one - " +
                "so this needs saying out loud before it is handed to anybody.");

        outputPath = Path.GetFullPath(outputPath);

        // The container is always MP4 - it is what the recorder writes and the only thing a remux
        // can produce without re-encoding. A file called .avi holding an MP4 would be a small lie
        // in a file that cannot afford any, so the name is corrected rather than the format.
        if (!outputPath.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase))
            outputPath = Path.ChangeExtension(outputPath, ".mp4");

        Directory.CreateDirectory(Path.GetDirectoryName(outputPath)!);

        // Where the cut starts, exactly. The first piece is the one containing the requested
        // moment; the keyframe at or before that moment inside it is where the copy can begin
        // without re-encoding. Landing *on* a keyframe rather than near one is what makes the
        // manifest's start time exact rather than approximate - see FindKeyframeAtOrBefore.
        var first = plan.Pieces[0];
        var wanted = Math.Max(0, (plan.From - first.Started).TotalSeconds);

        var cut = mode == ExportMode.Copy
            ? await FindKeyframeAtOrBeforeAsync(first.Path, wanted, ct)
            : wanted;

        var starts = first.Started + TimeSpan.FromSeconds(cut);
        var duration = (plan.To - starts).TotalSeconds;

        // Copying cuts at packet boundaries, so asking for exactly the window comes up about a
        // second and a half short on this fleet - measured, and constant regardless of length.
        // Overshooting is the safe direction: a few extra seconds of context is nothing, and the
        // end of an incident missing from an evidence file is not recoverable. The re-encode is
        // frame accurate, precisely because it re-encodes, so it gets no slack.
        var asked = mode == ExportMode.Copy ? duration + 4.0 : duration;

        // Built before anything is cut, so a missing font is a refusal rather than a file that
        // silently came out without the caption somebody asked for.
        string? caption = null;

        if (stamp)
        {
            if (FontFile() is not { } font)
                throw new InvalidOperationException(
                    "A stamped export needs a font and none of the usual ones is on this machine, so " +
                    "the caption could not be drawn. Export without the stamp, or install a TrueType " +
                    "font - the manifest beside the file carries the camera and the times either way.");

            // One linear clock cannot be right across a splice: the file runs continuously while
            // the wall clock does not, so every frame after the first gap would carry a caption
            // that is confidently wrong. That is the same failure the gap machinery exists to
            // prevent, arriving on the picture instead of in the manifest - so it is refused
            // rather than footnoted.
            if (plan.Gaps.Count > 0)
                throw new InvalidOperationException(
                    "A caption cannot be drawn on an export that splices across a gap: the file runs " +
                    "continuously where the wall clock does not, so the time shown would be wrong for " +
                    "everything after the first gap. Export the window without the caption, or export " +
                    "a stretch with no gap in it.");

            caption = CaptionFilter(plan, await HeightAsync(first.Path, ct), font);
        }

        var list = Path.Combine(Path.GetTempPath(), $"opentrueview-export-{Guid.NewGuid():N}.txt");

        try
        {
            // The concat demuxer's own quoting: single quotes, and a literal one is escaped by
            // closing, backslash-quoting it, and reopening.
            await File.WriteAllTextAsync(list, string.Concat(
                plan.Pieces.Select(p => $"file '{p.Path.Replace("\\", "/").Replace("'", @"'\''")}'\n")), ct);

            // Cut first, to a temporary file beside the output.
            //
            // The manifest states how long the footage is, and that is not knowable until the cut
            // exists: copying ends on a packet boundary, so the length comes out a second or two
            // off whatever was asked for. Writing the manifest into the file in one pass therefore
            // means embedding a duration that the file itself contradicts - which is precisely the
            // fault this project already found in its own hvcC, where the container disagreed with
            // the stream inside it and nothing complained for two months. Not worth repeating in a
            // file whose entire purpose is to be believed.
            //
            // So: cut, measure, then remux with the true numbers. The second pass is a stream copy
            // of an already-cut file rather than of the sources, so it is far cheaper than the
            // first, and it is the same work either mode.
            // -f mp4 is explicit because the staged name has no extension FFmpeg recognises.
            var staged = outputPath + ".part";

            var error = await CutAsync(list, staged, cut, asked, mode, caption, ct);

            // Measured off the cut rather than taken from the request, because the two are not the
            // same number and the manifest has to state the one that is true.
            //
            // It is also the only honest test of whether the cut worked at all. FFmpeg can write a
            // large file that no decoder will open - cam-17 does exactly this, see RemuxAsync - so
            // "a file appeared" is not the same as "an export happened", and a length that cannot
            // be read is a failure however many megabytes are sitting on disk.
            var actual = await DurationAsync(staged, ct);

            if (actual <= 0)
            {
                // Not a camera-specific workaround: it is retried this way for anything the
                // concat demuxer will not read back, decided by attempting rather than by
                // inspecting which camera it came from. That is the same rule this project already
                // applies to every decode question.
                await ViaTransportStreamAsync(plan, staged, cut, asked, mode, caption, ct);
                actual = await DurationAsync(staged, ct);
            }

            if (actual <= 0)
                throw new InvalidOperationException(
                    "The export was written but nothing can read it back, so it is not something to " +
                    "hand to anybody. " + (error.Length > 0 ? error : "FFmpeg reported no error."));
            var manifest = Manifest(plan, mode, by, reason, starts, actual, stamp);

            // Arguments go in as a list rather than a command line, so nothing has to be quoted
            // and a path with a space in it cannot break an export. It also has to be a list: the
            // manifest is one argument and it is a page of prose.
            //
            // The tags travel with the file, which is the point - a manifest beside it is one
            // email attachment away from being lost, and anything that can open an MP4 can read
            // these.
            var tagArgs = new List<string>
            {
                "-hide_banner", "-loglevel", "error", "-y", "-i", staged, "-c", "copy",
                "-metadata", $"title={Title(plan, starts)}",
                "-metadata", $"comment={manifest}",
                "-metadata", $"creation_time={starts.UtcDateTime:yyyy-MM-ddTHH:mm:ssZ}",
                "-movflags", "+faststart", outputPath
            };

            var tagError = await RunAsync("ffmpeg", tagArgs, ct);

            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
                throw new InvalidOperationException(
                    $"FFmpeg could not write the manifest into the file. " +
                    $"{(tagError.Length > 0 ? tagError : "No error was reported.")}");

            var final = await DurationAsync(outputPath, ct);

            // The remux must not have changed the footage. It is a stream copy, so it cannot -
            // but this file is going to somebody who will be told it is a faithful copy, and
            // "it cannot have" is the kind of confidence that hides a bug for two months.
            //
            // The zero check is not redundant with the one above: an unreadable file measures zero
            // on both passes, and comparing them to each other would call that agreement. The
            // first version of this did exactly that and passed a corrupt 12 MB export.
            if (final <= 0 || Math.Abs(final - actual) > 0.05)
                throw new InvalidOperationException(
                    $"The export changed length while its manifest was written " +
                    $"({actual:0.###}s then {final:0.###}s). Nothing was handed over.");

            var manifestPath = outputPath + ".txt";
            await File.WriteAllTextAsync(manifestPath, manifest, ct);

            try { File.Delete(staged); } catch { }

            return new ExportResult
            {
                Path = outputPath,
                ManifestPath = manifestPath,
                Bytes = new FileInfo(outputPath).Length,
                Starts = starts,
                Seconds = actual,
                Mode = mode,
                Plan = plan,
                Manifest = manifest
            };
        }
        finally
        {
            try { File.Delete(list); } catch { }
        }
    }

    // ------------------------------------------------------------------ the manifest

    /// <summary>
    /// The wall clock of the last footage in the export. Only equal to start + duration when there
    /// are no gaps; with gaps the file is shorter than the span it was drawn from, which is the
    /// whole point of saying both numbers.
    /// </summary>
    public static DateTimeOffset LastMoment(ExportPlan plan) =>
        plan.Pieces.Count == 0 ? plan.To
            : plan.Pieces.Max(p => p.Ended) < plan.To ? plan.Pieces.Max(p => p.Ended) : plan.To;

    public static string Title(ExportPlan plan, DateTimeOffset starts) =>
        $"OpenTrueView {plan.Camera} {starts.LocalDateTime:yyyy-MM-dd HH:mm:ss}";

    /// <summary>
    /// What this file is, where it came from and what it does not contain - written for somebody
    /// who has never seen this system and may be reading it in a year.
    /// </summary>
    public static string Manifest(
        ExportPlan plan, ExportMode mode, string? by, string? reason,
        DateTimeOffset starts, double seconds, bool stamped = false)
    {
        var text = new StringBuilder();
        var ends = starts + TimeSpan.FromSeconds(seconds);

        text.AppendLine("OpenTrueView export");
        text.AppendLine("===============");
        text.AppendLine();
        text.AppendLine($"Camera            {plan.Camera}  ({plan.CameraName})");
        text.AppendLine($"Tier              {(plan.Tier == ExportTier.Continuous
            ? "continuous substream - recorded whether or not anything was detected"
            : "motion clips off the main stream")}");
        text.AppendLine();
        text.AppendLine($"Requested         {plan.From.LocalDateTime:yyyy-MM-dd HH:mm:ss} to " +
                        $"{plan.To.LocalDateTime:yyyy-MM-dd HH:mm:ss} ({(plan.To - plan.From).TotalSeconds:0.#}s)");

        // A spliced file must never be described as a range. "Covers 03:36 to 03:45" reads as one
        // continuous stretch of time, and for an export with gaps in it that is the exact false
        // impression the gap list below exists to correct - stating it here and correcting it two
        // paragraphs later would be worse than not stating it at all.
        if (plan.Gaps.Count == 0)
            text.AppendLine($"This file covers  {starts.LocalDateTime:yyyy-MM-dd HH:mm:ss} to " +
                            $"{ends.LocalDateTime:yyyy-MM-dd HH:mm:ss} ({seconds:0.##}s), continuously");
        else
            text.AppendLine($"This file holds   {seconds:0.##}s of footage recorded between " +
                            $"{starts.LocalDateTime:yyyy-MM-dd HH:mm:ss} and " +
                            $"{LastMoment(plan).LocalDateTime:yyyy-MM-dd HH:mm:ss}, " +
                            $"spliced across {plan.Gaps.Count} gap(s). It does NOT run continuously " +
                            "- see below.");
        text.AppendLine($"Time zone         {TimeZoneInfo.Local.StandardName} " +
                        $"(UTC{starts.Offset.Hours:+00;-00}:{Math.Abs(starts.Offset.Minutes):00})");
        text.AppendLine();

        text.AppendLine(mode == ExportMode.Copy
            ? "Processing        Copied, not re-encoded. Every picture in this file is exactly as\n" +
              "                  the camera encoded it. The cut is on a keyframe, which is why the\n" +
              "                  start time above may differ by a second or two from the request."
            : stamped
            ? "Processing        RE-ENCODED to H.264, because the caption below is drawn onto the\n" +
              "                  picture and there is no way to do that without encoding it again.\n" +
              "                  The pictures are no longer the camera's own bytes. Ask for an\n" +
              "                  export without the caption if that matters - the times and the\n" +
              "                  camera are in this manifest either way."
            : "Processing        RE-ENCODED to H.264 from the camera's original H.265, for a player\n" +
              "                  that cannot decode H.265. The pictures are no longer the camera's\n" +
              "                  own bytes. Ask for the original if that matters.");
        text.AppendLine();

        // Said on the manifest as well as being visible, because the caption is a claim the file
        // makes about itself and a reader deserves to know where it came from - in particular that
        // it is this recorder's clock rather than the camera's, which on most of this fleet reads
        // an hour behind.
        if (stamped)
        {
            text.AppendLine("Caption           Drawn onto the picture by Open True View, NOT by the camera:");
            text.AppendLine("                  the camera bottom-left and the time bottom-right. The clock is");
            text.AppendLine("                  this recorder's, which is the one the times above are in. A");
            text.AppendLine("                  clock burnt in by the camera itself may differ.");
            text.AppendLine();
        }

        // Provenance rather than a warning. The cut itself is complete - what had been written by
        // then is what is in this file - but the original has gone on growing, so somebody
        // comparing the two next year would otherwise find them disagreeing about their length
        // and have no way to know which of the two had changed.
        if (plan.SourceStillRecording)
        {
            text.AppendLine("Source            One or more of the clips below was STILL BEING RECORDED when");
            text.AppendLine("                  this cut was taken. What had been written by then is what is");
            text.AppendLine("                  in this file, and it is complete as it stands - but the");
            text.AppendLine("                  original has grown since and is now longer than shown below.");
            text.AppendLine();
        }

        if (by is { Length: > 0 }) text.AppendLine($"Exported by       {by}");
        if (reason is { Length: > 0 }) text.AppendLine($"Reason            {reason}");
        text.AppendLine($"Exported at       {DateTimeOffset.Now.LocalDateTime:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine();

        if (plan.Gaps.Count > 0)
        {
            text.AppendLine("GAPS - TIME NOTHING WAS RECORDED");
            text.AppendLine("--------------------------------");
            text.AppendLine("The footage either side of each gap below runs together in this file with");
            text.AppendLine("nothing to mark the join. These are periods no footage exists for, not");
            text.AppendLine("periods in which nothing happened.");
            text.AppendLine();
            foreach (var gap in plan.Gaps) text.AppendLine($"  {gap.Describe()}");
            text.AppendLine();
            text.AppendLine($"  {plan.CoveredSeconds:0.#}s of the {(plan.To - plan.From).TotalSeconds:0.#}s " +
                            "requested is actually covered by footage.");
            text.AppendLine();
        }
        else
        {
            text.AppendLine("No gaps. The window requested is covered continuously by the files below.");
            text.AppendLine();
        }

        text.AppendLine($"SOURCE FILES ({plan.Pieces.Count})");
        text.AppendLine("------------");
        foreach (var piece in plan.Pieces)
            text.AppendLine($"  {piece.Started.LocalDateTime:yyyy-MM-dd HH:mm:ss}  " +
                            $"{piece.Seconds,8:0.##}s  {piece.Bytes / 1024.0 / 1024:0.##} MB  " +
                            $"{Path.GetFileName(piece.Path)}");

        text.AppendLine();
        text.AppendLine("Times are this recorder's own clock, which is what every trigger is stamped");
        text.AppendLine("with. A clock burnt into the picture is the camera's, and may differ.");

        return text.ToString();
    }

    // ------------------------------------------------------------------ the caption

    /// <summary>
    /// The overlay a stamped export carries: the camera bottom-left, a running wall clock
    /// bottom-right, both in white on a half-black box so they survive a bright scene and a dark
    /// one alike.
    ///
    /// <para><b>The clock is this recorder's, not the camera's.</b> That is the whole reason to
    /// draw one rather than switch on the cameras' own OSD: twelve of the fourteen here burn their
    /// own clock an hour behind - measured, and unchanged since - so a caption taken from the
    /// camera would be confidently wrong on most of the fleet. It runs off <c>pts</c>, so it
    /// advances with the footage rather than sitting at the moment of the cut.</para>
    ///
    /// <para><b>Two draws rather than one string.</b> The camera's name is somebody's typing and
    /// goes through <c>expansion=none</c>, so a name containing <c>%{</c> is drawn rather than
    /// interpreted; the clock has to be expanded and cannot share that.</para>
    /// </summary>
    public static string CaptionFilter(ExportPlan plan, int height, string fontFile)
    {
        // Derived here rather than passed in, so there is no anchor for a caller to get wrong.
        // Passing it was how this shipped its first draft, and the wrong value looked entirely
        // plausible: a clock exactly one seek fast, on evidence, with nothing to notice.
        var anchor = plan.Pieces[0].Started;

        var size = Math.Max(14, height / 26);
        var pad = Math.Max(8, size / 2);
        var font = Quote(fontFile.Replace('\\', '/'));

        var name = Quote(plan.CameraName is { Length: > 0 } n && n != plan.Camera
            ? $"{plan.Camera} - {n}"
            : plan.Camera);

        // Ours rather than somebody's typing, so its colons are written escaped here rather than
        // going through Quote - which would escape the backslashes too and leave drawtext drawing
        // the expression as text. It runs off pts, so the clock advances with the footage instead
        // of sitting at the moment of the cut.
        // Anchored to where the SOURCE begins, not to where the cut begins - measured, because
        // the obvious choice is wrong and looks right. drawtext sees the concatenated input's own
        // timeline, so a clock anchored to the cut ran exactly one seek fast: 20s on the first
        // stamped export taken, which is precisely the distance from the file's start to the cut.
        // setpts=PTS-STARTPTS does not move it either, which was checked by hand rather than
        // assumed. Anchoring to the source makes the caption independent of how the seek is done.
        //
        // Rounded rather than truncated, so the sub-second part of a footage start cannot make the
        // caption read a second LATE. Early is the direction this project errs in everywhere else.
        var epoch = (long)Math.Round(anchor.ToUnixTimeMilliseconds() / 1000.0);
        var clock = Quote($@"%{{pts\:localtime\:{epoch}}}", already: true);

        var common = $"fontfile={font}:fontsize={size}:fontcolor=white:" +
                     $"box=1:boxcolor=black@0.5:boxborderw={Math.Max(4, size / 6)}";

        return $"drawtext=text={name}:expansion=none:x={pad}:y=h-th-{pad}:{common}," +
               $"drawtext=text={clock}:x=w-tw-{pad}:y=h-th-{pad}:{common}";
    }

    /// <summary>
    /// One value inside a filtergraph, quoted and escaped the way FFmpeg actually wants it.
    ///
    /// <para><b>Settled by trying every plausible form against this FFmpeg rather than by reading
    /// about it</b>, because the rules are two layers deep and four of the five obvious spellings
    /// are silently wrong. Measured: a Windows font path is accepted <i>only</i> as
    /// <c>'C\:/Windows/Fonts/consola.ttf'</c> - quoted <b>and</b> with the drive colon escaped.
    /// Quoting alone fails, escaping alone fails, and doubling the backslash fails.</para>
    ///
    /// <para>Once quoted, <c>,</c> <c>;</c> <c>[</c> <c>]</c> <c>%</c> and <c>=</c> need nothing,
    /// which was checked rather than assumed - a camera called <i>Bay 2: rear</i> or
    /// <i>Ann's door</i> would otherwise not draw a wrong caption but <b>refuse the export</b>, at
    /// the moment somebody needs the footage. This project has been bitten five times by quoting
    /// handed to a native executable, and the standing remedy is one named thing that is pinned.
    /// </para>
    /// </summary>
    /// <param name="already">
    /// The value already carries its own filtergraph escapes. True only for expressions this code
    /// builds itself, never for anything a person typed.
    /// </param>
    public static string Quote(string value, bool already = false)
    {
        if (!already)
            value = value.Replace(@"\", @"\\")
                         .Replace(":", @"\:")
                         .Replace("'", @"'\''");

        return "'" + value + "'";
    }

    /// <summary>
    /// A TrueType font this machine actually has, or null.
    ///
    /// <para>Answered by looking for the file rather than by asking a font system, for the same
    /// reason <see cref="StorageTarget"/> validates a footage root by writing to it: what matters
    /// is whether FFmpeg can open the path about to be handed to it. A monospaced face is
    /// preferred so the clock does not jitter as its digits change.</para>
    /// </summary>
    public static string? FontFile() => Candidates().FirstOrDefault(File.Exists);

    private static IEnumerable<string> Candidates()
    {
        if (OperatingSystem.IsWindows())
        {
            var fonts = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Fonts");

            yield return Path.Combine(fonts, "consola.ttf");
            yield return Path.Combine(fonts, "arial.ttf");
            yield return Path.Combine(fonts, "segoeui.ttf");
            yield break;
        }

        yield return "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf";
        yield return "/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf";
        yield return "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf";
        yield return "/usr/share/fonts/TTF/DejaVuSansMono.ttf";
        yield return "/Library/Fonts/Arial.ttf";
        yield return "/System/Library/Fonts/Supplemental/Arial.ttf";
    }

    /// <summary>The picture's height, so the caption is sized to the tier it is drawn on.</summary>
    private static async Task<int> HeightAsync(string path, CancellationToken ct)
    {
        var output = await RunAsync("ffprobe",
            ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=height",
             "-of", "csv=p=0", path], ct, wantStdout: true);

        return int.TryParse(output.Trim(), out var h) && h > 0 ? h : 1080;
    }

    // ------------------------------------------------------------------ ffmpeg

    /// <summary>The ordinary cut: the concat demuxer straight onto the source files.</summary>
    private static Task<string> CutAsync(
        string list, string output, double cut, double asked, ExportMode mode,
        string? caption, CancellationToken ct)
    {
        var args = new List<string>
        {
            "-hide_banner", "-loglevel", "error", "-y",
            "-f", "concat", "-safe", "0", "-i", list,
            "-ss", cut.ToString("0.###", Inv),
            "-t", asked.ToString("0.###", Inv)
        };

        // The caption goes on here rather than in a pass of its own, so the fallback route below
        // gets it for free by ending in this method - an export that quietly lost its caption on
        // the one camera that needs the fallback would be the worst possible place to lose it.
        if (caption is not null) args.AddRange(["-vf", caption]);

        args.AddRange(mode == ExportMode.Copy
            ? ["-c", "copy"]
            : ["-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-pix_fmt", "yuv420p"]);

        args.AddRange(["-f", "mp4", output]);

        return RunAsync("ffmpeg", args, ct);
    }

    /// <summary>
    /// The fallback: every piece through MPEG-TS first, then joined.
    ///
    /// <para><b>Why this is needed at all.</b> FFmpeg's concat demuxer reads a file's parameter
    /// sets to set the stream up, and on <c>cam-17</c> it gives up with <i>no start code is
    /// found</i> and writes a large file no decoder will open. That camera is the one whose
    /// recorded extradata has grown to <b>293 KB and rising</b>, against 24-211 bytes on every
    /// other camera on this fleet - it is a recorder fault of its own, written up separately, and
    /// this is not a fix for it. It is a way to hand somebody usable footage from a camera whose
    /// files have that fault, which is a different thing and worth having either way.</para>
    ///
    /// <para>Elementary-stream in a transport stream carries its parameter sets inline, so the
    /// join never depends on reading them out of a container. It is still a stream copy from end
    /// to end: nothing is re-encoded, which is the property that matters.</para>
    ///
    /// <para>It costs one pass per source file, which is why it is a fallback and not the default:
    /// thirteen of these fourteen cameras join correctly in one pass, and this route also leaves
    /// duplicate DTS at the joins on cam-17 - harmless to decoders, and less harmless than a file
    /// nothing can open.</para>
    /// </summary>
    private static async Task ViaTransportStreamAsync(
        ExportPlan plan, string output, double cut, double asked, ExportMode mode,
        string? caption, CancellationToken ct)
    {
        var scratch = Path.Combine(Path.GetTempPath(), $"opentrueview-ts-{Guid.NewGuid():N}");
        Directory.CreateDirectory(scratch);

        try
        {
            var list = Path.Combine(scratch, "list.txt");
            var entries = new StringBuilder();

            for (var i = 0; i < plan.Pieces.Count; i++)
            {
                var ts = Path.Combine(scratch, $"{i:D4}.ts");

                // The bitstream filter is picked from the codec the piece actually is, not from
                // what the config says it should be - the standing rule on this fleet.
                var codec = await CodecAsync(plan.Pieces[i].Path, ct);
                var filter = codec.Contains("hevc", StringComparison.OrdinalIgnoreCase) ||
                             codec.Contains("h265", StringComparison.OrdinalIgnoreCase)
                    ? "hevc_mp4toannexb"
                    : "h264_mp4toannexb";

                await RunAsync("ffmpeg",
                [
                    "-hide_banner", "-loglevel", "error", "-y",
                    "-i", plan.Pieces[i].Path, "-c", "copy", "-bsf:v", filter,
                    "-f", "mpegts", ts
                ], ct);

                if (File.Exists(ts) && new FileInfo(ts).Length > 0)
                    entries.Append($"file '{ts.Replace("\\", "/").Replace("'", @"'\''")}'\n");
            }

            if (entries.Length == 0) return;

            await File.WriteAllTextAsync(list, entries.ToString(), ct);
            await CutAsync(list, output, cut, asked, mode, caption, ct);
        }
        finally
        {
            try { Directory.Delete(scratch, recursive: true); } catch { }
        }
    }

    private static async Task<string> CodecAsync(string path, CancellationToken ct) =>
        (await RunAsync("ffprobe",
            ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name",
             "-of", "csv=p=0", path], ct, wantStdout: true)).Trim();

    /// <summary>
    /// The keyframe at or before <paramref name="at"/> seconds into a file.
    ///
    /// <para>Copying cannot start anywhere else, and the difference between choosing the keyframe
    /// yourself and letting FFmpeg's <c>-ss</c> snap to one is which direction it snaps: FFmpeg
    /// goes <i>forward</i>, which drops footage that was asked for. This looks backwards, the same
    /// way <see cref="PreRollBuffer"/> does, because for evidence a second too early costs
    /// nothing and a second too late can cost the thing somebody is looking for.</para>
    /// </summary>
    public static async Task<double> FindKeyframeAtOrBeforeAsync(
        string path, double at, CancellationToken ct = default)
    {
        if (at <= 0) return 0;

        // Back far enough to contain a keyframe on any camera here: the longest interval measured
        // on this fleet is 4.0s, on .45, and a margin that misses simply falls back to zero.
        var window = Math.Max(0, at - 15);

        var output = await RunAsync("ffprobe",
        [
            "-v", "error", "-select_streams", "v", "-skip_frame", "nokey",
            "-show_entries", "frame=pts_time", "-of", "csv=p=0",
            "-read_intervals", $"{window.ToString("0.###", Inv)}%{(at + 0.05).ToString("0.###", Inv)}",
            path
        ], ct, wantStdout: true);

        var best = 0.0;

        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            if (double.TryParse(line.Trim().TrimEnd(','), NumberStyles.Float, Inv, out var t)
                && t <= at && t > best)
                best = t;

        return best;
    }

    private static async Task<double> DurationAsync(string path, CancellationToken ct)
    {
        var output = await RunAsync("ffprobe",
            ["-v", "error", "-show_entries", "format=duration", "-of", "csv=p=0", path],
            ct, wantStdout: true);

        return double.TryParse(output.Trim(), NumberStyles.Float, Inv, out var seconds) ? seconds : 0;
    }

    /// <summary>
    /// Generous, because a re-encode of a long 4K window legitimately runs minutes - measured at
    /// 62s of 4K HEVC in 4.5s, so this covers a window far longer than any clip. What it must
    /// never be is absent: an export somebody is waiting on, pinned by a wedged FFmpeg that is
    /// never killed, was one of the three unprotected run sites until 2026-08-24.
    /// </summary>
    private static readonly TimeSpan RunTimeout = TimeSpan.FromMinutes(15);

    private static async Task<string> RunAsync(
        string exe, IEnumerable<string> args, CancellationToken ct, bool wantStdout = false)
    {
        var run = await FfmpegCapture.RunAsync(exe, [.. args], RunTimeout, ct)
            ?? throw new InvalidOperationException(
                $"Could not start {exe}. It has to be on PATH - OpenTrueView runs it as a subprocess " +
                "and never links it, which is what keeps its licence out of this product.");

        if (run.TimedOut)
            throw new InvalidOperationException(
                $"{exe} did not finish within {RunTimeout.TotalMinutes:0} minutes and was killed - " +
                "nothing was handed over.");

        return wantStdout ? System.Text.Encoding.UTF8.GetString(run.Output) : run.Errors;
    }
}

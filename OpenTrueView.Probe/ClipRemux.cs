using System.Threading.Channels;

namespace OpenTrueView.Probe;

/// <summary>
/// Rewrites a just-closed clip into an ordinary indexed MP4, in the background, so the archive's
/// player can open it without walking the file.
///
/// <para><b>Why, measured rather than argued.</b> A clip is recorded as fragmented MP4 because a
/// power cut must cost one fragment and never the file - the right call for writing, and an
/// expensive one for playback: an fMP4 has no sample table and no <c>sidx</c>, so a browser's
/// demuxer has to visit every moof to build its picture of the file, and over HTTP each visit is
/// its own aborted range request. Measured on cam-17's 10-minute 259 MB clip (~600 fragments at
/// its 1s GOP): <b>32.7 seconds and ~500 range requests</b> before <c>loadedmetadata</c>, over
/// loopback from a local disk - and the player deliberately paints nothing until then. The same
/// bytes remuxed into a plain MP4: <b>19 ms</b>. Patching the real duration into
/// <c>mvhd</c>/<c>tkhd</c>/<c>mdhd</c> at close was measured too, and does nothing - the walk is
/// not duration-driven, so the cheap fix is dead and this one is what works.</para>
///
/// <para><b>A stream copy, never a transcode.</b> The encoded bytes are the camera's own before
/// and after; only the container changes, which is the same handling the export path already
/// established. The moov lands at the file's end - the default - rather than being relocated to
/// the front with <c>faststart</c>, because faststart rewrites the whole file a second time to
/// move it and buys 13 ms (19 ms against 6 ms, measured): not worth doubling the disk writes on a
/// volume already taking ~96 GB/day of clips. A range-serving endpoint makes a trailing moov two
/// extra requests, not a scan.</para>
///
/// <para><b>Off the frame loop, one at a time.</b> A close happens on the loop that is also
/// feeding the pre-roll buffer, and a multi-second ffmpeg there would stall the camera it just
/// recorded. So closes enqueue and a single worker drains - one ffmpeg however many clips a busy
/// dusk closes at once, the same reasoning that gates thumbnail rendering per clip.</para>
///
/// <para><b>Every failure leaves the fragmented original exactly as it was.</b> The remux goes to
/// a temp beside the clip whose name can never end in <c>.mp4</c> (so the archive can never list
/// it), the result is read back with ffprobe and its duration checked against what the recorder
/// measured (a length that cannot be read is a failure however many bytes are on disk - the
/// export path's own lesson), and only then is it swapped over the original in one same-volume
/// replace. A clip that cannot be indexed stays fMP4: slow to open, and never lost.</para>
///
/// <para><b>The mov fallback is for G.711.</b> FFmpeg's mp4 muxer refuses to stream-copy
/// pcm_mulaw/pcm_alaw ("codec not currently supported in container") even though ISO-BMFF has
/// sample entries for both and <see cref="Fmp4Writer"/> writes them; its mov muxer - the same box
/// family under an older brand - accepts them, and browsers play the result. Measured, both
/// halves. On this fleet audio is off everywhere, so the fallback is for the first camera a site
/// opts in.</para>
/// </summary>
public static class ClipRemux
{
    /// <summary>
    /// Never <c>.mp4</c>, so <see cref="ClipIndex"/> can never list a half-written remux as a
    /// clip. It lives beside the clip so the final swap is a same-volume rename, and so retention
    /// deleting the day folder takes a stray one with it.
    /// </summary>
    public const string TempSuffix = ".remux.tmp";

    /// <summary>How long the swap retries while a viewer holds the file open, and how patiently.</summary>
    private static readonly TimeSpan SwapRetryDelay = TimeSpan.FromSeconds(2);
    private const int SwapAttempts = 5;

    /// <summary>
    /// The self-test points this at an executable that does not exist to drive the failure path;
    /// everything real launches ffmpeg by name, like every other subprocess here.
    /// </summary>
    internal static string Executable = Ffmpeg.Exe;
    internal static string ProbeExecutable = "ffprobe";

    private static readonly Channel<(string Path, double? Seconds, Action<string>? Log)> Queue =
        Channel.CreateUnbounded<(string, double?, Action<string>?)>();

    private static readonly object Gate = new();
    private static Task? _worker;
    private static int _outstanding;

    /// <summary>
    /// Queues a closed clip for indexing. Returns at once - the work happens on the one
    /// background worker, and a failure costs the clip nothing but its opening speed. The length
    /// is the recorder's own measurement where a recorder is doing the queueing, and null for a
    /// clip found on disk after the fact, whose only honest length is the file's own.
    /// </summary>
    public static void Enqueue(string path, TimeSpan? length, Action<string>? log)
    {
        lock (Gate)
        {
            _outstanding++;
            _worker ??= Task.Run(WorkAsync);
        }

        Queue.Writer.TryWrite((path, length?.TotalSeconds, log));
    }

    /// <summary>
    /// Waits, up to a point, for everything queued to finish. Called at shutdown because the
    /// clips closed then are the ones somebody is most likely to open next - and bounded, because
    /// a stop that hangs on a remux is worse than a clip that opens slowly. Anything unfinished
    /// stays fragmented, which plays.
    /// </summary>
    public static async Task DrainAsync(TimeSpan patience)
    {
        var deadline = DateTimeOffset.UtcNow + patience;

        while (DateTimeOffset.UtcNow < deadline)
        {
            lock (Gate) { if (_outstanding == 0) return; }
            await Task.Delay(200);
        }
    }

    private static async Task WorkAsync()
    {
        await foreach (var (path, seconds, log) in Queue.Reader.ReadAllAsync())
        {
            try { RemuxNow(path, seconds, log); }
            catch (Exception ex)
            {
                log?.Invoke($"clip: could not index {Path.GetFileName(path)} - {ex.Message}; " +
                            "it stays fragmented, which plays and opens slowly");
            }

            // And its picture, on the same worker and for the same reason. The archive renders
            // one on first view and caches it, which sounds sufficient and is not: the clips
            // anybody opens the archive to look at are the ones just recorded, so on a busy site
            // every card on the first screen is a fresh ffmpeg seek into a 4K file. Measured
            // 2026-08-27: of the 200 newest clips here, NONE had a thumbnail.
            //
            // Deliberately after the remux rather than before, so the picture is taken from the
            // indexed file - and deliberately not fatal, because a clip with no thumbnail is a
            // card with no picture, while a clip that never got indexed is one that takes half a
            // minute to open.
            try { await ThumbnailAsync(path, log); }
            catch (Exception ex)
            {
                log?.Invoke($"clip: could not draw a thumbnail for {Path.GetFileName(path)} - " +
                            $"{ex.Message}; the archive will render one when somebody looks");
            }
            finally { lock (Gate) _outstanding--; }
        }
    }

    /// <summary>
    /// Draws the clip's thumbnail if it has none, taking the moment from the sidecar the recorder
    /// has already written - so the picture is of the trigger rather than of the pre-roll.
    ///
    /// <para>A clip with no readable sidecar still gets one, from the fallback moment. The
    /// alternative is no picture at all for exactly the clips whose index entry was lost, which
    /// are the ones somebody is most likely to be hunting for.</para>
    /// </summary>
    private static async Task ThumbnailAsync(string clipPath, Action<string>? log)
    {
        if (File.Exists(ClipThumbnail.PathFor(clipPath))) return;

        var (triggerAt, seconds) = (0.0, 0.0);

        try
        {
            var sidecar = ClipIndex.SidecarFor(clipPath);
            if (File.Exists(sidecar))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(await File.ReadAllTextAsync(sidecar));
                if (doc.RootElement.TryGetProperty("triggerAt", out var t)) triggerAt = t.GetDouble();
                if (doc.RootElement.TryGetProperty("seconds", out var d)) seconds = d.GetDouble();
            }
        }
        catch { /* no sidecar, or an unreadable one - the fallback moment still gives a picture */ }

        if (await ClipThumbnail.EnsureAsync(clipPath, triggerAt, seconds))
            log?.Invoke($"clip: drew the thumbnail for {Path.GetFileName(clipPath)}");
    }

    /// <summary>Where a clip's remux is written before the swap.</summary>
    public static string TempPathFor(string clipPath) => clipPath + TempSuffix;

    /// <summary>
    /// The one command, pinned by the self-test: a stream copy into an explicit container -
    /// explicit because the temp's extension names none - and never an encoder anywhere in it.
    /// </summary>
    public static string Arguments(string clipPath, string tempPath, string container) =>
        $"-nostdin -v error -y -i \"{clipPath}\" -c copy -f {container} \"{tempPath}\"";

    /// <summary>
    /// Whether a clip should be rewritten at all. A held clip is left byte-for-byte as recorded -
    /// a hold is a promise that the footage is preserved, and rewriting its container after the
    /// promise is not this worker's call, however identical the encoded bytes.
    /// </summary>
    public static bool ShouldRemux(string clipPath) =>
        File.Exists(clipPath) && !Holds.IsHeld(clipPath);

    /// <summary>
    /// Whether the remux read back as the clip it claims to be. Zero and unreadable both fail -
    /// an unreadable file measures zero on both sides of any comparison with itself, which is how
    /// a corrupt export once passed its own check.
    ///
    /// <para><b>Compared against the original file's own duration, not the recorder's wall
    /// clock.</b> The file's duration is the sum of its RTP-derived sample durations - the
    /// camera's media clock - and the recorder's length is arrival time, and on this fleet the
    /// two genuinely disagree: measured 63.3s against 60.0s on one cam-25 clip, the Reolink
    /// bursty-clock fact seen from another angle. The rewrite carries the same samples as the
    /// original, so same instrument against same instrument is the honest comparison and it can
    /// be tight. The wall clock is only the fallback for an original that will not probe, and
    /// loose, because there it is comparing two different clocks.</para>
    /// </summary>
    public static bool PlausibleOutput(double? remuxSeconds, double? originalSeconds, double? recordedSeconds)
    {
        if (remuxSeconds is not { } remux || remux <= 0) return false;

        if (originalSeconds is { } original && original > 0)
            return Math.Abs(remux - original) <= 0.5;

        // With no original to compare and no recorded length either, nothing can vouch for the
        // rewrite, and unsure keeps the original - the direction everything here fails in.
        return recordedSeconds is { } recorded
            && Math.Abs(remux - recorded) <= Math.Max(5.0, recorded * 0.10);
    }

    /// <summary>
    /// Puts the remux in the clip's place, atomically for readers: one same-volume replace, never
    /// a delete-then-rename with a gap in it. Retries briefly for a viewer holding the file open;
    /// gives up cleanly, deleting the temp, so failure leaves exactly what existed before.
    /// </summary>
    public static bool Swap(string tempPath, string clipPath)
    {
        for (var attempt = 1; attempt <= SwapAttempts; attempt++)
        {
            try
            {
                File.Replace(tempPath, clipPath, destinationBackupFileName: null);
                return true;
            }
            catch (FileNotFoundException) { break; }             // the clip is gone; nothing to improve
            catch (IOException) when (attempt < SwapAttempts)
            {
                Thread.Sleep(SwapRetryDelay);
            }
            catch (IOException) { break; }
        }

        try { File.Delete(tempPath); } catch { }
        return false;
    }

    /// <summary>
    /// Rewrites one clip now, on the calling thread, and says whether it happened. What the
    /// background worker runs per queued close, and what the reindex sweep runs per file - one
    /// implementation, so the recovery path and the ordinary path cannot come to disagree about
    /// what a rewrite must survive before it replaces a clip.
    /// </summary>
    public static bool RemuxNow(string clipPath, double? recordedSeconds, Action<string>? log)
    {
        if (!ShouldRemux(clipPath)) return false;

        var temp = TempPathFor(clipPath);
        try { File.Delete(temp); } catch { }                      // a stray from an interrupted run

        var started = DateTimeOffset.UtcNow;

        // mp4 first; mov only when mp4 refuses, which on this wire format means a G.711 audio
        // track. Both are stream copies of the same boxes and both play in the pages.
        var container = "mp4";
        if (!RunFfmpeg(clipPath, temp, container))
        {
            try { File.Delete(temp); } catch { }
            container = "mov";
            if (!RunFfmpeg(clipPath, temp, container))
            {
                try { File.Delete(temp); } catch { }
                log?.Invoke($"clip: could not index {Path.GetFileName(clipPath)} - ffmpeg refused " +
                            "both containers; it stays fragmented, which plays and opens slowly");
                return false;
            }
        }

        if (!PlausibleOutput(ProbeSeconds(temp), ProbeSeconds(clipPath), recordedSeconds))
        {
            try { File.Delete(temp); } catch { }
            log?.Invoke($"clip: could not index {Path.GetFileName(clipPath)} - the rewrite did not " +
                        "read back as the same length; it stays fragmented");
            return false;
        }

        if (!Swap(temp, clipPath))
        {
            log?.Invoke($"clip: could not index {Path.GetFileName(clipPath)} - something held it " +
                        "open too long; it stays fragmented");
            return false;
        }

        var cost = DateTimeOffset.UtcNow - started;
        log?.Invoke($"clip: indexed {Path.GetFileName(clipPath)} for playback " +
                    $"({cost.TotalSeconds:0.0}s{(container == "mov" ? ", mov for its audio" : "")})");
        return true;
    }

    // ------------------------------------------------------------------ finding what was missed
    //
    // The queue above only ever hears about a clip whose close it witnessed. A power cut, a hard
    // kill or a crash mid-remux leaves clips on disk that never got their index - still playable,
    // still slow - and nothing about them announces itself. So the fragmented state is read off
    // the file rather than remembered anywhere: an fMP4 has moof boxes at the top level and an
    // indexed rewrite has none, which makes the question answerable for any clip however it came
    // to be, including one truncated mid-write by the power cut itself.

    /// <summary>
    /// Whether a file is still in the recorder's fragmented form, decided by walking its
    /// top-level boxes for a <c>moof</c>. A few reads and seeks, no ffmpeg. Anything unreadable
    /// or malformed answers false - unsure means leave it alone, the direction everything here
    /// fails in.
    /// </summary>
    public static bool IsFragmented(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var header = new byte[16];

            while (fs.Position + 8 <= fs.Length)
            {
                if (fs.Read(header, 0, 8) != 8) return false;

                var size = (long)((uint)(header[0] << 24 | header[1] << 16 | header[2] << 8 | header[3]));
                var type = System.Text.Encoding.ASCII.GetString(header, 4, 4);

                if (type == "moof") return true;

                if (size == 1)                                    // 64-bit largesize follows
                {
                    if (fs.Read(header, 8, 8) != 8) return false;
                    size = (long)((ulong)header[8] << 56 | (ulong)header[9] << 48 |
                                  (ulong)header[10] << 40 | (ulong)header[11] << 32 |
                                  (ulong)header[12] << 24 | (ulong)header[13] << 16 |
                                  (ulong)header[14] << 8 | header[15]);
                    if (size < 16) return false;
                    fs.Seek(size - 16, SeekOrigin.Current);
                }
                else if (size == 0) return false;                 // "to end of file" - the last box
                else if (size < 8) return false;                  // malformed; leave it alone
                else fs.Seek(size - 8, SeekOrigin.Current);
            }

            return false;
        }
        catch { return false; }
    }

    /// <summary>One clip's standing, as the sweep and the startup catch-up both see it.</summary>
    public sealed record SurveyEntry(string Path, string Camera, string Day, long Bytes,
                                     bool Fragmented, bool Held, bool Open)
    {
        /// <summary>Fragmented and free to fix - not held, and not being written this minute.</summary>
        public bool Wants => Fragmented && !Held && !Open;
    }

    /// <summary>
    /// A file written to within this window is treated as open: the clip being recorded right
    /// now, whose index arrives the moment it closes. Wider than the archive's own 30s notion of
    /// "recording" so the sweep and the worker cannot race over a clip that closed seconds ago.
    /// </summary>
    public static readonly TimeSpan OpenWindow = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Walks the clip tier and says what each file is - fragmented, indexed, held, or open. The
    /// one implementation both the <c>reindex</c> command and the startup catch-up read, so the
    /// tool and the recorder cannot come to disagree about which clips want fixing. Cameras come
    /// from the config, the same rule retention follows: what is not configured is not touched.
    /// </summary>
    public static List<SurveyEntry> Survey(OpenTrueViewConfig config, DateTime? firstDay, string? camera,
                                           DateTimeOffset now)
    {
        var entries = new List<SurveyEntry>();

        foreach (var cam in config.Cameras)
        {
            if (camera is not null && !cam.Id.Equals(camera, StringComparison.OrdinalIgnoreCase)) continue;

            var camDir = Path.Combine(config.Storage.Root, cam.Id);
            if (!Directory.Exists(camDir)) continue;

            foreach (var dayDir in Directory.EnumerateDirectories(camDir))
            {
                var day = Path.GetFileName(dayDir);
                if (FootageTree.DayOf(day) is not { } date) continue;
                if (firstDay is { } first && date < DateOnly.FromDateTime(first)) continue;

                foreach (var file in Directory.EnumerateFiles(dayDir, "*.mp4"))
                {
                    FileInfo info;
                    try { info = new FileInfo(file); if (!info.Exists) continue; }
                    catch { continue; }

                    var open = now - info.LastWriteTimeUtc < OpenWindow;
                    var held = Holds.IsHeld(file);

                    // Open files are not parsed at all: the one being written changes under the
                    // walk, and its answer is decided by its close, not by this.
                    var fragmented = !open && IsFragmented(file);

                    entries.Add(new SurveyEntry(file, cam.Id, day, info.Length, fragmented, held, open));
                }
            }
        }

        return entries;
    }

    /// <summary>
    /// What a starting recorder does about clips a previous run left fragmented - a power cut, a
    /// hard kill, a crash mid-rewrite. Yesterday and today only: that is where a stopped run's
    /// orphans live, and the deep archive is <c>reindex</c>'s business, at somebody's instruction
    /// rather than as a side effect of every start. Queued onto the same worker as ordinary
    /// closes, one ffmpeg at a time, and every rule about holds, read-back and failure applies
    /// unchanged.
    /// </summary>
    public static int EnqueueBacklog(OpenTrueViewConfig config, Action<string>? log)
    {
        var wanted = Survey(config, DateTime.Today.AddDays(-1), camera: null, DateTimeOffset.UtcNow)
            .Where(e => e.Wants)
            .OrderBy(e => e.Path, StringComparer.Ordinal)
            .ToList();

        foreach (var e in wanted)
            Enqueue(e.Path, length: null, log);

        return wanted.Count;
    }

    private static bool RunFfmpeg(string clipPath, string tempPath, string container)
    {
        var psi = new System.Diagnostics.ProcessStartInfo(Executable, Arguments(clipPath, tempPath, container))
        {
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        System.Diagnostics.Process? p;
        try { p = System.Diagnostics.Process.Start(psi); }
        catch { return false; }                     // an unresolvable ffmpeg is a failure, not a crash
        if (p is null) return false;

        using var _ = p;

        // Drain stderr so a chatty failure cannot deadlock the pipe, then wait. Ten minutes of 4K
        // is a couple of hundred MB of sequential I/O; two minutes of patience is far above it.
        var stderr = p.StandardError.ReadToEnd();
        if (!p.WaitForExit((int)TimeSpan.FromMinutes(2).TotalMilliseconds))
        {
            try { p.Kill(entireProcessTree: true); } catch { }
            return false;
        }

        return p.ExitCode == 0 && File.Exists(tempPath) && new FileInfo(tempPath).Length > 0;
    }

    /// <summary>The read-back: what the rewritten file says it runs for, or null when it cannot say.</summary>
    private static double? ProbeSeconds(string path)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo(ProbeExecutable,
                $"-v error -show_entries format=duration -of default=nw=1:nk=1 \"{path}\"")
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return null;

            var output = p.StandardOutput.ReadToEnd();
            p.StandardError.ReadToEnd();
            if (!p.WaitForExit((int)TimeSpan.FromSeconds(30).TotalMilliseconds))
            {
                try { p.Kill(entireProcessTree: true); } catch { }
                return null;
            }

            return double.TryParse(output.Trim(), System.Globalization.CultureInfo.InvariantCulture, out var s)
                ? s : null;
        }
        catch { return null; }
    }
}

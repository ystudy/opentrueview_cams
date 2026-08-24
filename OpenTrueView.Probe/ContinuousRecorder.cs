namespace OpenTrueView.Probe;

/// <summary>
/// The part of <see cref="ContinuousOptions"/> a running recorder can be told about - the same
/// arrangement, and for the same reason, as <see cref="ClipTimings"/> on the clip tier: the
/// options record a continuous recorder is using is assembled per recorder, with the directory
/// bolted on, and thrown away when that recorder is replaced, so there is nothing durable for a
/// holder to merge into. Carrying only the live field makes "nothing but live settings is
/// applied" true by construction.
///
/// <para>One field for now, and a record rather than a bare <see cref="TimeSpan"/> so that the
/// holder can swap it in a single assignment - a struct cannot be volatile - and so that the
/// second live thing about this tier has somewhere to go.</para>
///
/// <para><b>Not <see cref="ContinuousOptions.Keep"/></b>, which looks live in kind because it is
/// read per frame and is not: whether the substream is written decides, with the motion mode,
/// whether the substream is opened at all, so it is a pipeline rather than a decision made
/// against one.</para>
/// </summary>
/// <param name="SegmentLength">How long each file covers, read at the rotation test.</param>
public sealed record ContinuousTimings(TimeSpan SegmentLength);

public sealed record ContinuousOptions
{
    /// <summary>
    /// How long each file covers. Short segments cost more files and slightly more overhead;
    /// long ones mean a power cut loses more of the segment in flight and a request for one
    /// minute of footage drags a much larger file off disk. Five minutes is the compromise:
    /// 288 files per camera per day, about 20 MB each at typical substream bitrates.
    /// </summary>
    public TimeSpan SegmentLength { get; init; } = TimeSpan.FromMinutes(RecordingDefaults.SegmentMinutes);

    /// <summary>
    /// The part of this record a running recorder can be told about. See
    /// <see cref="ContinuousTimings"/>, and <see cref="ClipOptions.Timings"/> for the same idea
    /// on the other tier.
    /// </summary>
    public ContinuousTimings Timings => new(SegmentLength);

    /// <summary>
    /// Whether the substream is written to disk at all, as opposed to only being watched.
    ///
    /// <para><b>These are two jobs and they were one flag until this was split.</b> The substream
    /// is where motion detection reads its pixels - decoding 4K for fourteen cameras is not
    /// viable and decoding 640x360 is - and it is separately a safety net against everything the
    /// detector misses. Tying them together meant a site that did not want 352x240 footage on
    /// disk could not have pixel detection either, and a site that wanted detection was made to
    /// keep the footage.</para>
    ///
    /// <para>With this false the stream is still pulled, still depacketised and still handed to
    /// <see cref="ContinuousRecorder.FrameReceived"/>; nothing is opened and nothing is written.
    /// It costs the same one RTSP session either way.</para>
    ///
    /// <para><b>What it gives up is real and worth stating where somebody will read it.</b> The
    /// clips are only ever what a detector decided was worth keeping, so with the net off, a
    /// moment nothing triggered on did not happen as far as this archive is concerned. That is a
    /// site's decision - substream footage is poor evidence and good insurance - and it is the
    /// reason this is a switch rather than a deletion.</para>
    /// </summary>
    public bool Keep { get; init; } = true;

    public string OutputDirectory { get; init; } = ".";

    /// <summary>Resolved per segment, so a recorder up for weeks files each day under its own date.</summary>
    public Func<DateTimeOffset, string>? DirectoryFor { get; init; }

    /// <summary>
    /// Below this much free space the continuous tier stops writing, while motion clips carry
    /// on. That asymmetry is deliberate - see the class comment.
    /// </summary>
    public long MinFreeBytes { get; init; }

    public string ResolveDirectory(DateTimeOffset segmentStart)
    {
        var dir = DirectoryFor?.Invoke(segmentStart) ?? OutputDirectory;
        Directory.CreateDirectory(dir);
        return dir;
    }
}

public sealed record ContinuousSegment(string Path, DateTimeOffset Started, TimeSpan Length, int Frames, long Bytes);

/// <summary>
/// Records a camera's substream continuously, in fixed-length fragmented MP4 segments.
///
/// This is the safety net. Motion-triggered recording always eventually loses the one incident
/// that mattered - the detector was misconfigured, the zone excluded the doorway, the camera
/// published its detection under a topic nothing recognised. The substream is cheap enough
/// that keeping all of it is affordable where keeping all of the main stream is not: on this
/// fleet a 4K H.265 main stream runs 4-8 Mbps while its substream runs 64-512 kbps, so the
/// safety net costs roughly a tenth of what it insures.
///
/// Two consequences shape the design:
///
/// <list type="bullet">
/// <item><b>It is the expendable tier.</b> When the disk runs low this stops writing and
///       motion clips do not, and retention expires continuous footage on its own shorter
///       schedule. Evidence of a known incident outranks footage of a day when nothing
///       happened.</item>
/// <item><b>It is also the motion source.</b> The substream is what any future detection tier
///       - pixel difference or ONNX - will run on, because decoding 4K at 6 fps for sixteen
///       cameras is not viable and decoding 640x360 is. <see cref="FrameReceived"/> is that
///       seam, and it keeps firing even when writing has been paused for disk space, because
///       stopping detection is not what running out of disk should mean.</item>
/// </list>
///
/// Each segment is a standalone fMP4 with its own init segment, so any one of them plays on
/// its own and a truncated one still plays up to its last complete fragment.
/// </summary>
/// <param name="options">
/// What this recorder starts with, and everything about it that cannot change while it runs.
/// </param>
/// <param name="live">
/// The per-camera settings it may be told about, or null for a caller that has none.
/// </param>
/// <param name="space">
/// The site-wide retention policy, read through for the free-space floor rather than captured.
///
/// <para>The floor is <c>storage.minFreeGb</c>, which has been advertised as live since the
/// retention clocks were - and it has two consumers, not one. The sweep reads it through
/// <see cref="LiveRetention"/> and this tier is the other: it is the thing that stops writing
/// when the floor is crossed. Reading it from the record this recorder was built with meant the
/// setting was live for the half that deletes and stale for the half that stops, which is the
/// worse half to be wrong about on a volume that fills in days.</para>
/// </param>
public sealed class ContinuousRecorder(
    Uri rtspUrl,
    string user,
    string pass,
    ContinuousOptions options,
    LiveSettings? live = null,
    LiveRetention? space = null)
{
    private static readonly TimeSpan SpaceCheckInterval = TimeSpan.FromSeconds(30);

    public event Action<string>? Log;

    /// <summary>
    /// Every assembled frame, whether or not it was written. The hook for the motion tier that
    /// does not exist yet; deliberately raised before any disk work so a slow disk cannot
    /// delay detection.
    /// </summary>
    public event Action<EncodedFrame>? FrameReceived;

    public List<ContinuousSegment> Segments { get; } = [];
    public int FramesSeen { get; private set; }
    public long BytesWritten { get; private set; }

    /// <summary>
    /// Frames dropped because the disk was below the free-space floor. A fault, and reported.
    ///
    /// <para>Deliberately <b>not</b> incremented for frames that were never going to be written
    /// because <see cref="ContinuousOptions.Keep"/> is off - see <see cref="FramesNotKept"/>. One
    /// counter for both would be a number under a name that no longer described half of what it
    /// counted, and the run summary would report a healthy site as short of disk.</para>
    /// </summary>
    public int FramesNotWritten { get; private set; }

    /// <summary>
    /// Frames watched for motion and deliberately not kept. Normal operation, not a fault.
    /// </summary>
    public int FramesNotKept { get; private set; }

    public string? Codec { get; private set; }

    public async Task RunAsync(TimeSpan duration, CancellationToken ct = default)
    {
        using var life = CancellationTokenSource.CreateLinkedTokenSource(ct);

        if (duration > TimeSpan.Zero && duration.TotalMilliseconds < int.MaxValue)
            life.CancelAfter(duration);

        using var client = new RtspClient(rtspUrl, user, pass);
        await client.ConnectAsync(life.Token);

        var video = (await client.DescribeAsync(life.Token)).FirstOrDefault(m => m.IsVideo)
            ?? throw new RtspException("No video media in the SDP.");

        // The SDP, never the configured codec. ONVIF has been caught on this fleet reporting
        // an H.265 encoder as H.264, and picking the wrong depacketiser produces a file that
        // looks plausible until something tries to decode it.
        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            var other => throw new RtspException($"Unsupported codec '{other}'.")
        };
        depack.SeedParameterSets(video.ParameterSets);
        Codec = video.Codec;

        // Watches the camera's own clock and takes over if it stops. See RtpClockRepair - three
        // of the four Reolinks here stopped advancing theirs, and the result was segments holding
        // every frame and no timing at all.
        var rtpClock = new RtpClockRepair(video.ClockRate);
        rtpClock.Log += m => Log?.Invoke("continuous: " + m);

        await client.SetupAsync(video, life.Token);
        await client.PlayAsync(life.Token);

        Log?.Invoke(options.Keep
            ? $"continuous: {video.Codec}, {options.SegmentLength.TotalMinutes:0.#}m segments"
            : $"substream: {video.Codec}, watched for motion and not kept");

        Fmp4Writer? writer = null;
        FileStream? file = null;
        string? path = null;
        var gop = new List<EncodedFrame>();

        DateTimeOffset segmentStart = default;

        // Latched when a segment opens and used until it closes. See where it is assigned.
        var segment = options.Timings;
        var segmentFrames = 0;
        long segmentBytes = 0;

        var lastFrameUtc = default(DateTimeOffset);
        var paused = false;
        var nextSpaceCheck = DateTimeOffset.UtcNow;

        try
        {
            await foreach (var packet in client.ReadPacketsAsync(life.Token))
            {
                if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                    is not { } raw) continue;

                var frame = rtpClock.Correct(raw);

                FramesSeen++;
                lastFrameUtc = frame.Utc;
                FrameReceived?.Invoke(frame);

                // Watching without keeping. Everything above this line has already happened -
                // the frame was depacketised, its clock corrected and handed to the detector -
                // so the substream costs exactly what it did before and leaves nothing behind.
                // Bailing here also skips the space check below: a tier that never writes has
                // no business polling the disk, or logging "PAUSED" about footage it does not
                // keep at exactly the moment somebody is diagnosing a full volume.
                if (!options.Keep) { FramesNotKept++; continue; }

                // Checked on a timer rather than per frame: DriveInfo is a syscall and this
                // loop runs at the substream's full frame rate for every camera at once.
                if (DateTimeOffset.UtcNow >= nextSpaceCheck)
                {
                    nextSpaceCheck = DateTimeOffset.UtcNow + SpaceCheckInterval;
                    var nowPaused = IsBelowFloor();

                    if (nowPaused != paused)
                    {
                        paused = nowPaused;
                        Log?.Invoke(paused
                            ? "continuous: PAUSED - free space is below the floor. Motion clips continue; " +
                              "the retention sweep should reclaim space shortly."
                            : "continuous: resumed, free space recovered");

                        if (paused && writer is not null)
                        {
                            Close(ref writer, ref file, ref path, gop, segmentStart, lastFrameUtc, segmentFrames, segmentBytes);
                            segmentFrames = 0;
                            segmentBytes = 0;
                        }
                    }
                }

                if (paused) { FramesNotWritten++; continue; }

                // A segment can only begin on a keyframe - that is the only place a fragment
                // may legally start, and it is what makes a truncated segment still play.
                if (frame.IsKeyframe)
                {
                    if (writer is not null)
                    {
                        if (gop.Count > 0) { writer.WriteFragment(gop); gop.Clear(); }

                        if (frame.Utc - segmentStart >= segment.SegmentLength)
                        {
                            Close(ref writer, ref file, ref path, gop, segmentStart, lastFrameUtc, segmentFrames, segmentBytes);
                            segmentFrames = 0;
                            segmentBytes = 0;
                        }
                    }

                    if (writer is null)
                    {
                        segmentStart = frame.Utc;

                        // The one point at which a live change is picked up, so a file rotates on
                        // the length it began with. Reading it at the test instead would cut the
                        // open segment short the moment somebody lowered it, and stretch it the
                        // moment they raised it - a file whose length is neither the old setting
                        // nor the new one.
                        segment = live?.Segment ?? options.Timings;

                        path = Path.Combine(options.ResolveDirectory(segmentStart),
                            $"cont-{segmentStart.ToLocalTime():yyyyMMdd-HHmmss}.mp4");

                        file = Fmp4Writer.CreateOutput(path);
                        writer = new Fmp4Writer(file, video.Codec!, depack.ParameterSets);

                        if (writer.Width == 0 || writer.Height == 0)
                        {
                            // No usable SPS yet. Drop the empty file rather than leave a
                            // zero-sized track on disk that no player will open.
                            file.Dispose(); file = null; writer = null;
                            try { File.Delete(path); } catch { }
                            path = null;
                            continue;
                        }

                        writer.WriteInitSegment();
                    }
                }

                if (writer is null) continue;   // still waiting for the first keyframe

                gop.Add(frame);
                segmentFrames++;
                segmentBytes += frame.Size;
            }
        }
        catch (OperationCanceledException) { }
        catch (RtspException ex) { Log?.Invoke($"continuous: {ex.Message}"); }
        finally
        {
            // Whatever is open is still worth keeping. It is fMP4, so everything already
            // flushed is playable.
            if (writer is not null)
                Close(ref writer, ref file, ref path, gop, segmentStart, lastFrameUtc, segmentFrames, segmentBytes);

            await client.TeardownAsync(CancellationToken.None);

            // A camera replaying other sessions' streams onto ours is worth saying out loud. It
            // is silent otherwise, and the frames it injects are the kind that end up in a file
            // as real timing - see RtspClient.ReadPacketsAsync.
            if (client.ForeignPackets > 0)
                Log?.Invoke($"warning: dropped {client.ForeignPackets} RTP packets from other " +
                            "sources - this camera is replaying stale sessions onto our connection");

            // Said again at the end, because the verdict is reached once and a run is long. An
            // operator reading the tail of a night's log should not have to scroll back an hour to
            // find out the footage was timed from arrival.
            if (rtpClock.Summary() is { } clockNote) Log?.Invoke("warning: " + clockNote);
        }
    }

    /// <summary>
    /// Closes the current segment. The end time is passed in rather than taken from the
    /// pending fragment: by the time a rotation happens that buffer has usually just been
    /// flushed, and reading the length back off an empty list yields a zero-length segment.
    /// </summary>
    private void Close(
        ref Fmp4Writer? writer, ref FileStream? file, ref string? path,
        List<EncodedFrame> gop, DateTimeOffset started, DateTimeOffset last, int frames, long bytes)
    {
        if (writer is null || file is null || path is null) return;

        if (gop.Count > 0) { writer.WriteFragment(gop); gop.Clear(); }

        file.Dispose();

        Segments.Add(new ContinuousSegment(path, started, last - started, frames, bytes));
        BytesWritten += bytes;

        Log?.Invoke($"continuous: wrote {Path.GetFileName(path)} - " +
                    $"{(last - started).TotalMinutes:0.0}m, {frames} frames, {bytes / 1024.0 / 1024:0.0} MB");

        writer = null;
        file = null;
        path = null;
    }

    private bool IsBelowFloor()
    {
        // Through the holder where there is one, so a floor raised or lowered while this runs is
        // acted on at the next check rather than at the next restart. See the constructor.
        var floor = space is null
            ? options.MinFreeBytes
            : space.Storage.MinFreeGb * 1024L * 1024 * 1024;

        if (floor <= 0) return false;

        // An unreadable volume must not silently stop the safety net; if free space cannot be
        // determined, keep recording and let the retention sweep complain.
        return Retention.FreeBytes(options.OutputDirectory) is { } free && free < floor;
    }
}

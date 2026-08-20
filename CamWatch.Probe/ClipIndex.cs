using System.Text.Json;
using System.Text.Json.Serialization;

namespace CamWatch.Probe;

/// <summary>One clip, as the archive sees it.</summary>
public sealed record ClipEntry
{
    /// <summary>Camera id, taken from the directory the clip sits in.</summary>
    [JsonIgnore] public string Camera { get; init; } = "";

    [JsonIgnore] public string Path { get; init; } = "";

    /// <summary>
    /// Stable handle for a clip, safe to put in a URL: <c>{camera}/{yyyy-MM-dd}/{file}</c>.
    /// Derived from where the clip is rather than stored, so it cannot drift from the tree, and
    /// it is the same key whether the entry came from a sidecar or from the bare file.
    /// </summary>
    [JsonIgnore] public string Id { get; init; } = "";

    public DateTimeOffset Started { get; init; }
    public double Seconds { get; init; }
    public long Bytes { get; init; }
    public int Frames { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public string? Codec { get; init; }

    /// <summary>What raised the trigger - an object class, or the source that reported it.</summary>
    public string? Trigger { get; init; }

    /// <summary>Seconds into the clip at which the trigger fired. The pre-roll, as it came out.</summary>
    public double TriggerAt { get; init; }

    /// <summary>False when there was no sidecar and this was read off the file itself.</summary>
    [JsonIgnore] public bool FromSidecar { get; init; }

    /// <summary>
    /// Whether this clip is being written right now.
    ///
    /// <para>Answered from the filesystem alone, because the archive is the footage tree and
    /// nothing else: a clip has no sidecar until it closes, so <b>no sidecar plus a write in the
    /// last half-minute</b> is a clip in progress. Anything older than that with no sidecar is a
    /// clip whose recorder died - a different thing entirely, and the two used to be
    /// indistinguishable in the listing: both show a length of zero, because the length is one of
    /// the things the sidecar carries.</para>
    ///
    /// <para>It matters most exactly when the archive matters most. A clip merges for as long as
    /// motion continues, up to ten minutes, so an incident unfolding now is a zero-length entry
    /// for as long as it lasts - and telling someone "this is recording" rather than showing them
    /// a card that looks broken is the difference between watching it and losing confidence in
    /// the archive.</para>
    /// </summary>
    [JsonIgnore] public bool Recording { get; init; }

    /// <summary>
    /// On legal hold: retention will not delete this, whatever the policy says and however full
    /// the disk gets. Read from the tree like everything else here - the marker sits beside the
    /// clip, so it survives a copy to another disk and cannot drift from the footage.
    /// </summary>
    [JsonIgnore] public bool Held { get; init; }

    [JsonIgnore] public DateTimeOffset Ended => Started + TimeSpan.FromSeconds(Seconds);
}

/// <summary>
/// The clip archive, read from the footage tree.
///
/// <para><b>Why the tree and not a database.</b> The disk is already the authority here: clips
/// are filed under <c>{root}/{camera}/{yyyy-MM-dd}/</c> precisely so retention can be a directory
/// delete, and every design decision above rests on that. An index that lives beside the footage
/// inherits all of it for free - it is deleted when the footage is deleted, it survives a copy to
/// another disk, it needs no service running, no schema migration and no NuGet package, and it
/// can always be rebuilt by walking the tree.</para>
///
/// <para>A database buys query power this does not need yet. Fourteen cameras at even a hundred
/// clips a day for thirty days is forty-odd thousand entries - a listing, not a query problem.
/// The seam to add one later is this class: everything above it asks <see cref="Query"/> for
/// clips and never touches the filesystem, so swapping the store changes one file.</para>
///
/// <para><b>Two sources, and the fallback matters more than the fast path.</b> Where a sidecar
/// exists it carries what only the recorder ever knew: the trigger time within the clip, what
/// raised it, the frame count. Where one does not - a clip written before this existed, or one
/// whose sidecar was lost - the entry is reconstructed from the filename and the file itself.
/// That is the difference between an archive with holes in it and an archive that is merely less
/// detailed in places, and for an evidence store it is the whole ballgame.</para>
/// </summary>
public static class ClipIndex
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public const string SidecarExtension = ".json";

    public static string SidecarFor(string clipPath) => clipPath + SidecarExtension;

    public static void WriteSidecar(ClipResult clip)
    {
        var entry = new ClipEntry
        {
            Started = clip.Started,
            Seconds = Math.Round(clip.Length.TotalSeconds, 3),
            Bytes = clip.Bytes,
            Frames = clip.Frames,
            Width = clip.Width,
            Height = clip.Height,
            Codec = clip.Codec,
            Trigger = clip.Trigger,
            TriggerAt = Math.Round(clip.TriggerAt.TotalSeconds, 3)
        };

        // Temp file then replace, the same way the config is saved: a crash mid-write must not
        // leave a truncated sidecar that parses as a clip of zero length.
        var path = SidecarFor(clip.Path);
        var temp = path + ".tmp";

        File.WriteAllText(temp, JsonSerializer.Serialize(entry, Json));

        if (File.Exists(path)) File.Replace(temp, path, null);
        else File.Move(temp, path);
    }

    /// <summary>
    /// Lists clips, newest first.
    /// </summary>
    /// <param name="config">Supplies the footage root and the set of known cameras.</param>
    /// <param name="camera">One camera, or null for all of them.</param>
    /// <param name="from">Local date to start at, inclusive. Null means as far back as there is.</param>
    /// <param name="to">Local date to end at, inclusive.</param>
    /// <param name="limit">Most entries to return. The archive is browsed a page at a time.</param>
    public static List<ClipEntry> Query(
        CamWatchConfig config, string? camera = null,
        DateOnly? from = null, DateOnly? to = null, int limit = 500)
    {
        var results = new List<ClipEntry>();
        if (!Directory.Exists(config.Storage.Root)) return results;

        // Only configured cameras, matching retention's rule. A directory that is not a camera
        // we know about is somebody else's data and gets neither listed nor deleted.
        var cameras = config.Cameras
            .Where(c => camera is null || c.Id.Equals(camera, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();

        foreach (var id in cameras)
        {
            var cameraDir = System.IO.Path.Combine(config.Storage.Root, id);
            if (!Directory.Exists(cameraDir)) continue;

            // Day folders are named as dates, so the range filter is a directory-name comparison
            // and a month outside the window is never opened at all.
            foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
            {
                var name = System.IO.Path.GetFileName(dayDir);
                if (!DateOnly.TryParseExact(name, "yyyy-MM-dd", out var day)) continue;
                if (from is { } f && day < f) continue;
                if (to is { } t && day > t) continue;

                foreach (var file in Directory.EnumerateFiles(dayDir, "*.mp4"))
                    if (Read(file, id, name) is { } entry) results.Add(entry);
            }
        }

        results.Sort((a, b) => b.Started.CompareTo(a.Started));
        return limit > 0 && results.Count > limit ? results.GetRange(0, limit) : results;
    }

    public static ClipEntry? Find(CamWatchConfig config, string id)
    {
        // The id is a relative path, so it has to be treated as hostile: it arrives from a URL.
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return null;

        var (camera, day, file) = (parts[0], parts[1], parts[2]);

        if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", out _)) return null;
        if (!file.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)) return null;
        if (config.Find(camera) is not { } cam || !cam.Id.Equals(camera, StringComparison.Ordinal)) return null;

        // Rebuilt from validated components rather than by joining the caller's string, so a
        // traversal cannot survive: '..' fails the date and filename checks above, and nothing
        // from the request reaches Path.Combine unexamined.
        var path = System.IO.Path.Combine(config.Storage.Root, cam.Id, day, file);

        return File.Exists(path) ? Read(path, cam.Id, day) : null;
    }

    private static ClipEntry? Read(string path, string camera, string day)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return null;

        var id = $"{camera}/{day}/{info.Name}";
        var held = Holds.IsHeld(path);
        var sidecar = SidecarFor(path);

        if (File.Exists(sidecar))
        {
            try
            {
                if (JsonSerializer.Deserialize<ClipEntry>(File.ReadAllText(sidecar), Json) is { } e)
                    return e with
                    {
                        Camera = camera,
                        Path = path,
                        Id = id,
                        FromSidecar = true,
                        Held = held,

                        // The file on disk is the authority for its own size. A sidecar written
                        // before the last fragment was flushed would otherwise under-report it.
                        Bytes = info.Length
                    };
            }
            catch (JsonException) { /* fall through and read what the file itself can tell us */ }
        }

        return FromFile(info, camera, day, id) with { Held = held };
    }

    /// <summary>
    /// Everything recoverable without a sidecar and without opening the file. Deliberately does
    /// not shell out to ffprobe: the archive listing has to stay a directory walk, and paying a
    /// process launch per clip to recover a duration would make a month's listing unusable.
    /// </summary>
    private static ClipEntry FromFile(FileInfo info, string camera, string day, string id)
    {
        // Clips are named '<host>-yyyyMMdd-HHmmss.mp4' by the recorder, and the name is the
        // better source than the file timestamp: a copy between disks keeps its name and loses
        // its creation time.
        //
        // It is still not as good as a sidecar, and the difference is worth knowing. The name is
        // stamped when the clip *opens*, which is the moment of the trigger - but the clip itself
        // begins a whole pre-roll earlier. Measured on `.26`: file named 13:43:45, footage starts
        // 13:43:34. So a fallback entry is late by the pre-roll, which is exactly the interval
        // someone searching the archive for "just before it happened" cares about most.
        var stamp = ParseStamp(info.Name) ?? new DateTimeOffset(info.CreationTime);

        return new ClipEntry
        {
            Camera = camera,
            Path = info.FullName,
            Id = id,
            Started = stamp,
            Bytes = info.Length,
            FromSidecar = false,

            // Still being written, as against abandoned at zero length. Half a minute is
            // comfortably longer than the gap between fragments on the slowest camera here - 4 fps
            // with a 4s keyframe interval - and far shorter than any clip worth calling stale.
            Recording = DateTimeOffset.Now - new DateTimeOffset(info.LastWriteTime) < RecordingWindow
        };
    }

    /// <summary>How recently a sidecar-less clip must have been written to count as in progress.</summary>
    private static readonly TimeSpan RecordingWindow = TimeSpan.FromSeconds(30);

    private static DateTimeOffset? ParseStamp(string fileName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var i = stem.LastIndexOf('-');
        if (i <= 0) return null;

        var j = stem.LastIndexOf('-', i - 1);
        if (j < 0) return null;

        var text = stem[(j + 1)..];   // yyyyMMdd-HHmmss

        return DateTime.TryParseExact(text, "yyyyMMdd-HHmmss", null,
            System.Globalization.DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local))
            : null;
    }
}

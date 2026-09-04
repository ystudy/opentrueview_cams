using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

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

    /// <summary>
    /// What an outside classifier made of the scene when this clip was triggered, e.g.
    /// <c>person 0.91</c>. Null on every clip recorded without one, which is most of them.
    ///
    /// <para>Written whether or not it was acted on. That is the point of the observe mode: a
    /// week of these says whether the classifier is worth gating on, and no clip was lost to
    /// finding out.</para>
    /// </summary>
    public string? Subject { get; init; }

    /// <summary>Seconds into the clip at which the trigger fired. The pre-roll, as it came out.</summary>
    public double TriggerAt { get; init; }

    /// <summary>
    /// Present and true while the clip is still being written, absent once it has closed.
    ///
    /// <para><b>Why a sidecar exists before there is a length to put in it.</b> One used to be
    /// written only at close, which made "no sidecar" and "still being recorded" the same
    /// observation - and it left an open clip's start time recoverable only from its filename,
    /// which is stamped at the <i>trigger</i> and is therefore a whole pre-roll late. Measured on
    /// this fleet that is ten seconds and more. Anything mapping a wall clock onto such a file
    /// would be out by that much and would say nothing about it, which for evidence is worse than
    /// refusing outright. So the recorder writes what it already knows the moment it opens the
    /// clip - the true footage start above all - and fills in the length when it closes.</para>
    ///
    /// <para><see cref="Seconds"/> is 0 while this is true, because the length is the one thing
    /// that genuinely is not knowable yet. Anything needing the extent of an open clip has to
    /// measure the file, which is what <see cref="Export"/> does on a path that can afford one
    /// process launch, and what the archive listing deliberately does not.</para>
    /// </summary>
    public bool? Open { get; init; }

    /// <summary>False when there was no sidecar and this was read off the file itself.</summary>
    [JsonIgnore] public bool FromSidecar { get; init; }

    /// <summary>
    /// Whether this clip is being written right now.
    ///
    /// <para>Answered from the tree and nothing else, because the archive is the footage tree:
    /// <b>a sidecar saying <see cref="Open"/>, plus a write in the last half-minute</b>. Anything
    /// carrying that flag and not written to since is a clip whose recorder died - a different
    /// thing entirely, and one that can still be exported, because its sidecar recorded where its
    /// footage began before anything went wrong.</para>
    ///
    /// <para>A clip with <b>no sidecar at all</b> is older than this arrangement, or lost its
    /// index entry; the same half-minute rule is applied to it so the listing behaves as it always
    /// did. What cannot be recovered there is the start, and that is the one case an export still
    /// refuses.</para>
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

    /// <param name="open">
    /// True when the clip is still being written. The entry is then everything already known -
    /// the footage start, the trigger and where it fell, the picture shape - with the length left
    /// at zero and <see cref="ClipEntry.Open"/> set to say so. Called again at close with the
    /// length filled in, which replaces it.
    /// </param>
    public static void WriteSidecar(ClipResult clip, bool open = false)
    {
        var entry = new ClipEntry
        {
            Started = clip.Started,
            Seconds = open ? 0 : Math.Round(clip.Length.TotalSeconds, 3),
            Open = open ? true : null,
            Bytes = clip.Bytes,
            Frames = clip.Frames,
            Width = clip.Width,
            Height = clip.Height,
            Codec = clip.Codec,
            Trigger = clip.Trigger,
            TriggerAt = Math.Round(clip.TriggerAt.TotalSeconds, 3),
            Subject = clip.Subject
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
    /// <param name="fromTime">
    /// Start of a time-of-day window, or null for the whole day. Applied to every day in the
    /// range rather than once across it, so "22:00 to 06:00 over a fortnight" is fourteen nights
    /// and not one continuous stretch.
    /// </param>
    /// <param name="toTime">End of that window. Earlier than <paramref name="fromTime"/> means
    /// it wraps midnight, which is the case people actually ask for.</param>
    public static List<ClipEntry> Query(
        OpenTrueViewConfig config, string? camera = null,
        DateOnly? from = null, DateOnly? to = null, int limit = 500,
        TimeOnly? fromTime = null, TimeOnly? toTime = null)
    {
        var results = new List<ClipEntry>();
        if (!Directory.Exists(config.Storage.Root)) return results;

        // Only configured cameras, matching retention's rule. A directory that is not a camera
        // we know about is somebody else's data and gets neither listed nor deleted.
        var cameras = config.Cameras
            .Where(c => camera is null || c.Id.Equals(camera, StringComparison.OrdinalIgnoreCase))
            .Select(c => c.Id)
            .ToList();

        // Day folders first, across every camera, before a single file is opened. Reading an
        // entry costs a sidecar parse and a hold check, and the default listing - no window at
        // all, capped at a couple of hundred - used to pay that for every clip in the archive
        // and then throw most of them away. Walking the days newest-first lets it stop.
        var days = new List<(DateOnly Day, string Name, string Dir, string CameraId)>();

        foreach (var id in cameras)
        {
            var cameraDir = System.IO.Path.Combine(config.Storage.Root, id);
            if (!Directory.Exists(cameraDir)) continue;

            // Day folders are named as dates, so the range filter is a directory-name comparison
            // and a month outside the window is never opened at all.
            foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
            {
                var name = System.IO.Path.GetFileName(dayDir);
                if (FootageTree.DayOf(name) is not { } day) continue;
                if (from is { } f && day < f) continue;
                if (to is { } t && day > t) continue;

                days.Add((day, name, dayDir, id));
            }
        }

        days.Sort((a, b) => b.Day.CompareTo(a.Day));

        // A time-of-day window disables the early stop: it drops entries after they are read, so
        // a count reached says nothing about how many days still hold matches. The whole point of
        // filtering in the store is that the cap is spent on clips that matched.
        var stoppable = fromTime is null && toTime is null && limit > 0;

        // The day on which the limit was met. One more day is read past it, because a clip is
        // filed by the day its trigger fired while its footage - and its sidecar's Started -
        // reaches a pre-roll earlier: a clip filed just after midnight starts before it, so the
        // next-older folder can still hold an entry newer than one already collected. A folder
        // two or more days older cannot, and is never opened.
        DateOnly? enough = null;

        foreach (var group in days.GroupBy(d => d.Day))
        {
            if (enough is { } e && group.Key < e.AddDays(-1)) break;

            foreach (var (_, name, dir, id) in group)
                foreach (var file in Directory.EnumerateFiles(dir, "*.mp4"))
                    if (Read(file, id, name) is { } entry && Within(entry, fromTime, toTime))
                        results.Add(entry);

            if (stoppable && enough is null && results.Count >= limit) enough = group.Key;
        }

        results.Sort((a, b) => b.Started.CompareTo(a.Started));
        return limit > 0 && results.Count > limit ? results.GetRange(0, limit) : results;
    }

    /// <summary>
    /// The newest clip on a camera, as an id and nothing more - a face for the camera to be
    /// picked out by, so a filter can be a picture rather than a line of a dropdown.
    ///
    /// <para><b>Deliberately not a live snapshot.</b> The obvious source is the camera's own JPEG
    /// encoder, which is what the wall uses, and it would be the wrong one here: this is the
    /// archive, not a monitor, and drawing a filter strip would put fourteen snapshot requests on
    /// a fleet that is also recording, every time somebody opened the page to look at yesterday.
    /// A clip thumbnail is already on disk, already rendered, already cached hard by its endpoint,
    /// and it is a picture of the thing this page is about.</para>
    ///
    /// <para><b>And it costs two directory listings.</b> No sidecar is read and no file is
    /// opened: the newest day folder is a name comparison, and within one camera's day folder the
    /// filenames share a host prefix and carry <c>yyyyMMdd-HHmmss</c>, so newest is the last name
    /// in order. Reusing <see cref="Query"/> for this would read every sidecar of the newest day
    /// on every camera - hundreds of files, to draw fourteen thumbnails.</para>
    /// </summary>
    public static string? Poster(OpenTrueViewConfig config, string cameraId)
    {
        var cameraDir = System.IO.Path.Combine(config.Storage.Root, cameraId);
        if (!Directory.Exists(cameraDir)) return null;

        string? newestDay = null;

        foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
        {
            var name = System.IO.Path.GetFileName(dayDir);
            if (FootageTree.DayOf(name) is null) continue;

            // yyyy-MM-dd sorts chronologically as text, which is the whole reason the tree is
            // named that way.
            if (newestDay is null || string.CompareOrdinal(name, newestDay) > 0) newestDay = name;
        }

        if (newestDay is null) return null;

        string? newestFile = null;

        foreach (var file in Directory.EnumerateFiles(
                     System.IO.Path.Combine(cameraDir, newestDay), "*.mp4"))
        {
            var name = System.IO.Path.GetFileName(file);
            if (newestFile is null || string.CompareOrdinal(name, newestFile) > 0) newestFile = name;
        }

        return newestFile is null ? null : $"{cameraId}/{newestDay}/{newestFile}";
    }

    /// <summary>
    /// Whether a clip falls inside a time-of-day window.
    ///
    /// <para><b>Overlap, not start.</b> A clip is a span - up to ten minutes of it on this fleet,
    /// because motion merges - so asking whether it *started* inside the window would hide the
    /// clip that was running at the moment somebody is asking about. A clip opening at 21:57 and
    /// closing at 22:04 is exactly what "show me around ten" means. This is the same test
    /// <see cref="Export"/> already applies when it decides which files a window touches, and the
    /// two agreeing matters: otherwise a clip could be listed and not exportable, or the reverse.</para>
    ///
    /// <para><b>Both midnight cases are one case.</b> The window can wrap midnight (22:00 to
    /// 06:00) and the clip can cross it, and rather than four combinations this tests the window
    /// anchored on the day before, the clip's own day and the day after. Three cheap comparisons
    /// instead of a truth table nobody can check by reading.</para>
    /// </summary>
    internal static bool Within(ClipEntry clip, TimeOnly? fromTime, TimeOnly? toTime)
    {
        if (fromTime is not { } f || toTime is not { } t) return true;

        // Equal ends mean a whole day, which is the same as no filter. Reading it as a
        // zero-length window would answer "nothing" to a request that looks like "everything".
        if (f == t) return true;

        var started = clip.Started.LocalDateTime;

        // A clip still recording has no length yet, so its end equals its start. Given a
        // zero-width span every overlap test below is false and an incident unfolding right now
        // would vanish from a filtered listing - the one clip nobody can afford to lose.
        var ended = clip.Seconds > 0 ? clip.Ended.LocalDateTime : started.AddSeconds(1);

        for (var day = -1; day <= 1; day++)
        {
            var anchor = started.Date.AddDays(day);
            var open = anchor + f.ToTimeSpan();
            var close = anchor + t.ToTimeSpan();
            if (t < f) close = close.AddDays(1);

            if (started < close && ended > open) return true;
        }

        return false;
    }

    public static ClipEntry? Find(OpenTrueViewConfig config, string id)
    {
        // The id is a relative path, so it has to be treated as hostile: it arrives from a URL.
        var parts = id.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3) return null;

        var (camera, day, file) = (parts[0], parts[1], parts[2]);

        if (FootageTree.DayOf(day) is null) return null;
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

                        // An entry written at open says so, and is only a clip in progress while
                        // the file is still growing. One left flagged open by a recorder that died
                        // is not being recorded and must not be reported as though it were.
                        Recording = e.Open == true && RecentlyWritten(info),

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

            // Still being written, as against abandoned at zero length.
            Recording = RecentlyWritten(info)
        };
    }

    /// <summary>
    /// Written to recently enough to still be in progress. Half a minute is comfortably longer
    /// than the gap between fragments on the slowest camera here - 4 fps with a 4s keyframe
    /// interval - and far shorter than any clip worth calling stale.
    /// </summary>
    private static bool RecentlyWritten(FileInfo info) =>
        DateTimeOffset.Now - new DateTimeOffset(info.LastWriteTime) < RecordingWindow;

    /// <summary>How recently a sidecar-less clip must have been written to count as in progress.</summary>
    private static readonly TimeSpan RecordingWindow = TimeSpan.FromSeconds(30);

    // A clip is {host}-{stamp}.mp4, so the stamp sits after the second-to-last dash. Only the
    // locating lives here; reading the stamp is FootageTree's, shared with the segment index.
    private static DateTimeOffset? ParseStamp(string fileName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName);
        var i = stem.LastIndexOf('-');
        if (i <= 0) return null;

        var j = stem.LastIndexOf('-', i - 1);
        if (j < 0) return null;

        return FootageTree.ParseStamp(stem[(j + 1)..]);
    }
}

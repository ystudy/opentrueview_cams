using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>Why a piece of footage is being kept, and since when.</summary>
public sealed record Hold
{
    public DateTimeOffset Placed { get; init; }

    /// <summary>Who asked for it. Free text - this is a note to a future reader, not a login.</summary>
    public string? By { get; init; }

    public string? Reason { get; init; }

    /// <summary>The footage this protects. Set when a hold is listed, not when it is stored.</summary>
    [JsonIgnore] public string Id { get; init; } = "";

    [JsonIgnore] public string Path { get; init; } = "";

    [JsonIgnore] public long Bytes { get; init; }

    [JsonIgnore]
    public string Summary =>
        $"{Placed.LocalDateTime:yyyy-MM-dd HH:mm}" +
        (By is { Length: > 0 } ? $" by {By}" : "") +
        (Reason is { Length: > 0 } ? $" - {Reason}" : "");
}

/// <summary>
/// Legal hold: footage that retention must not delete, whatever the policy says and however full
/// the disk gets.
///
/// <para><b>Why this is not a flag in a database.</b> The archive is the footage tree, and a hold
/// inherits everything that decision already bought: it is deleted when the footage is deliberately
/// deleted, it survives a copy to another disk, it needs no service running, and it is visible to
/// anyone looking at the folder. A <c>&lt;file&gt;.hold</c> beside the footage is the same idea as
/// the sidecar beside the clip, for the same reasons.</para>
///
/// <para><b>Held footage does not move.</b> The tempting implementation is to shift a held clip
/// into a separate folder, because retention deletes whole directories and one held file inside a
/// day folder ends that property. It was rejected: an evidence file that changes path because
/// somebody flagged it invalidates every reference already made to it - an export, a case note, a
/// URL in an email. Instead <see cref="Retention"/> takes a slower per-file path for the few day
/// folders that contain a hold, and keeps the directory-delete fast path for every other day.</para>
///
/// <para><b>A hold has to beat the space pass, not just the calendar.</b> Age expiry is the easy
/// half. On this site the space pass is the policy actually in force - <c>retention --drill</c>
/// says the volume fills on day 15 and everything after that is deleted early, and all of it is
/// motion clips because this fleet keeps no substream to shed first - so a hold that only survived
/// the age sweep would protect nothing here at all.</para>
///
/// <para>The companions go with it: a held clip's sidecar and its thumbnail are protected too,
/// because a clip whose index entry was swept away is an evidence file nobody can find.</para>
/// </summary>
public static class Holds
{
    public const string Extension = ".hold";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string MarkerFor(string footagePath) => footagePath + Extension;

    public static bool IsHeld(string footagePath) => File.Exists(MarkerFor(footagePath));

    /// <summary>
    /// Places a hold. Idempotent by design: re-holding footage that is already held leaves the
    /// original note alone rather than overwriting when it was placed and why, because the first
    /// answer to "how long has this been protected" is the one that matters.
    /// </summary>
    public static Hold Place(string footagePath, string? reason = null, string? by = null)
    {
        var marker = MarkerFor(footagePath);

        if (Read(marker) is { } existing) return existing;

        var hold = new Hold { Placed = DateTimeOffset.Now, Reason = reason, By = by ?? Environment.UserName };

        var temp = marker + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(hold, Json));

        if (File.Exists(marker)) File.Replace(temp, marker, null);
        else File.Move(temp, marker);

        return hold;
    }

    /// <summary>Releases a hold. Returns false if there was not one.</summary>
    public static bool Release(string footagePath)
    {
        var marker = MarkerFor(footagePath);
        if (!File.Exists(marker)) return false;

        File.Delete(marker);
        return true;
    }

    public static Hold? Read(string markerPath)
    {
        if (!File.Exists(markerPath)) return null;

        try
        {
            return JsonSerializer.Deserialize<Hold>(File.ReadAllText(markerPath), Json);
        }
        catch
        {
            // A marker that will not parse still means "do not delete this". Losing the note is a
            // great deal better than losing the footage because the note was malformed.
            return new Hold { Placed = File.GetCreationTime(markerPath), Reason = "(unreadable note)" };
        }
    }

    /// <summary>Whether anything under this directory is held, at any depth.</summary>
    public static bool AnyUnder(string directory) =>
        Directory.Exists(directory)
        && Directory.EnumerateFiles(directory, "*" + Extension, SearchOption.AllDirectories).Any();

    /// <summary>
    /// The footage paths protected under a directory - the marker with its extension taken off.
    /// Everything that starts with one of these is protected, which is what carries the sidecar
    /// and the thumbnail along with the clip without needing to know their names.
    /// </summary>
    public static List<string> ProtectedPathsUnder(string directory)
    {
        if (!Directory.Exists(directory)) return [];

        return Directory.EnumerateFiles(directory, "*" + Extension, SearchOption.AllDirectories)
            .Select(m => m[..^Extension.Length])
            .ToList();
    }

    /// <summary>Every hold in the fleet, newest first. Walks the tree; there are never many.</summary>
    public static List<Hold> List(OpenTrueViewConfig config)
    {
        var root = config.Storage.Root;
        var held = new List<Hold>();

        if (!Directory.Exists(root)) return held;

        foreach (var cam in config.Cameras)
        {
            var cameraDir = Path.Combine(root, cam.Id);
            if (!Directory.Exists(cameraDir)) continue;

            foreach (var marker in Directory.EnumerateFiles(cameraDir, "*" + Extension, SearchOption.AllDirectories))
            {
                var footage = marker[..^Extension.Length];
                if (Read(marker) is not { } hold) continue;

                held.Add(hold with
                {
                    Id = IdFor(root, footage),
                    Path = footage,
                    Bytes = File.Exists(footage) ? new FileInfo(footage).Length : 0
                });
            }
        }

        held.Sort((a, b) => b.Placed.CompareTo(a.Placed));
        return held;
    }

    /// <summary>
    /// The same handle the archive and the timeline use, so a hold can be listed, opened and
    /// released with one id rather than three.
    /// </summary>
    private static string IdFor(string root, string footagePath)
    {
        var relative = Path.GetRelativePath(root, footagePath);
        return relative.Replace(Path.DirectorySeparatorChar, '/');
    }

    /// <summary>
    /// Turns an archive or timeline id into the file it names, refusing anything that is not one
    /// of those. Both indexes already validate their own ids against the config and the date
    /// format; this is the one place that accepts either, so the guard lives here.
    /// </summary>
    public static string? PathFor(OpenTrueViewConfig config, string id) =>
        ClipIndex.Find(config, id)?.Path ?? ContinuousIndex.Find(config, id)?.Path;
}

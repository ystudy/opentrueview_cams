using System.Globalization;

namespace OpenTrueView.Probe;

public sealed record SweepResult(int DirectoriesRemoved, long BytesFreed, List<string> Notes);

/// <summary>
/// The two facts a sweep needs from outside itself: what day it is, and how much room is left
/// on the volume. Both are injectable, and the reason is the space pass.
///
/// Age expiry can be exercised by backdating a folder name. The space pass cannot - it only
/// runs on a volume that is genuinely close to full, and it is the half of retention that
/// deletes footage which has <i>not</i> expired. Until this existed there was no way to watch
/// it work short of filling a real disk, so on this site it had run hundreds of times and
/// never once had anything to do. An untested destructive path is not one to trust with a
/// fortnight of evidence.
/// </summary>
public sealed record SweepEnvironment(Func<DateTime> Today, Func<string, long, long?> FreeBytes)
{
    /// <summary>
    /// The real clock and the real volume. What every caller outside a drill uses.
    ///
    /// The second argument is what the sweep has decided to delete but has not deleted, which is
    /// only ever non-zero on a dry run. It goes through the probe rather than being added to its
    /// answer afterwards, because a probe that models a volume rather than reading one measures
    /// footage in its own units - and a notional figure added on the far side of that conversion
    /// is a unit mismatch nothing would report.
    /// </summary>
    public static readonly SweepEnvironment Real = new(
        () => DateTime.Today,
        (path, notionallyFreed) => Retention.FreeBytes(path) is { } free ? free + notionallyFreed : null);
}


/// <summary>
/// Deletes old footage, on two rules that have to coexist:
///
/// <list type="number">
/// <item><b>Age.</b> The written retention policy is the one that matters. Holding 90 days
///       when the policy says 30 is a discovery problem if there is ever litigation, so age
///       expiry runs whether or not the disk is under pressure.</item>
/// <item><b>Space.</b> A disk that fills stops the recorder and, on Windows, tends to take
///       other things with it. When free space drops under the floor, the oldest day goes
///       early - losing the oldest footage is the least-bad outcome available.</item>
/// </list>
///
/// The layout it relies on is <c>{root}/{camera id}/{yyyy-MM-dd}/*.mp4</c>. That is the whole
/// reason clips are filed by date: expiry is then a directory listing, not a walk of every
/// file's timestamp across several terabytes.
/// </summary>
public static class Retention
{
    /// <summary>
    /// Deliberately narrow. Only ever removes a directory whose name parses as a date and
    /// whose parent is a camera folder directly under the configured root. Anything else in
    /// the tree - a stray folder, a notes file, someone's exported evidence - is left alone.
    /// A retention sweep that can be talked into deleting an arbitrary path is a much worse
    /// bug than one that occasionally leaves a folder behind.
    /// </summary>
    public static SweepResult Sweep(OpenTrueViewConfig config, bool dryRun = false, SweepEnvironment? env = null)
    {
        env ??= SweepEnvironment.Real;

        var notes = new List<string>();
        var root = Path.GetFullPath(config.Storage.Root);
        var today = env.Today();

        if (!Directory.Exists(root))
            return new SweepResult(0, 0, [$"storage root {root} does not exist yet"]);

        var folders = Enumerate(root, config).OrderBy(f => f.Date).ToList();

        var clipCutoff = today.AddDays(-config.Storage.RetentionDays);
        var continuousCutoff = today.AddDays(-config.Storage.ContinuousRetentionDays);

        var removed = 0;
        long freed = 0;
        var continuousExpired = 0;
        var daysExpired = 0;

        // Continuous footage expires first and on its own shorter clock. Doing this before the
        // day sweep means a day that is past the substream cutoff but not the clip cutoff loses
        // the bulk and keeps the evidence, which is the entire point of separating the two.
        var heldBack = 0;

        foreach (var folder in folders.Where(f => f.IsContinuous && f.Date < continuousCutoff).ToList())
        {
            var result = Delete(folder, dryRun, notes);
            if (!result.Attempted) continue;

            freed += result.Freed;
            folders.Remove(folder);

            if (!result.Gone) { heldBack++; continue; }

            removed++; continuousExpired++;
        }

        foreach (var folder in folders.Where(f => !f.IsContinuous && f.Date < clipCutoff).ToList())
        {
            var result = Delete(folder, dryRun, notes);
            if (!result.Attempted) continue;

            freed += result.Freed;

            if (!result.Gone) { folders.Remove(folder); heldBack++; continue; }

            removed++; daysExpired++;

            // Deleting the day folder takes any surviving continuous subfolder with it.
            folders.RemoveAll(f => f.Date == folder.Date && f.CameraId == folder.CameraId);
        }

        if (continuousExpired > 0)
            notes.Add($"{continuousExpired} continuous folder(s) past the " +
                      $"{config.Storage.ContinuousRetentionDays}-day substream retention");

        if (daysExpired > 0)
            notes.Add($"{daysExpired} day-folder(s) past the {config.Storage.RetentionDays}-day clip retention");

        if (removed > 0)
            notes.Add($"reclaimed {freed / 1024.0 / 1024 / 1024:0.00} GB by age");

        if (heldBack > 0)
            notes.Add($"{heldBack} folder(s) kept because they hold footage on legal hold");

        // Space pass. Continuous footage goes first regardless of age, because it is the
        // expendable tier - a day with no incident is worth less than the clips that recorded
        // one. Today is never a candidate: deleting what is being written turns a full disk
        // into a lost incident.
        var floorBytes = config.Storage.MinFreeGb * 1024L * 1024 * 1024;
        var overAge = removed;

        // A real delete moves the volume's own free-space figure, so the loop re-reads it and
        // stops the moment the floor is met. A dry run frees nothing, so it has to carry its own
        // running total instead - otherwise the question "what would this cost me" is answered
        // with the first folder and none of the rest, and a destructive plan that understates
        // itself is the wrong way round.
        long wouldFree = 0;

        while (true)
        {
            if (env.FreeBytes(root, dryRun ? wouldFree : 0) is not { } free) break;
            if (free >= floorBytes) break;

            var victim = folders.Where(f => f.Date < today)
                             .OrderByDescending(f => f.IsContinuous)   // substream first
                             .ThenBy(f => f.Date)                      // then oldest
                             .FirstOrDefault();

            if (victim is null)
            {
                notes.Add($"free space is under the {config.Storage.MinFreeGb} GB floor and there is nothing " +
                          (heldBack > 0
                              ? "left to delete that is not on legal hold - the hold is doing its " +
                                "job, and this volume is not big enough to honour it"
                              : "older than today left to delete - the disk is too small for this fleet, " +
                                "or something else is filling it"));
                break;
            }

            var result = Delete(victim, dryRun, notes);
            if (!result.Attempted) break;

            folders.Remove(victim);

            if (result.Gone)
            {
                if (!victim.IsContinuous)
                    folders.RemoveAll(f => f.Date == victim.Date && f.CameraId == victim.CameraId);

                removed++;
            }
            else if (result.Kept > 0)
            {
                heldBack++;
            }

            freed += result.Freed;
            wouldFree += result.Freed;
        }

        if (removed > overAge)
            notes.Add($"{removed - overAge} further folder(s) removed to stay above the " +
                      $"{config.Storage.MinFreeGb} GB free-space floor - retention is not keeping up " +
                      "with what this fleet writes");

        return new SweepResult(removed, freed, notes);
    }

    /// <summary>
    /// <c>Size</c> is lazy, and that is the whole cost model of a sweep: the size of a folder is
    /// only ever consumed when the folder is actually deleted (or would be, on a dry run), while
    /// the enumeration used to stat every file in the archive on every sweep - candidates or not.
    /// The ordinary sweep, which finds nothing to do, is now a directory listing and no stats.
    /// </summary>
    private sealed record TierFolder(
        string Path, string CameraId, DateTime Date, bool IsContinuous, Lazy<(long Bytes, int Files)> Size)
    {
        public long Bytes => Size.Value.Bytes;
        public int Files => Size.Value.Files;

        public string Label => IsContinuous
            ? $"{CameraId}/{Date:yyyy-MM-dd}/{OpenTrueViewConfig.ContinuousFolder}"
            : $"{CameraId}/{Date:yyyy-MM-dd}";
    }

    private static IEnumerable<TierFolder> Enumerate(string root, OpenTrueViewConfig config)
    {
        foreach (var cameraDir in Directory.EnumerateDirectories(root))
        {
            var cameraId = Path.GetFileName(cameraDir);

            // Only sweep folders that correspond to a configured camera. A camera removed from
            // the config keeps its footage until someone deletes it on purpose, which is the
            // safer default when the alternative is silently binning evidence.
            if (config.Cameras.All(c => !string.Equals(c.Id, cameraId, StringComparison.OrdinalIgnoreCase)))
                continue;

            foreach (var dayDir in Directory.EnumerateDirectories(cameraDir))
            {
                if (FootageTree.DayOf(Path.GetFileName(dayDir)) is not { } day) continue;
                var date = day.ToDateTime(TimeOnly.MinValue);

                var continuousDir = Path.Combine(dayDir, OpenTrueViewConfig.ContinuousFolder);

                if (Directory.Exists(continuousDir))
                    yield return new TierFolder(continuousDir, cameraId, date, true,
                        new Lazy<(long, int)>(() => Measure(continuousDir)));

                // Clip bytes are the day folder's own files only - the continuous subfolder is
                // accounted separately, or the space pass would double-count it and think it
                // had freed twice what it did.
                var clipDir = dayDir;
                yield return new TierFolder(dayDir, cameraId, date, false,
                    new Lazy<(long, int)>(() => Measure(clipDir, recurse: false)));
            }
        }
    }

    private static (long Bytes, int Files) Measure(string dir, bool recurse = true)
    {
        long bytes = 0;
        var files = 0;

        var option = recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        try
        {
            foreach (var file in Directory.EnumerateFiles(dir, "*", option))
            {
                files++;
                try { bytes += new FileInfo(file).Length; } catch { }
            }
        }
        catch (DirectoryNotFoundException)
        {
            // Measurement is lazy now, so the folder can legitimately be gone by the time it is
            // asked for - another sweep, or somebody tidying by hand. Nothing there is zero bytes.
            return (0, 0);
        }

        return (bytes, files);
    }

    /// <summary>
    /// What one attempt to remove a folder actually achieved. <c>Gone</c> is false when a legal
    /// hold kept the directory alive, which the space pass has to know: a folder that freed
    /// nothing must not be counted as progress, or the loop would believe it was getting
    /// somewhere and stop looking for a folder that would actually help.
    /// </summary>
    private readonly record struct Removal(bool Attempted, bool Gone, long Freed, int Kept);

    private static Removal Delete(TierFolder folder, bool dryRun, List<string> notes)
    {
        var protectedPaths = Holds.ProtectedPathsUnder(folder.Path);

        if (protectedPaths.Count > 0)
            return DeleteAround(folder, protectedPaths, dryRun, notes);

        if (dryRun)
        {
            notes.Add($"would delete {folder.Label} ({folder.Files} files, {folder.Bytes / 1024.0 / 1024:0.0} MB)");
            return new Removal(true, true, folder.Bytes, 0);
        }

        // Materialised before the delete, or the lazy measurement would be asked to walk a
        // directory that is already gone.
        var bytes = folder.Bytes;

        try
        {
            Directory.Delete(folder.Path, recursive: true);
            return new Removal(true, true, bytes, 0);
        }
        catch (Exception ex)
        {
            notes.Add($"could not delete {folder.Label}: {ex.Message}");
            return new Removal(true, false, 0, 0);
        }
    }

    /// <summary>
    /// The slow path, and it only ever runs for the handful of folders that contain a legal hold.
    /// Everything whose path starts with a protected one stays - the clip, its sidecar, its
    /// thumbnail and the marker itself - and the directory stays with them, because a clip whose
    /// index entry was swept away is an evidence file nobody can find.
    /// </summary>
    private static Removal DeleteAround(
        TierFolder folder, List<string> protectedPaths, bool dryRun, List<string> notes)
    {
        long freed = 0;
        var kept = 0;
        var removed = 0;

        foreach (var file in Directory.EnumerateFiles(folder.Path, "*", SearchOption.AllDirectories))
        {
            if (protectedPaths.Any(p => file.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            {
                kept++;
                continue;
            }

            long bytes;
            try { bytes = new FileInfo(file).Length; } catch { bytes = 0; }

            if (dryRun) { freed += bytes; removed++; continue; }

            try
            {
                File.Delete(file);
                freed += bytes;
                removed++;
            }
            catch (Exception ex)
            {
                notes.Add($"could not delete {Path.GetFileName(file)} in {folder.Label}: {ex.Message}");
            }
        }

        notes.Add($"{(dryRun ? "would keep" : "kept")} {kept} held file(s) in {folder.Label}" +
                  (removed > 0 ? $", removing the other {removed}" : " and removed nothing else"));

        if (!dryRun) TidyEmptyDirectories(folder.Path);

        return new Removal(true, false, freed, kept);
    }

    /// <summary>
    /// Removes subdirectories left empty by the per-file pass, but never the folder itself: a day
    /// that still holds evidence has to stay where the archive expects to find it.
    /// </summary>
    private static void TidyEmptyDirectories(string root)
    {
        foreach (var dir in Directory.EnumerateDirectories(root, "*", SearchOption.AllDirectories)
                     .OrderByDescending(d => d.Length))
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
            }
            catch
            {
                // Something is still in it, or something else has it open. Not worth failing over.
            }
        }
    }

    /// <summary>
    /// The volume a path is written to: the longest mount point that contains it.
    ///
    /// It was <see cref="Path.GetPathRoot"/>, which is the drive letter on Windows and <c>/</c>
    /// for everything on Linux - so on a Linux box with footage on its own disk the free-space
    /// floor was measured against the system disk. Found on the first Debian VM: a 984 GB footage
    /// mount reported as "27.1 GB on /". That is wrong in both directions at once: a system disk
    /// filling with logs makes the space pass delete clips off an empty footage disk, and a full
    /// footage disk is never noticed at all. <see cref="MachineSampler.FootageVolume"/> had
    /// already been fixed the same way for the machine panel; the floor that deletes footage
    /// had not.
    /// </summary>
    public static string? VolumeRoot(string path)
    {
        string[] mounts;
        try { mounts = DriveInfo.GetDrives().Select(d => d.Name).ToArray(); }
        catch { mounts = []; }

        return VolumeRoot(path, mounts);
    }

    /// <summary>Split out so the self-test can hand it Linux-shaped mounts on any host.</summary>
    internal static string? VolumeRoot(string path, IEnumerable<string> mountPoints)
    {
        var full = Path.GetFullPath(path);
        return MachineSampler.MountFor(full, mountPoints) ?? Path.GetPathRoot(full);
    }

    public static long? FreeBytes(string path)
    {
        try
        {
            var root = VolumeRoot(path);
            if (root is null) return null;

            var drive = new DriveInfo(root);
            return drive.IsReady ? drive.AvailableFreeSpace : null;
        }
        catch
        {
            return null;   // UNC path, unmounted volume - not a reason to stop recording
        }
    }
}

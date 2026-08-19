using System.Globalization;

namespace CamWatch.Probe;

public sealed record SweepResult(int DirectoriesRemoved, long BytesFreed, List<string> Notes);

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
    public static SweepResult Sweep(CamWatchConfig config, bool dryRun = false)
    {
        var notes = new List<string>();
        var root = Path.GetFullPath(config.Storage.Root);

        if (!Directory.Exists(root))
            return new SweepResult(0, 0, [$"storage root {root} does not exist yet"]);

        var folders = Enumerate(root, config).OrderBy(f => f.Date).ToList();

        var clipCutoff = DateTime.Today.AddDays(-config.Storage.RetentionDays);
        var continuousCutoff = DateTime.Today.AddDays(-config.Storage.ContinuousRetentionDays);

        var removed = 0;
        long freed = 0;
        var continuousExpired = 0;
        var daysExpired = 0;

        // Continuous footage expires first and on its own shorter clock. Doing this before the
        // day sweep means a day that is past the substream cutoff but not the clip cutoff loses
        // the bulk and keeps the evidence, which is the entire point of separating the two.
        foreach (var folder in folders.Where(f => f.IsContinuous && f.Date < continuousCutoff).ToList())
        {
            if (!Delete(folder, dryRun, notes)) continue;
            removed++; continuousExpired++; freed += folder.Bytes;
            folders.Remove(folder);
        }

        foreach (var folder in folders.Where(f => !f.IsContinuous && f.Date < clipCutoff).ToList())
        {
            if (!Delete(folder, dryRun, notes)) continue;
            removed++; daysExpired++; freed += folder.Bytes;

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

        // Space pass. Continuous footage goes first regardless of age, because it is the
        // expendable tier - a day with no incident is worth less than the clips that recorded
        // one. Today is never a candidate: deleting what is being written turns a full disk
        // into a lost incident.
        var floorBytes = config.Storage.MinFreeGb * 1024L * 1024 * 1024;
        var overAge = removed;

        while (FreeBytes(root) is { } free && free < floorBytes)
        {
            var victim = folders.Where(f => f.Date < DateTime.Today)
                             .OrderByDescending(f => f.IsContinuous)   // substream first
                             .ThenBy(f => f.Date)                      // then oldest
                             .FirstOrDefault();

            if (victim is null)
            {
                notes.Add($"free space is under the {config.Storage.MinFreeGb} GB floor and there is nothing " +
                          "older than today left to delete - the disk is too small for this fleet, " +
                          "or something else is filling it");
                break;
            }

            if (!Delete(victim, dryRun, notes)) break;

            folders.Remove(victim);
            if (!victim.IsContinuous)
                folders.RemoveAll(f => f.Date == victim.Date && f.CameraId == victim.CameraId);

            removed++;
            freed += victim.Bytes;

            if (dryRun) break;   // nothing was actually freed, so the loop would never end
        }

        if (removed > overAge)
            notes.Add($"{removed - overAge} further folder(s) removed to stay above the " +
                      $"{config.Storage.MinFreeGb} GB free-space floor - retention is not keeping up " +
                      "with what this fleet writes");

        return new SweepResult(removed, freed, notes);
    }

    private sealed record TierFolder(
        string Path, string CameraId, DateTime Date, bool IsContinuous, long Bytes, int Files)
    {
        public string Label => IsContinuous
            ? $"{CameraId}/{Date:yyyy-MM-dd}/{CamWatchConfig.ContinuousFolder}"
            : $"{CameraId}/{Date:yyyy-MM-dd}";
    }

    private static IEnumerable<TierFolder> Enumerate(string root, CamWatchConfig config)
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
                if (!DateTime.TryParseExact(Path.GetFileName(dayDir), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
                    continue;

                var continuousDir = Path.Combine(dayDir, CamWatchConfig.ContinuousFolder);

                if (Directory.Exists(continuousDir))
                {
                    var (contBytes, contFiles) = Measure(continuousDir);
                    yield return new TierFolder(continuousDir, cameraId, date, true, contBytes, contFiles);
                }

                // Clip bytes are the day folder's own files only - the continuous subfolder is
                // accounted separately, or the space pass would double-count it and think it
                // had freed twice what it did.
                var (bytes, files) = Measure(dayDir, recurse: false);
                yield return new TierFolder(dayDir, cameraId, date, false, bytes, files);
            }
        }
    }

    private static (long Bytes, int Files) Measure(string dir, bool recurse = true)
    {
        long bytes = 0;
        var files = 0;

        var option = recurse ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

        foreach (var file in Directory.EnumerateFiles(dir, "*", option))
        {
            files++;
            try { bytes += new FileInfo(file).Length; } catch { }
        }

        return (bytes, files);
    }

    private static bool Delete(TierFolder folder, bool dryRun, List<string> notes)
    {
        if (dryRun)
        {
            notes.Add($"would delete {folder.Label} ({folder.Files} files, {folder.Bytes / 1024.0 / 1024:0.0} MB)");
            return true;
        }

        try
        {
            Directory.Delete(folder.Path, recursive: true);
            return true;
        }
        catch (Exception ex)
        {
            notes.Add($"could not delete {folder.Label}: {ex.Message}");
            return false;
        }
    }

    public static long? FreeBytes(string path)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(path));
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

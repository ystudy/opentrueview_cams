namespace OpenTrueView.Probe;

public sealed record VolumeInfo(
    string Name, string Label, long TotalBytes, long FreeBytes, bool IsSystemDrive, string? DriveFormat)
{
    public double FreeGb => FreeBytes / 1024.0 / 1024 / 1024;
    public double TotalGb => TotalBytes / 1024.0 / 1024 / 1024;
}

public sealed record StorageCheck(
    string Path,
    bool Usable,
    List<string> Errors,
    List<string> Warnings,
    VolumeInfo? Volume,
    long ExistingBytes,
    int ExistingFiles);

/// <summary>
/// Validates a footage location before anything is written to it.
///
/// Choosing where footage lands is the single setting most likely to be got wrong and least
/// likely to announce it: a path on the OS drive fills the system volume, a path on a
/// disconnected share silently fails at 3am, and changing the root while footage exists at the
/// old one orphans that footage from the retention sweep, which only ever looks under the
/// configured root. None of those produce an error at the moment the setting is changed - they
/// produce a problem weeks later. So the check is done up front, and it actually writes a file
/// rather than merely inspecting permissions.
/// </summary>
public static class StorageTarget
{
    public static List<VolumeInfo> Volumes()
    {
        var system = System.IO.Path.GetPathRoot(Environment.GetFolderPath(Environment.SpecialFolder.Windows))
                     ?? "C:\\";

        var result = new List<VolumeInfo>();

        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (!d.IsReady || d.DriveType is not (DriveType.Fixed or DriveType.Network)) continue;

                // A volume with no size is a pseudo-filesystem, not somewhere footage could go -
                // /sys/kernel/tracing and friends, which .NET reports as Fixed and which listed as
                // "0.0 GB total, 0.0 GB free" on the machine panel. Windows has no equivalent, so
                // this only ever fires off it; the panel is a place to decide where footage lives,
                // and a row that can never be the answer is noise on it.
                if (d.TotalSize <= 0) continue;

                result.Add(new VolumeInfo(
                    d.Name,
                    string.IsNullOrWhiteSpace(d.VolumeLabel) ? "(no label)" : d.VolumeLabel,
                    d.TotalSize,
                    d.AvailableFreeSpace,
                    string.Equals(d.Name, system, StringComparison.OrdinalIgnoreCase),
                    d.DriveFormat));
            }
            catch
            {
                // A drive that throws while being enumerated is one we would not want to
                // record onto anyway.
            }
        }

        return result;
    }

    /// <summary>
    /// Checks a candidate footage root. <paramref name="currentRoot"/> is the location in use
    /// now, so a change of root can report what would be left behind.
    /// </summary>
    public static StorageCheck Check(string candidate, string? currentRoot = null, OpenTrueViewConfig? config = null)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (string.IsNullOrWhiteSpace(candidate))
            return new StorageCheck(candidate ?? "", false, ["Give a folder path."], warnings, null, 0, 0);

        string full;
        try
        {
            full = System.IO.Path.GetFullPath(candidate.Trim());
        }
        catch (Exception ex)
        {
            return new StorageCheck(candidate, false, [$"Not a usable path: {ex.Message}"], warnings, null, 0, 0);
        }

        if (!System.IO.Path.IsPathFullyQualified(full))
            errors.Add("Use a full path, like V:\\OpenTrueView or \\\\server\\share\\OpenTrueView.");

        var volume = VolumeFor(full);

        if (volume is null)
        {
            errors.Add($"No ready volume for {System.IO.Path.GetPathRoot(full) ?? full}. " +
                       "If this is a network share, connect it first - a recorder that starts before " +
                       "its disk is mounted writes nothing and says nothing.");
        }
        else
        {
            if (volume.IsSystemDrive)
                warnings.Add($"{volume.Name} is the system drive. Continuous recording will compete with " +
                             "Windows for it, and filling it takes the whole host down, not just the recorder.");

            if (volume.FreeGb < 50)
                warnings.Add($"Only {volume.FreeGb:0} GB free on {volume.Name}.");
        }

        // Actually write, rather than inspecting an ACL. Permissions on Windows are layered
        // enough - share, NTFS, inherited denies - that the only reliable test is the real one.
        if (errors.Count == 0)
        {
            try
            {
                Directory.CreateDirectory(full);

                var probe = System.IO.Path.Combine(full, $".opentrueview-write-test-{Guid.NewGuid():N}");
                File.WriteAllBytes(probe, [0x43, 0x57]);
                File.Delete(probe);
            }
            catch (Exception ex)
            {
                errors.Add($"Cannot write here: {ex.Message}");
            }
        }

        // Footage already at the old root would stop being swept, because retention only ever
        // looks under the configured root. Silently orphaning terabytes is worse than refusing.
        long existingBytes = 0;
        var existingFiles = 0;

        if (currentRoot is { Length: > 0 })
        {
            try
            {
                var old = System.IO.Path.GetFullPath(currentRoot);

                if (!string.Equals(old, full, StringComparison.OrdinalIgnoreCase) && Directory.Exists(old))
                {
                    foreach (var file in Directory.EnumerateFiles(old, "*.mp4", SearchOption.AllDirectories))
                    {
                        existingFiles++;
                        try { existingBytes += new FileInfo(file).Length; } catch { }
                    }

                    if (existingFiles > 0)
                        warnings.Add($"{existingFiles} existing clip(s) ({existingBytes / 1024.0 / 1024 / 1024:0.0} GB) " +
                                     $"stay at {old} and will no longer be expired by retention. " +
                                     "Move them under the new root, or delete them deliberately.");
                }
            }
            catch
            {
                // Reporting what is left behind is a courtesy; failing to count it must not
                // block the change.
            }
        }

        // Does the continuous tier actually fit? It is the tier that is written whatever
        // happens, so it is the one worth checking against the volume.
        if (config is not null && volume is not null)
        {
            var mbps = config.Cameras
                .Where(c => c.Enabled && config.ContinuousEnabledFor(c) && c.View is not null)
                .Sum(c => Mbps(c.View));

            if (mbps > 0)
            {
                var neededGb = mbps * config.Storage.ContinuousRetentionDays * 86400 / 8 / 1e6 * 1000;

                if (neededGb > volume.FreeGb)
                    warnings.Add($"Continuous recording needs about {neededGb / 1000:0.00} TB to hold " +
                                 $"{config.Storage.ContinuousRetentionDays} days, and {volume.Name} has " +
                                 $"{volume.FreeGb / 1000:0.00} TB free. Retention will be deleting footage early.");
            }
        }

        return new StorageCheck(full, errors.Count == 0, errors, warnings, volume, existingBytes, existingFiles);
    }

    /// <summary>The volume a path is on - the longest mount containing it, on Linux.</summary>
    public static VolumeInfo? VolumeFor(string path)
    {
        try
        {
            // The longest mount containing it, not GetPathRoot - which is "/" for everything on
            // Linux and would describe the system disk as wherever the footage goes.
            var volumes = Volumes();
            var root = MachineSampler.MountFor(System.IO.Path.GetFullPath(path), volumes.Select(v => v.Name))
                       ?? System.IO.Path.GetPathRoot(path);
            if (root is null) return null;

            return volumes.FirstOrDefault(v => string.Equals(v.Name, root, StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return null;
        }
    }

    private static double Mbps(ProfileRef? p)
    {
        if (p is null) return 0;
        if (p.Bitrate > 0) return p.Bitrate / 1000.0;
        if (p.Width <= 0 || p.Fps <= 0) return 0;

        var bitsPerPixel = p.Codec?.Contains("265") == true ? 0.06 : 0.10;
        return (double)p.Width * p.Height * p.Fps * bitsPerPixel / 1e6;
    }
}

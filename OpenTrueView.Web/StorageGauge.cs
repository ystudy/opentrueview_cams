using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// The storage gauge in the menu bar: how full the footage disk is, how much of that is footage,
/// and - the question the bar alone cannot answer - whether the "keep N days" setting fits.
///
/// <para>Retention deletes the oldest footage every day, so a disk that looks nearly full is often
/// a site working exactly as designed. What matters is whether the policy fits at the rate this
/// site actually records, so that is what the gauge says in words beside the bar.</para>
///
/// <para><b>Cheap on purpose.</b> Free space is read on every ask - one statfs. The footage total
/// and rate come from <see cref="StorageUsage.Measure"/>, a stat walk over the archive, so they
/// are kept for <see cref="Keep"/>: footage grows by a few GB an hour, and a bar on every page
/// must not walk the archive every time somebody opens one.</para>
/// </summary>
public static class StorageGauge
{
    private static readonly Lock Gate = new();
    private static (string Root, DateTimeOffset At, StorageUse Use)? _cached;
    private static readonly TimeSpan Keep = TimeSpan.FromMinutes(10);

    private static StorageUse? Usage(OpenTrueViewConfig config)
    {
        var root = config.Storage.Root;

        lock (Gate)
        {
            if (_cached is { } c && c.Root == root && DateTimeOffset.Now - c.At < Keep) return c.Use;
        }

        StorageUse use;
        try
        {
            var days = Math.Max(config.Storage.RetentionDays, config.Storage.ContinuousRetentionDays) + 1;
            use = StorageUsage.Measure(config, Math.Max(days, 2));
        }
        catch { return null; }

        lock (Gate) _cached = (root, DateTimeOffset.Now, use);
        return use;
    }

    public static object? Read(OpenTrueViewConfig config)
    {
        var root = config.Storage.Root;
        var volume = StorageTarget.VolumeFor(root);
        if (volume is null || volume.TotalBytes <= 0) return null;

        // Fresh, not from the cached walk: this is the number that can change fast.
        var free = Retention.FreeBytes(root) ?? volume.FreeBytes;
        var use = Usage(config);

        var footage = use?.TotalBytes ?? 0;
        var reliable = use is { Reliable: true };
        var gbPerDay = reliable ? use!.GbPerDay : (double?)null;

        bool? fits = null;
        if (reliable)
        {
            var held = use!.HeldAtPolicyGb(config.Storage.RetentionDays, config.Storage.ContinuousRetentionDays);
            var room = (free - config.Storage.MinFreeGb * 1024.0 * 1024 * 1024) / 1e9 + footage / 1e9;
            fits = held <= room;
        }

        return new
        {
            volume = volume.Name,
            root,
            totalBytes = volume.TotalBytes,
            freeBytes = free,
            footageBytes = Math.Min(footage, volume.TotalBytes - free),
            floorBytes = config.Storage.MinFreeGb * 1024L * 1024 * 1024,
            retentionDays = config.Storage.RetentionDays,
            continuousRetentionDays = config.Storage.ContinuousRetentionDays,
            gbPerDay = gbPerDay is { } g ? Math.Round(g, 1) : (double?)null,
            fits,
            daysUntilFull = reliable && gbPerDay > 0.01
                ? Math.Round(Math.Max(0, free - config.Storage.MinFreeGb * 1024.0 * 1024 * 1024) / 1e9 / gbPerDay!.Value, 1)
                : (double?)null
        };
    }
}

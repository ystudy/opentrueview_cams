namespace OpenTrueView.Probe;

/// <summary>
/// The footage tree's naming contract, written down once.
///
/// <para>The layout is <c>{root}/{camera id}/{yyyy-MM-dd}/*.mp4</c> with segments under a
/// <c>continuous</c> subfolder, and eight separate walkers read it - retention, the storage
/// measurement, both indexes, the calendar, the holds list and the drill. Each hand-rolls its
/// own traversal, deliberately: their needs genuinely differ (retention wants directories and
/// never files, the archive wants files and sidecars, the calendar wants classification). What
/// they must never differ on is <b>how a name is read</b> - which folder is a day, and what
/// moment a file's own name claims - because two walkers reading one name two ways is footage
/// that one surface can see and another cannot.</para>
/// </summary>
public static class FootageTree
{
    /// <summary>
    /// The day a folder name claims, or null for a folder that is not a day at all. Strictly
    /// <c>yyyy-MM-dd</c>: the strictness is load-bearing for retention, which will only ever
    /// delete a directory whose name parses - a stray folder someone made by hand must read as
    /// "not ours" rather than as a day to expire.
    /// </summary>
    public static DateOnly? DayOf(string folderName) =>
        DateOnly.TryParseExact(folderName, "yyyy-MM-dd", out var day) ? day : null;

    /// <summary>
    /// The moment a <c>yyyyMMdd-HHmmss</c> stamp claims, read back as <b>local</b> time - the
    /// recorder stamps names in local time, which is also how the day folders are named. The
    /// name is the better source than the file timestamp: a copy to another disk keeps its name
    /// and loses its creation time.
    ///
    /// <para>The callers differ only in how they find the stamp inside a file name - a clip is
    /// <c>{host}-{stamp}.mp4</c> and a segment is <c>cont-{stamp}.mp4</c> - so the locating
    /// stays with them and the reading lives here.</para>
    /// </summary>
    public static DateTimeOffset? ParseStamp(string stampText) =>
        DateTime.TryParseExact(stampText, "yyyyMMdd-HHmmss", null,
            System.Globalization.DateTimeStyles.None, out var local)
            ? new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local))
            : null;
}

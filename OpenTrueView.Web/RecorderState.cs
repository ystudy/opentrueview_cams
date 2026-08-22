using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// Whether a recorder is running right now, for the one purpose of telling somebody that a
/// setting they just saved is not yet the setting being recorded with.
///
/// <para>Kept apart from the machine panel's own reading because it answers a narrower question
/// and must answer it the cautious way round: <b>unsure counts as not running</b>. A page that
/// wrongly says "restart the recorder" sends somebody to interrupt recording for no reason,
/// which on an NVR is a worse outcome than a page that stays quiet.</para>
/// </summary>
public static class RecorderState
{
    /// <summary>
    /// The same sixty seconds <c>RecorderHeartbeat</c> treats as stale everywhere else. A
    /// second definition of "alive" would eventually disagree with the REC light.
    /// </summary>
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(60);

    public static bool Running()
    {
        try
        {
            return RecorderHeartbeat.Read() is { } beat
                   && beat.Age(DateTimeOffset.UtcNow) < Stale;
        }
        catch
        {
            return false;
        }
    }
}

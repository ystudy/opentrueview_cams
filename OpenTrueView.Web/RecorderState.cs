using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// What a save just did to the recorder that is running, in the shape a page can render.
///
/// <para><b>The judgement is <see cref="LiveNotice"/>'s and is shared with <c>config set</c>.</b>
/// This class is the adapter: it reads the heartbeat, asks for the reload, and turns the verdict
/// into JSON. It used to be a single boolean - <c>staleRecorder</c>, true whenever a recorder was
/// running - which meant the page advised a restart for every recording setting, including the
/// detection zone and the retention clocks, which are now instant. One table is no use if only
/// the console reads it.</para>
///
/// <para><b>Unsure counts as not running</b>, which <see cref="LiveNotice"/> enforces: no
/// heartbeat, a stale one, or a file that will not parse all mean the page says nothing. Sending
/// somebody to interrupt recording for no reason is the worse mistake on an NVR.</para>
/// </summary>
public static class RecorderState
{
    /// <summary>
    /// Judges a save and asks the recorder to adopt whatever it can, returning what to tell the
    /// person who made it - or <c>null</c> when there is nothing worth saying.
    /// </summary>
    /// <param name="changed">
    /// The keys this save moved, from <see cref="SettingChanges"/>. Computing them from the diff
    /// rather than from which form was posted is the point: most saves move one field of the
    /// fifteen on a card, and warning about the other fourteen is how the page came to advise a
    /// restart for something instant.
    /// </param>
    public static object? Notice(IReadOnlyList<string> changed)
    {
        try
        {
            var notice = LiveNotice.For(changed, RecorderHeartbeat.Read(), DateTimeOffset.UtcNow);
            if (notice.Silent) return null;

            // The one side effect, kept out of the judgement so it happens exactly where it can
            // be seen: a file beside the config, which the recorder notices within a second.
            if (notice.ShouldReload) RecorderControl.RequestReload();

            return new
            {
                pid = notice.Pid,
                pickedUp = notice.PickedUp,
                needRestart = notice.NeedRestart,
                older = notice.OlderRecorder,

                // Empty means every picked-up key is in force now, which is the only thing that
                // makes the page safe to say so. See LiveNotice.Lands.
                lands = notice.Lands
            };
        }
        catch
        {
            // A liveness hint must never be the thing that fails a save.
            return null;
        }
    }
}

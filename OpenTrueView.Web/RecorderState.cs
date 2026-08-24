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
    /// <param name="camera">
    /// The camera this save was addressed to, or null for a site-wide panel. Needed for the one
    /// setting whose live answer differs per camera - see <see cref="SettingEffect.PerCamera"/> -
    /// and the endpoint always has it, because the route carries it.
    /// </param>
    public static object? Notice(IReadOnlyList<string> changed, string? camera = null)
    {
        try
        {
            var notice = LiveNotice.For(changed, RecorderHeartbeat.Read(), DateTimeOffset.UtcNow, camera);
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
                lands = notice.Lands,

                // Why a key that is live on most cameras is not live on this one. Empty on every
                // camera of this fleet, and the whole reason aiMode could be answered honestly
                // rather than rounded. See LiveNotice.RestartWhy.
                why = notice.RestartWhy
            };
        }
        catch
        {
            // A liveness hint must never be the thing that fails a save.
            return null;
        }
    }

    /// <summary>
    /// The same for a camera that has just been <b>removed</b>, which is a different sentence
    /// rather than a case of the one above - see <see cref="RemovalNotice"/>.
    ///
    /// <para>No reload is requested and none would help: the recorder deliberately will not
    /// half-apply a removal, so there is nothing to ask it for. What there is, is something to
    /// say.</para>
    /// </summary>
    public static object? Removal(string camera)
    {
        try
        {
            var notice = RemovalNotice.For(camera, RecorderHeartbeat.Read(), DateTimeOffset.UtcNow);
            if (!notice.StillRecording) return null;

            return new { pid = notice.Pid, writing = notice.Writing };
        }
        catch
        {
            return null;
        }
    }
}

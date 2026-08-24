using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// The config, read once and re-read when the file changes.
///
/// <para>Nearly every endpoint needs the config, and the snapshot path is polled several times a
/// second per camera - so it cannot be a file read and a JSON parse per request, which is what
/// thirty-odd call sites were paying. It also cannot be a snapshot taken at start-up: a
/// <c>config set</c> from another process has to land without restarting the app.</para>
///
/// <para>So: cached, with the file's write time consulted at most once a second. The same shape,
/// for the same reasons, as <see cref="UserDirectory"/> beside it, whose comment carries the full
/// argument - and the same lesson applies as the one that took the wall down: a failure to read is
/// never cached as an answer. A corrupt file keeps the last-known-good rather than reading as "no
/// config", because "no config" is the state that 404s every endpoint on the site.</para>
///
/// <para><b>Read paths only.</b> A mutating endpoint must keep loading its own fresh copy: it
/// edits the loaded instance before saving it, and an edit made to the shared cached instance
/// would be visible to every concurrent reader before - and whether or not - the save happened.
/// After saving it calls <see cref="Changed"/>, so the page that saves and immediately re-reads
/// sees its own write instead of up to a second of the old answer.</para>
/// </summary>
public static class ConfigDirectory
{
    private static readonly Lock Gate = new();
    private static OpenTrueViewConfig? _config;
    private static DateTime _stamp = DateTime.MinValue;
    private static DateTime _checked = DateTime.MinValue;
    private static string _path = "";

    /// <summary>The config as last read, or null when there is no config file at all.</summary>
    public static OpenTrueViewConfig? Current
    {
        get
        {
            lock (Gate)
            {
                if (DateTime.UtcNow - _checked < TimeSpan.FromSeconds(1)) return _config;
            }

            return Reload();
        }
    }

    /// <summary>Call after writing, so the next request does not have to wait out the memo.</summary>
    public static void Changed()
    {
        lock (Gate) _checked = DateTime.MinValue;
    }

    private static OpenTrueViewConfig? Reload()
    {
        // The path is re-resolved every time rather than remembered, for the same reason
        // UserDirectory does it: OPENTRUEVIEW_CONFIG and a working-directory opentrueview.json are how a
        // scratch site is aimed, and a cache pinned to the first answer would quietly ignore both.
        var path = OpenTrueViewConfig.ResolvePath();
        var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

        lock (Gate)
        {
            _checked = DateTime.UtcNow;
            if (path == _path && written == _stamp) return _config;
        }

        OpenTrueViewConfig? loaded;
        try
        {
            loaded = File.Exists(path) ? OpenTrueViewConfig.Load(path) : null;
        }
        catch (Exception) when (LastKnownGood() is not null)
        {
            // A hand-edit with a stray comma, or a read that landed mid-Replace. The stamp is
            // deliberately not updated, so the next check retries the file rather than trusting
            // this cache for ever.
            return LastKnownGood();
        }

        lock (Gate)
        {
            _config = loaded;
            _path = path;
            _stamp = written;
            return _config;
        }
    }

    private static OpenTrueViewConfig? LastKnownGood()
    {
        lock (Gate) return _config;
    }
}

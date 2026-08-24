using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// One frame of a camera's substream, cached, for somebody to draw a detection zone on or to see
/// a classifier's boxes over.
///
/// <para>The grab itself lives in <see cref="SubstreamFrame"/> in the recorder, so that
/// <c>config ai --try</c> at the console and this page are looking at the <b>same picture in the
/// same geometry</b>. What would have drifted between two copies is which coordinate space a
/// measurement was made in - and a rectangle or a box landing on the wrong part of the scene is
/// invisible by construction, because what it affects never visibly happens.</para>
///
/// <para>What this adds is the cache, and it is not an optimisation: a frame costs an RTSP session
/// on a camera that is also recording, and opening the settings page would otherwise open fourteen
/// of them.</para>
/// </summary>
public sealed class ZoneFrame(ILogger<ZoneFrame> log)
{
    private readonly Dictionary<string, (DateTimeOffset At, byte[] Jpeg)> _cache = new();
    private readonly SemaphoreSlim _gate = new(2);

    /// <summary>Long enough that opening a few cards costs one session each, short enough to refresh.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromSeconds(20);

    /// <summary>Big enough to draw on, and the same 16:9 the detectors work in.</summary>
    public const int Width = 640;
    public const int Height = 360;

    public async Task<byte[]?> GetAsync(CameraConfig cam, bool force, CancellationToken ct)
    {
        if (!force && Cached(cam.Id) is { } fresh) return fresh;

        await _gate.WaitAsync(ct);

        try
        {
            // Checked again after the wait, because the request that held the gate may have been
            // this same camera - two cards opened together each paid a full RTSP session before
            // this, which is exactly the cost the cache exists to avoid. Same shape as the
            // snapshot proxy's per-variant single-flight.
            if (!force && Cached(cam.Id) is { } grabbedMeanwhile) return grabbedMeanwhile;
            var grabbed = await SubstreamFrame.GrabAsync(
                cam, w => log.LogWarning("zone frame {Camera}: {Warning}", cam.Id, w), ct);

            if (grabbed is not { } frame) return null;

            var jpeg = await SubstreamFrame.RenderAsync(frame.AnnexB, frame.Hevc, Width, Height, ct);
            if (jpeg is null) return null;

            lock (_cache) _cache[cam.Id] = (DateTimeOffset.UtcNow, jpeg);
            return jpeg;
        }
        catch (Exception ex)
        {
            log.LogWarning("zone frame {Camera}: {Message}", cam.Id, ex.Message);
            return null;
        }
        finally
        {
            _gate.Release();
        }
    }

    private byte[]? Cached(string id)
    {
        lock (_cache)
            return _cache.TryGetValue(id, out var hit) && DateTimeOffset.UtcNow - hit.At < Fresh
                ? hit.Jpeg : null;
    }
}

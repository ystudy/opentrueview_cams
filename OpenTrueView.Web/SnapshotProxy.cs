using System.Collections.Concurrent;
using System.Net;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// Fetches still frames from the cameras on the browser's behalf.
///
/// The browser cannot talk to the cameras itself, and it must not be able to. Two reasons:
/// the camera VLAN is not routable from wherever an operator is sitting, and the credentials
/// are ours to hold, not to hand out. So every image goes through here and the page only ever
/// sees <c>/api/cameras/{id}/snapshot</c>.
///
/// <b>Snapshot URIs are resolved live and never written to disk.</b> That is not tidiness -
/// `.17` returns its snapshot URI as
/// <c>/cgi-bin/snapshot.cgi?stream=1&amp;username=admin&amp;password=...</c>, with the password
/// in clear text in the query string. Storing that in <c>opentrueview.json</c> would undo the whole
/// point of keeping passwords in DPAPI. They are cached in memory for a few minutes and
/// forgotten when the process exits.
///
/// Why stills rather than video: a snapshot is produced by the camera's own JPEG encoder, so it
/// works on every camera regardless of codec. Ten of the fourteen here are HEVC on every
/// profile, and browser H.265 playback rides on hardware decode that this fleet's viewers may
/// not have - the recorder already proved that by failing to play its own valid HEVC file in
/// Chromium. A still-image wall sidesteps that entirely. Full-motion live view is a separate
/// job for the WebRTC relay.
/// </summary>
public sealed class SnapshotProxy
{
    private sealed record CachedUri(string? Uri, DateTimeOffset Expires);
    private sealed record CachedImage(byte[] Jpeg, DateTimeOffset Taken);

    private static readonly TimeSpan UriTtl = TimeSpan.FromMinutes(10);

    /// <summary>
    /// How long a *failed* snapshot-URI lookup is remembered, which must be far shorter than a
    /// successful one.
    ///
    /// Caching a failure for as long as a success is a trap that bites exactly when the system
    /// is under load: one ONVIF call that times out during a burst of polling leaves that camera
    /// showing "not answering" for ten minutes while it is in perfect health. Seen for real on
    /// `.32` — snapshots answered in 17 ms to curl and its RTSP was recording normally, but the
    /// wall had written it off. A short retry costs one ONVIF call; the alternative costs a
    /// camera on the wall.
    /// </summary>
    private static readonly TimeSpan FailedUriTtl = TimeSpan.FromSeconds(20);

    /// <summary>
    /// How much slower than its own measured fetch time a camera is polled.
    ///
    /// The ceiling on refresh rate is per camera, not global, and the spread is enormous:
    /// measured on this fleet, Reolink `.32` returns a snapshot in **27 ms** while Amcrest `.26`
    /// takes **638 ms** — twenty-three times longer — because `.26` renders a 1.7 MB 4K JPEG and
    /// ignores the request to use the substream profile. A single fixed interval therefore either
    /// throttles the fast cameras pointlessly or hammers the slow ones.
    ///
    /// Polling at twice a camera's own service time leaves it half its capacity for the job that
    /// actually matters: these cameras are simultaneously serving RTSP to the recorder *and* to
    /// Blue Iris, and a wall that costs recording frames is a bad trade.
    /// </summary>
    private const double PollingHeadroom = 2.0;

    private static readonly TimeSpan FloorInterval = TimeSpan.FromMilliseconds(200);
    private static readonly TimeSpan CeilingInterval = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Below this a JPEG is already small enough to send as-is. Scaling costs about 80 ms of
    /// FFmpeg process start, which is not worth paying to shrink a 48 KB image.
    /// </summary>
    private const int ScaleAboveBytes = 250 * 1024;

    private readonly ConcurrentDictionary<string, CachedUri> _uris = new();

    /// <summary>
    /// One HttpClient per camera, holding that camera's credential inside its handler - which
    /// the framework needs per request to answer Basic and Digest challenges, so this is the
    /// one place the app's "revealed per session and never held" rule is deliberately wider,
    /// and the stamp is what keeps it honest: a fingerprint of the <i>stored</i> secret (the
    /// ciphertext, never what it decrypts to), so a password change replaces the client and
    /// the old credential goes with it. Without the stamp the cache kept fetching with the old
    /// password for the life of the process - 503s on the wall - while URI resolution in the
    /// same method used the new one, a split nothing on screen could explain.
    /// </summary>
    private readonly ConcurrentDictionary<string, (string Stamp, HttpClient Client)> _clients = new();
    private readonly ConcurrentDictionary<string, CachedImage> _images = new();
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new();
    private readonly ConcurrentDictionary<string, TimeSpan> _serviceTimes = new();

    /// <summary>
    /// A camera that is unreachable must fail quickly. The wall polls continuously, so a
    /// long timeout turns one dead camera into a queue of stuck requests.
    /// </summary>
    private static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(6);

    /// <param name="maxWidth">
    /// Scale the result down to this width. The wall asks for a few hundred pixels because that
    /// is all a tile can show; the expanded view asks for none and gets what the camera sent.
    /// </param>
    public async Task<byte[]?> GetAsync(CameraConfig cam, bool mainStream, int maxWidth, CancellationToken ct)
    {
        var key = KeyFor(cam.Id, mainStream, maxWidth);
        var interval = IntervalFor(key);

        if (_images.TryGetValue(key, out var hit) && DateTimeOffset.UtcNow - hit.Taken < interval)
            return hit.Jpeg;

        // One fetch per camera at a time. Without this, fourteen tiles refreshing together after
        // a tab regains focus produce fourteen simultaneous requests to the same camera.
        var gate = _locks.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct);

        try
        {
            if (_images.TryGetValue(key, out hit) && DateTimeOffset.UtcNow - hit.Taken < interval)
                return hit.Jpeg;

            var started = DateTimeOffset.UtcNow;
            var fresh = await FetchAsync(cam, mainStream, ct);
            if (fresh is null) return null;

            // Timed around the camera fetch only. Scaling is our cost, not the camera's, and
            // charging it to the camera's budget would throttle a fast camera for our own work.
            _serviceTimes[key] = DateTimeOffset.UtcNow - started;

            if (maxWidth > 0 && fresh.Length > ScaleAboveBytes
                && await ScaleAsync(fresh, maxWidth, ct) is { } scaled) fresh = scaled;

            _images[key] = new CachedImage(fresh, DateTimeOffset.UtcNow);
            return fresh;
        }
        finally
        {
            gate.Release();
        }
    }

    /// <summary>
    /// A camera is measured per *variant*, not per camera. The same unit answers a 480 px
    /// substream tile and a full-size main-stream expansion at wildly different speeds - `.26`
    /// takes 638 ms for its 4K frame and a fraction of that once it is not being asked for one -
    /// so one pace per camera would be the wrong number for whichever request it did not come from.
    /// </summary>
    private static string KeyFor(string id, bool mainStream, int maxWidth) =>
        $"{id}|{(mainStream ? "main" : "sub")}|{maxWidth}";

    /// <summary>
    /// What this camera has earned. Unmeasured cameras start at the ceiling and speed up once
    /// they have proved they can keep up, which is the safe direction to be wrong in.
    /// </summary>
    private TimeSpan IntervalFor(string key)
    {
        if (!_serviceTimes.TryGetValue(key, out var service)) return CeilingInterval;

        var wanted = service * PollingHeadroom;
        return wanted < FloorInterval ? FloorInterval : wanted > CeilingInterval ? CeilingInterval : wanted;
    }

    /// <summary>
    /// How soon the caller should ask again for the picture it just received.
    ///
    /// Answered for the exact request that was served rather than for the camera as a whole. The
    /// version of this that keyed by camera id had to fold several variants into one entry, and
    /// `ToDictionary` throws on a duplicate key - so the first time anyone expanded a tile, that
    /// camera gained a second variant and *every* snapshot request began failing with a 500. A
    /// status-line nicety took the entire wall down, which is a poor trade at the best of times.
    /// </summary>
    public double PollAfterMs(string id, bool mainStream, int maxWidth) =>
        Math.Round(IntervalFor(KeyFor(id, mainStream, maxWidth)).TotalMilliseconds);

    /// <summary>
    /// Scales a JPEG with FFmpeg, as a subprocess. Doing it here rather than in the browser is
    /// what keeps the camera VLAN quiet: a tile is served at about 40 KB instead of 1.4 MB.
    /// A failure just returns null and the original is served, because a big picture beats none.
    /// </summary>
    private static async Task<byte[]?> ScaleAsync(byte[] jpeg, int maxWidth, CancellationToken ct)
    {
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("ffmpeg",
                $"-hide_banner -loglevel error -f image2pipe -i pipe:0 " +
                $"-vf scale='min({maxWidth},iw)':-2 -q:v 6 -f mjpeg pipe:1")
            {
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };

            using var p = System.Diagnostics.Process.Start(psi);
            if (p is null) return null;

            var output = new MemoryStream();

            var write = Task.Run(async () =>
            {
                try
                {
                    await p.StandardInput.BaseStream.WriteAsync(jpeg, ct);
                    p.StandardInput.Close();
                }
                catch { }
            }, ct);

            var drain = p.StandardError.ReadToEndAsync(ct);
            await p.StandardOutput.BaseStream.CopyToAsync(output, ct);
            await write;
            await drain;

            var bytes = output.ToArray();
            return bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? bytes : null;
        }
        catch
        {
            return null;
        }
    }

    private async Task<byte[]?> FetchAsync(CameraConfig cam, bool mainStream, CancellationToken ct)
    {
        if (cam.Password.Reveal() is not { } pass) return null;

        var uri = await ResolveAsync(cam, pass, mainStream, ct);
        if (uri is null) return null;

        var stamp = CredentialStamp(cam);

        var (_, client) = _clients.AddOrUpdate(
            cam.Id,
            _ => (stamp, NewClient(cam.Username, pass)),
            (_, old) =>
            {
                if (old.Stamp == stamp) return old;

                // The password changed. A fetch already in flight on the old client fails into
                // the catch below and the wall retries - the recoverable direction, against a
                // camera that would otherwise answer 503 until the process was restarted.
                old.Client.Dispose();
                return (stamp, NewClient(cam.Username, pass));
            });

        try
        {
            using var response = await client.GetAsync(uri, ct);
            if (!response.IsSuccessStatusCode) return null;

            var bytes = await response.Content.ReadAsByteArrayAsync(ct);

            // Some firmware answers 200 with an HTML error page rather than an image. Check the
            // JPEG magic instead of trusting the status, or the wall fills with broken tiles
            // that claim to be working.
            return bytes.Length > 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 ? bytes : null;
        }
        catch
        {
            // Camera down, timed out, refused - the wall shows it as offline and retries.
            // Never worth throwing: one bad camera must not break the page.
            return null;
        }
    }

    private HttpClient NewClient(string username, string pass)
    {
        // Basic and Digest are both handled by the handler; the cameras disagree about
        // which they want and this saves caring.
        var handler = new HttpClientHandler
        {
            Credentials = new NetworkCredential(username, pass),
            PreAuthenticate = true
        };

        return new HttpClient(handler) { Timeout = FetchTimeout };
    }

    /// <summary>
    /// A fingerprint of the stored secret as it sits in the config - its encoding and its
    /// ciphertext - hashed so that even a <c>plain</c>-encoded value never becomes a dictionary
    /// key. Changes exactly when the stored credential does.
    /// </summary>
    private static string CredentialStamp(CameraConfig cam) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes($"{cam.Username}\n{cam.Password.Enc}\n{cam.Password.Value}")));

    private async Task<string?> ResolveAsync(CameraConfig cam, string pass, bool mainStream, CancellationToken ct)
    {
        var key = $"{cam.Id}|{(mainStream ? "main" : "sub")}";

        if (_uris.TryGetValue(key, out var cached) && cached.Expires > DateTimeOffset.UtcNow)
            return cached.Uri;

        string? uri = null;

        try
        {
            var device = new OnvifDevice(
                cam.DeviceServiceUrl ?? OnvifDevice.DeviceUrlFor(cam.Host), cam.Username, pass);

            await device.ResolveServicesAsync(ct);
            var profiles = await device.GetProfilesAsync(ct);

            // Match the profile OpenTrueView already chose, so the wall shows the same substream the
            // recorder is watching rather than some other view of the scene.
            var wanted = mainStream ? cam.Record?.Token : cam.View?.Token;

            uri = profiles.FirstOrDefault(p => p.Token == wanted && p.SnapshotUri is not null)?.SnapshotUri
                  ?? profiles.FirstOrDefault(p => p.SnapshotUri is not null)?.SnapshotUri;
        }
        catch
        {
            // Cached as null below, so a camera without ONVIF is not re-probed on every poll.
        }

        _uris[key] = new CachedUri(uri, DateTimeOffset.UtcNow + (uri is null ? FailedUriTtl : UriTtl));
        return uri;
    }
}

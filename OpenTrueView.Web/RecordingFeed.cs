using System.Text.Json;
using System.Threading.Channels;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// The live wall's recording badges, pushed rather than polled.
///
/// <para><b>Why.</b> The wall used to ask <c>/api/recording</c> every twenty seconds. A motion clip
/// is often fifteen to thirty seconds long, so REC could come and go between two asks and never be
/// shown - somebody watching a person walk across the yard saw "watching" the whole time. Now the
/// recorder rewrites <c>recorder.json</c> the moment a clip opens or closes
/// (<see cref="RecorderHeartbeat.Nudge"/>), this watches that file, and every open wall is told
/// within about a second.</para>
///
/// <para><b>What it costs.</b> Nothing while nobody is looking: the watcher and the loop exist only
/// while at least one browser is subscribed. While somebody is, the state is worked out once and
/// shared by every subscriber - not once per browser, which is what polling did. The disk is still
/// read, on purpose (see <see cref="CameraRecording.MotionFailing"/>): every 3 seconds while a clip
/// is open, so a clip that stops growing turns amber; every 15 seconds otherwise, for the slow
/// changes - a recorder that died without a word, a continuous segment going stale.</para>
/// </summary>
public static class RecordingFeed
{
    private static readonly Lock Gate = new();
    private static readonly List<Channel<string>> Subscribers = [];
    private static readonly SemaphoreSlim Changed = new(0, 1);
    private static string? _last;
    private static CancellationTokenSource? _running;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>A stream is ended after this long, and the browser reconnects - which puts the
    /// session cookie through authorization again rather than trusting it for a whole day.</summary>
    public static readonly TimeSpan MaxStream = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(25);

    /// <summary>The badge state, without anything that changes merely because time passed - so
    /// two snapshots differ only when something on the wall should change.</summary>
    public static object Project(FleetRecording state) => new
    {
        recorderLooksStopped = state.RecorderLooksStopped,
        recorderRunning = state.RecorderRunning,
        armedNotDetecting = state.ArmedNotDetecting,
        cameras = state.Cameras.Select(c => new
        {
            c.Camera,
            c.Writing,
            c.Motion,
            c.MotionSince,
            c.MotionFailing,
            c.Continuous,
            c.Watching,
            c.ArmedNotDetecting,
            c.CanTrigger,
            c.ContinuousConfigured,
            c.LastMotion
        })
    };

    private static (string Json, bool Busy)? Compute()
    {
        if (ConfigDirectory.Current is not { } config) return null;

        var state = RecordingState.Read(config);
        var busy = state.Cameras.Any(c => c.Motion || c.MotionFailing);

        return (JsonSerializer.Serialize(Project(state), Json), busy);
    }

    /// <summary>Streams the badge state to one browser until it goes away or <see cref="MaxStream"/>.</summary>
    public static async Task StreamAsync(HttpContext http, CancellationToken stopping)
    {
        http.Response.ContentType = "text/event-stream";
        http.Response.Headers.CacheControl = "no-cache";
        http.Response.Headers["X-Accel-Buffering"] = "no";

        var channel = Channel.CreateBounded<string>(new BoundedChannelOptions(4)
        {
            // A browser that has fallen behind only needs the newest state, never the backlog.
            FullMode = BoundedChannelFullMode.DropOldest,
            SingleReader = true
        });

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted, stopping);
        lifetime.CancelAfter(MaxStream);
        var ct = lifetime.Token;

        Subscribe(channel);

        try
        {
            // The current state at once, so the wall is right the moment it connects.
            var first = Compute();
            if (first is { } f) await WriteAsync(http, $"data: {f.Json}\n\n", ct);
            else await WriteAsync(http, ": no config yet\n\n", ct);

            while (!ct.IsCancellationRequested)
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
                wait.CancelAfter(KeepAlive);

                try
                {
                    var message = await channel.Reader.ReadAsync(wait.Token);
                    await WriteAsync(http, $"data: {message}\n\n", ct);
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Nothing changed for a while. A comment line keeps proxies and the browser
                    // from deciding the connection is dead.
                    await WriteAsync(http, ": ping\n\n", ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            Unsubscribe(channel);
        }
    }

    private static async Task WriteAsync(HttpContext http, string text, CancellationToken ct)
    {
        await http.Response.WriteAsync(text, ct);
        await http.Response.Body.FlushAsync(ct);
    }

    private static void Subscribe(Channel<string> channel)
    {
        lock (Gate)
        {
            Subscribers.Add(channel);
            if (_running is not null) return;

            _running = new CancellationTokenSource();
            var token = _running.Token;
            _ = Task.Run(() => RunAsync(token));
        }
    }

    private static void Unsubscribe(Channel<string> channel)
    {
        lock (Gate)
        {
            Subscribers.Remove(channel);
            if (Subscribers.Count > 0 || _running is null) return;

            // Last one out: stop watching. Nobody is looking, so nothing is worth working out.
            _running.Cancel();
            _running = null;
            _last = null;
        }
    }

    /// <summary>Wakes the loop: the recorder's status file changed.</summary>
    private static void Poke()
    {
        try { if (Changed.CurrentCount == 0) Changed.Release(); } catch (SemaphoreFullException) { }
    }

    private static async Task RunAsync(CancellationToken ct)
    {
        FileSystemWatcher? watcher = null;

        try
        {
            var beat = RecorderHeartbeat.ResolvePath();
            var dir = Path.GetDirectoryName(beat)!;
            var name = Path.GetFileName(beat);

            if (Directory.Exists(dir))
            {
                // The recorder writes a temp file and swaps it in, which arrives as a rename on
                // Linux and as a change or rename on Windows - so all of them, for this name.
                watcher = new FileSystemWatcher(dir)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size
                };
                void On(string? n) { if (n is not null && n.Equals(name, StringComparison.OrdinalIgnoreCase)) Poke(); }
                watcher.Changed += (_, e) => On(e.Name);
                watcher.Created += (_, e) => On(e.Name);
                watcher.Deleted += (_, e) => On(e.Name);
                watcher.Renamed += (_, e) => On(e.Name);
                watcher.EnableRaisingEvents = true;
            }
        }
        catch
        {
            // No watcher - an unusual filesystem, or no inotify left. The timed reads below still
            // run, so the wall is slower to change but never wrong.
            watcher?.Dispose();
            watcher = null;
        }

        var busy = false;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var poked = await Changed.WaitAsync(TimeSpan.FromSeconds(busy ? 3 : 15), ct);

                // A swap is a burst of events; let it settle so the read sees the whole file.
                if (poked) await Task.Delay(150, ct);

                (string Json, bool Busy)? now;
                try { now = Compute(); }
                catch { continue; }

                if (now is not { } n) continue;
                busy = n.Busy;

                Channel<string>[] targets;
                lock (Gate)
                {
                    if (n.Json == _last) continue;
                    _last = n.Json;
                    targets = [.. Subscribers];
                }

                foreach (var t in targets) t.Writer.TryWrite(n.Json);
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            watcher?.Dispose();
        }
    }
}

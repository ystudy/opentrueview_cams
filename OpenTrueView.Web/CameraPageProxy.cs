using System.Collections.Concurrent;
using System.Net;
using System.Net.WebSockets;
using System.Security.Cryptography;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

/// <summary>
/// One camera's own web interface, passed through to an administrator's browser on the
/// camera-page port (<c>--camera-urls</c>). The rules - which bindings may exist, what crosses in
/// each direction - are <see cref="CameraPage"/>'s; this is the plumbing.
///
/// <para><b>Passed through, never read.</b> Nothing here parses or rewrites a camera's pages:
/// measured on this fleet, none of them needs it, and a proxy that edits HTML is one that breaks
/// with the next firmware. Bodies stream in both directions.</para>
///
/// <para><b>Only to a configured camera.</b> The destination is the camera's own host from
/// <c>opentrueview.json</c>, built by <see cref="CameraWeb"/> - never anything a request names -
/// so this cannot be turned into a way to reach some other machine on the camera network.</para>
/// </summary>
public static class CameraPageProxy
{
    private sealed class Grant(string camera, string user)
    {
        public string Camera { get; } = camera;
        public string User { get; } = user;
        public DateTimeOffset Opened { get; } = DateTimeOffset.UtcNow;
        public DateTimeOffset LastUsed { get; set; } = DateTimeOffset.UtcNow;

        /// <summary>Every cookie name this camera's page has used, so they can be cleared when a
        /// different camera is opened rather than handed to it.</summary>
        public ConcurrentDictionary<string, string> Cookies { get; } = new(StringComparer.OrdinalIgnoreCase);

        public bool Expired(DateTimeOffset now) =>
            now - LastUsed > CameraPage.Idle || now - Opened > CameraPage.Longest;
    }

    private static readonly ConcurrentDictionary<string, Grant> Grants = new();

    private static readonly HttpClient Http = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.None,
        ConnectTimeout = TimeSpan.FromSeconds(8),
        PooledConnectionIdleTimeout = TimeSpan.FromSeconds(30)
    })
    {
        // Long enough for the long-polls camera pages hold open for their own events.
        Timeout = TimeSpan.FromMinutes(3)
    };

    /// <summary>
    /// Open a camera for this browser: remember it, set the cookie that names it, and clear every
    /// cookie the previously opened camera used so one camera never sees another's session.
    /// </summary>
    public static void Open(HttpContext http, string camera, string user)
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (key, stale) in Grants)
            if (stale.Expired(now)) Grants.TryRemove(key, out _);

        if (http.Request.Cookies.TryGetValue(CameraPage.GrantCookie, out var old) &&
            Grants.TryRemove(old, out var previous) &&
            !string.Equals(previous.Camera, camera, StringComparison.OrdinalIgnoreCase))
        {
            foreach (var (name, path) in previous.Cookies)
                http.Response.Cookies.Delete(name, new CookieOptions { Path = path });
        }

        var token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        Grants[token] = new Grant(camera, user);

        http.Response.Cookies.Append(CameraPage.GrantCookie, token, new CookieOptions
        {
            HttpOnly = true,
            SameSite = SameSiteMode.Strict,
            Secure = http.Request.IsHttps,
            Path = "/"
        });
    }

    /// <summary>The whole of the camera-page port. Never calls on into the site.</summary>
    public static async Task HandleAsync(HttpContext http)
    {
        // An administrator with a browser session, and nothing else - a token is a machine's
        // credential and has no business opening a camera's admin page.
        var user = http.User;
        if (user.Identity?.IsAuthenticated != true ||
            user.Identity.AuthenticationType != Auth.Scheme ||
            !Auth.AtLeast(user, UserRole.Admin) ||
            !http.Request.Cookies.TryGetValue(CameraPage.GrantCookie, out var token) ||
            !Grants.TryGetValue(token, out var grant) ||
            grant.Expired(DateTimeOffset.UtcNow) ||
            !string.Equals(grant.User, Auth.NameOf(user), StringComparison.OrdinalIgnoreCase) ||
            http.RequestServices.GetRequiredService<UserDirectory>().Current
                .Find(Auth.NameOf(user) ?? "") is { MustChangePassword: true })
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        var config = ConfigDirectory.Current;
        var cam = config?.Cameras.FirstOrDefault(c =>
            string.Equals(c.Id, grant.Camera, StringComparison.OrdinalIgnoreCase));
        if (cam is null || CameraWeb.UrlFor(cam) is not { } cameraBase)
        {
            http.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        grant.LastUsed = DateTimeOffset.UtcNow;
        http.Response.Headers.CacheControl = CameraPage.NoStore;

        // The first stop after opening a camera: forget what this port's earlier cameras left in
        // the browser's cache, then go to this camera's front page. See CameraPage.OpenedPath.
        if (string.Equals(http.Request.Path.Value, CameraPage.OpenedPath, StringComparison.OrdinalIgnoreCase))
        {
            http.Response.Headers["Clear-Site-Data"] = "\"cache\"";
            http.Response.Redirect("/");
            return;
        }

        var cameraOrigin = cameraBase.TrimEnd('/');
        var ourOrigin = $"{http.Request.Scheme}://{http.Request.Host}";
        var cookies = CameraPage.ForwardCookies(http.Request.Headers.Cookie.ToString());
        foreach (var name in CameraPage.Names(cookies)) grant.Cookies.TryAdd(name, "/");

        if (http.WebSockets.IsWebSocketRequest)
        {
            await RelayWebSocketAsync(http, cameraOrigin, cookies);
            return;
        }

        var target = new Uri(cameraOrigin + http.Request.Path + http.Request.QueryString);
        using var request = new HttpRequestMessage(new HttpMethod(http.Request.Method), target);

        if (http.Request.ContentLength > 0 || http.Request.Headers.TransferEncoding.Count > 0)
            request.Content = new StreamContent(http.Request.Body);

        foreach (var (key, values) in http.Request.Headers)
        {
            if (CameraPage.DropToCamera(key)) continue;

            var value = key is "Origin" or "Referer"
                ? CameraPage.ToCamera(values.ToString(), ourOrigin, cameraOrigin)
                : values.ToString();

            if (!request.Headers.TryAddWithoutValidation(key, value))
                request.Content?.Headers.TryAddWithoutValidation(key, value);
        }

        request.Headers.Host = new Uri(cameraOrigin).Authority;
        if (cookies is not null) request.Headers.TryAddWithoutValidation("Cookie", cookies);

        HttpResponseMessage response;
        try
        {
            response = await Http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, http.RequestAborted);
        }
        catch (OperationCanceledException) when (http.RequestAborted.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            // Some camera pages ask things before sign-in that the camera answers by closing the
            // connection - the same with or without this proxy. Said plainly rather than as a 500,
            // which would read as OpenTrueView being broken.
            http.Response.StatusCode = StatusCodes.Status502BadGateway;
            http.Response.ContentType = "text/plain; charset=utf-8";
            await http.Response.WriteAsync($"The camera did not answer: {ex.Message}");
            return;
        }

        using (response)
        {
            http.Response.StatusCode = (int)response.StatusCode;

            foreach (var (key, values) in response.Headers.Concat(response.Content.Headers))
            {
                if (CameraPage.DropFromCamera(key)) continue;

                if (key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase))
                {
                    var kept = new List<string>();
                    foreach (var raw in values)
                    {
                        if (CameraPage.AcceptSetCookie(raw) is not { } ok) continue;
                        kept.Add(ok);
                        grant.Cookies[CameraPage.SetCookieName(ok)] = PathOf(ok);
                    }
                    if (kept.Count > 0) http.Response.Headers.SetCookie = kept.ToArray();
                    continue;
                }

                if (key.Equals("Location", StringComparison.OrdinalIgnoreCase))
                {
                    http.Response.Headers.Location = values
                        .Select(v => CameraPage.FromCamera(v, ourOrigin, cameraOrigin)).ToArray();
                    continue;
                }

                http.Response.Headers[key] = values.ToArray();
            }

            try
            {
                await using var body = await response.Content.ReadAsStreamAsync(http.RequestAborted);
                await body.CopyToAsync(http.Response.Body, http.RequestAborted);
            }
            catch (OperationCanceledException) { }
            catch (IOException) { }
        }
    }

    private static string PathOf(string setCookie)
    {
        var path = setCookie.Split(';', StringSplitOptions.TrimEntries)
            .FirstOrDefault(p => p.StartsWith("path=", StringComparison.OrdinalIgnoreCase));
        return path is null ? "/" : path[5..];
    }

    private static async Task RelayWebSocketAsync(HttpContext http, string cameraOrigin, string? cookies)
    {
        using var upstream = new ClientWebSocket();
        if (cookies is not null) upstream.Options.SetRequestHeader("Cookie", cookies);
        if (http.Request.Headers.Authorization.ToString() is { Length: > 0 } auth)
            upstream.Options.SetRequestHeader("Authorization", auth);
        upstream.Options.SetRequestHeader("Origin", cameraOrigin);
        foreach (var protocol in http.WebSockets.WebSocketRequestedProtocols)
            upstream.Options.AddSubProtocol(protocol);

        var target = new Uri("ws" + cameraOrigin[4..] + http.Request.Path + http.Request.QueryString);
        try
        {
            using var connect = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);
            connect.CancelAfter(TimeSpan.FromSeconds(10));
            await upstream.ConnectAsync(target, connect.Token);
        }
        catch
        {
            http.Response.StatusCode = StatusCodes.Status502BadGateway;
            return;
        }

        using var downstream = await http.WebSockets.AcceptWebSocketAsync(upstream.SubProtocol);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(http.RequestAborted);

        async Task Pump(WebSocket from, WebSocket to)
        {
            var buffer = new byte[64 * 1024];
            while (!stop.IsCancellationRequested)
            {
                var read = await from.ReceiveAsync(buffer, stop.Token);
                if (read.MessageType == WebSocketMessageType.Close)
                {
                    if (to.State == WebSocketState.Open)
                        await to.CloseOutputAsync(from.CloseStatus ?? WebSocketCloseStatus.NormalClosure,
                            from.CloseStatusDescription, CancellationToken.None);
                    return;
                }
                await to.SendAsync(buffer.AsMemory(0, read.Count), read.MessageType, read.EndOfMessage, stop.Token);
            }
        }

        try
        {
            await Task.WhenAny(Pump(upstream, downstream), Pump(downstream, upstream));
        }
        catch { }
        finally
        {
            stop.Cancel();
        }
    }
}

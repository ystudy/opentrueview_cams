using System.Text.Json;
using System.Text.Json.Serialization;
using OpenTrueView.Probe;
using OpenTrueView.Web;

// OpenTrueView settings UI.
//
// The recorder owns the config format, its validation and every probe; this app is a face on
// it and never a second implementation. Anything it can change, `config set` can change too,
// and both go through OpenTrueViewConfig.
//
// Bound to loopback by default and on purpose. This page edits where footage is written and
// reveals the camera inventory, so it is not something to expose to the property network by
// accident - putting it on the LAN should be a decision someone makes, with authentication in
// front of it, not the default that shipped.
//
// The authentication now exists (see Auth.cs), which is what makes that decision available at
// all. It does not make it automatic: the binding is still loopback until somebody passes
// --urls, and WebExposure.Refusals stops it starting if that happens before any account exists.
// The two halves of "safe to expose" are the binding and the accounts, and they must not come
// apart. Every API endpoint says who may call it, and the app refuses to start if one does not.
//
// Since 2026-08-20 there is a third half, and it is the last one: off loopback, plain HTTP puts
// the password and the cookie on the wire in the clear. So https:// in --urls is served with a
// certificate OpenTrueView makes for itself (WebCertificate), and plain HTTP off loopback is refused
// rather than warned about.

// --insecure-http is a bare flag, and the configuration binder rejects those - so it is read off
// argv and removed before the builder ever sees it.
var insecureHttp =
    args.Contains("--insecure-http", StringComparer.OrdinalIgnoreCase) ||
    Environment.GetEnvironmentVariable("OPENTRUEVIEW_INSECURE_HTTP") is "1" or "true";

// --api-urls names bindings that serve nothing but the token-checked API - the shape the
// phone-app plan forwards at the router, so a scanner meets an empty 401 instead of a sign-in
// form. Read off argv like --insecure-http and removed before the builder sees it; the rules
// themselves are ApiBinding's, in the recorder, where the self-test drives them.
var apiOn = Array.Empty<string>();

// --camera-urls names bindings that pass one camera's own web interface through to an
// administrator's browser - the rules are CameraPage's, in the recorder, and the plumbing is
// CameraPageProxy. Read off argv the same way and for the same reason.
var cameraOn = Array.Empty<string>();

// --acme-http-urls names a plain-HTTP listener - port 80, forwarded from the router - that answers
// nothing but Let's Encrypt's check file, for a site proving its name that way. It carries no
// sign-in and no page, so it is outside the plain-HTTP-off-loopback refusal: there is nothing on
// it to read in the clear but a token Let's Encrypt itself published.
var acmeOn = Array.Empty<string>();
var filteredArgs = new List<string>();
for (var i = 0; i < args.Length; i++)
{
    var arg = args[i];
    if (arg.Equals("--insecure-http", StringComparison.OrdinalIgnoreCase)) continue;
    if (arg.StartsWith("--api-urls=", StringComparison.OrdinalIgnoreCase))
    {
        apiOn = arg["--api-urls=".Length..]
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    if (arg.Equals("--api-urls", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 < args.Length)
            apiOn = args[++i]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    if (arg.StartsWith("--acme-http-urls=", StringComparison.OrdinalIgnoreCase))
    {
        acmeOn = arg["--acme-http-urls=".Length..]
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    if (arg.Equals("--acme-http-urls", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 < args.Length)
            acmeOn = args[++i]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    if (arg.StartsWith("--camera-urls=", StringComparison.OrdinalIgnoreCase))
    {
        cameraOn = arg["--camera-urls=".Length..]
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    if (arg.Equals("--camera-urls", StringComparison.OrdinalIgnoreCase))
    {
        if (i + 1 < args.Length)
            cameraOn = args[++i]
                .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        continue;
    }
    filteredArgs.Add(arg);
}

// Where the pages are served from, and it has to be said explicitly for a deployed install.
//
// ASP.NET Core resolves wwwroot against the *working directory*, which for a service is whatever
// the manager handed it. Found while writing the systemd unit and reproduced on this host by
// running the published app from an unrelated folder: it comes up, binds its port, logs "The
// WebRootPath was not found" at warning level, and then answers 404 for every page in the site.
// A server that starts and serves nothing is a much worse failure than one that refuses to start,
// and nothing about the command line that produced it looks wrong. The same trap is in the
// Windows scheduled-task advice, for the same reason.
//
// Fixed here rather than with a WorkingDirectory= line in a unit file, because that is a rule
// somebody writing their own unit would not know to keep.
//
// **Only when this executable's own directory has a wwwroot**, which distinguishes the two
// layouts rather than assuming one: a published install has wwwroot beside the binary, and
// `dotnet run` has it in the project directory while the binary sits in bin/Debug. Overriding
// unconditionally fixes the deployment and breaks development, which the first attempt did.
var appDirectory = AppContext.BaseDirectory;

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = filteredArgs.ToArray(),
    ContentRootPath = Directory.Exists(Path.Combine(appDirectory, "wwwroot")) ? appDirectory : null
});

// Loopback unless someone deliberately overrides it with --urls. The API-only bindings are
// part of the one listen list from here on, so every exposure rule - no accounts off loopback,
// no plain HTTP off loopback, the certificate being made when anything wants HTTPS - covers
// them without knowing they are special.
var siteOn = (builder.Configuration["urls"] ?? "http://127.0.0.1:5087")
    .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
var listenOn = siteOn.Concat(apiOn).Concat(cameraOn).ToArray();

builder.WebHost.UseUrls(string.Join(';', listenOn.Concat(acmeOn)));

// The certificate is made on demand rather than configured, because a site that has to obtain
// one before it can have encryption is a site that stays on plain HTTP. It is regenerated only
// when it is missing, unreadable, or expiring - never because this machine gained an address,
// which would re-pair every phone for nothing (see WebCertificate.Ensure). A new name is said.
if (OpenTrueView.Probe.WebExposure.WantsHttps(listenOn))
{
    try
    {
        var certificate = OpenTrueView.Probe.WebCertificate.Ensure(
            say: message => Console.WriteLine($"certificate: {message}"));

        // A selector rather than one certificate: the site's own name gets its Let's Encrypt or
        // uploaded certificate when there is one (NamedCertificate), and everything else - an IP
        // address, a Tailscale address, and the phone's API-only port always - keeps this one.
        // The phone pins this one's fingerprint, so a real certificate must never cost a re-pair.
        OpenTrueView.Web.Certificates.UseSelfSigned(certificate);
        OpenTrueView.Web.Certificates.PhonePorts = apiOn.Select(WebServerInfo.PortOf)
            .Where(p => p is not null).Select(p => p!.Value).ToHashSet();
        builder.WebHost.ConfigureKestrel(kestrel =>
            kestrel.ConfigureHttpsDefaults(https => https.ServerCertificateSelector = (connection, name) =>
                OpenTrueView.Web.Certificates.Select(
                    connection?.LocalEndPoint is System.Net.IPEndPoint local ? local.Port : 0, name)));

        Console.WriteLine(
            $"HTTPS with OpenTrueView's own certificate.\n" +
            $"  SHA-256   {OpenTrueView.Probe.WebCertificate.Fingerprint(certificate)}\n" +
            "  The browser will warn, because nothing vouches for this but this machine. Compare that\n" +
            "  fingerprint with the one the browser shows: matching means the warning was only \"nobody\n" +
            $"  vouched for this\". Print it again any time with:  {OpenTrueView.Probe.Executable.Probe} cert\n");
    }
    catch (Exception ex)
    {
        // Starting on HTTP after being asked for HTTPS would be the worst of all outcomes: it
        // would serve, and the person who typed https:// would have no reason to look again.
        Console.Error.WriteLine($"\nOpenTrueView.Web refuses to start: asked to serve HTTPS and could not " +
                                $"prepare a certificate.\n\n  {ex.Message}\n");
        return 1;
    }
}

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
});

builder.Services.AddSingleton<OpenTrueView.Web.SnapshotProxy>();
builder.Services.AddSingleton<OpenTrueView.Web.ZoneFrame>();
builder.Services.AddSingleton<OpenTrueView.Web.LiveStreamHub>();
builder.Services.AddSingleton<OpenTrueView.Web.TalkStreamHub>();
builder.Services.AddSingleton<OpenTrueView.Web.ClipArchive>();
builder.Services.AddSingleton<OpenTrueView.Web.FrameServer>();
builder.Services.AddSingleton<OpenTrueView.Web.MachineMonitor>();
builder.Services.AddOpenTrueViewAuth();

var app = builder.Build();

// Tell the read memo the instant any config write commits.
//
// Every mutating endpoint here goes through ConfigWriter.Update, which serialises load-modify-save
// across processes. Each of them used to call ConfigDirectory.Changed() in its own hand, right
// after its own Save(); wiring it once to the writer means a save can no longer be followed by a
// read of the config it replaced, and an endpoint added later cannot forget to do it.
ConfigWriter.Committed = ConfigDirectory.Changed;

// Refuse to start without the pages, rather than serving 404 for every one of them.
//
// ASP.NET Core's own answer to a missing wwwroot is a warning in the log and a server that comes
// up and answers nothing - which reads, from outside, as an app that is running fine and a site
// that is broken. Nobody watching a service start sees that warning. The content root above is
// what makes this correct in a deployed layout; this is the check that says so if it ever is not,
// and it catches every other way of getting there too - a bad WorkingDirectory in somebody's own
// unit file, an install that copied the binaries and not wwwroot.
if (!Directory.Exists(app.Environment.WebRootPath ?? ""))
{
    Console.Error.WriteLine(
        "\nOpenTrueView.Web refuses to start: the pages are not where it is looking for them.\n\n" +
        $"  looked in   {app.Environment.WebRootPath ?? "(nowhere - no web root resolved)"}\n" +
        $"  running as  {Environment.ProcessPath ?? AppContext.BaseDirectory}\n\n" +
        "  Without this it would start, listen, and answer 404 for every page in the site.\n" +
        "  Either wwwroot was not copied alongside the binaries, or the app was started with a\n" +
        "  working directory that is neither.\n");
    return 1;
}

// Refuse to be reachable from the network with nothing in front of us. Checked here rather than
// left to a deployment note, because "it worked when I added --urls" is not a signal that anyone
// had created an account.
{
    var accounts = app.Services.GetRequiredService<OpenTrueView.Web.UserDirectory>().Current;

    // A headless install's way in: with no accounts and a network binding, a one-time setup code
    // is made (or the existing one kept), printed below, and demanded by /api/setup from anything
    // that is not this machine. Spent once the first administrator exists - see SetupCode.
    string? setupCode = null;
    if (!accounts.Configured && listenOn.Any(u => !WebExposure.IsLoopback(u)))
    {
        try { setupCode = SetupCode.Ensure(); }
        catch (Exception ex) { Console.Error.WriteLine($"Could not make a setup code: {ex.Message}"); }
    }
    else if (accounts.Configured)
        SetupCode.Clear();

    if (WebExposure.Refusals(listenOn, accounts, insecureHttp, setupCodeArmed: setupCode is not null)
            .Concat(ApiBinding.Refusals(siteOn, apiOn))
            .Concat(CameraPage.Refusals(siteOn, apiOn, cameraOn))
            .Concat(AcmeHttpRefusals(acmeOn, listenOn)).ToList() is { Count: > 0 } refusals)
    {
        Console.Error.WriteLine("\nOpenTrueView.Web refuses to start:\n");
        foreach (var refusal in refusals) Console.Error.WriteLine($"  {refusal}\n");
        return 1;
    }

    foreach (var warning in WebExposure.Warnings(listenOn, accounts, insecureHttp))
        Console.Error.WriteLine($"WARNING: {warning}");

    if (setupCode is not null)
        Console.WriteLine(SetupCode.Banner(listenOn, setupCode));
    else if (!accounts.Configured)
        Console.WriteLine($"No accounts yet - open {listenOn[0]} to create the first administrator.\n" +
                          $"Accounts live in {OpenTrueView.Probe.Users.ResolvePath()}");
}

// Port 80 for Let's Encrypt: its check file and nothing else, before any sign-in, page or gate.
var acmePorts = acmeOn.Select(WebServerInfo.PortOf).Where(p => p is not null).Select(p => p!.Value).ToHashSet();
if (acmePorts.Count > 0)
{
    app.MapWhen(http => acmePorts.Contains(http.Connection.LocalPort), branch => branch.Run(async http =>
    {
        const string prefix = "/.well-known/acme-challenge/";
        var path = http.Request.Path.Value ?? "";
        if (path.StartsWith(prefix, StringComparison.Ordinal) &&
            NamedCertificate.Port80Answers.TryGetValue(path[prefix.Length..], out var answer))
        {
            http.Response.ContentType = "text/plain";
            await http.Response.WriteAsync(answer);
            return;
        }
        http.Response.StatusCode = StatusCodes.Status404NotFound;
    }));
    Console.WriteLine($"Let's Encrypt's check on {string.Join(", ", acmeOn)} - nothing else is served there.");
}

app.UseAuthentication();

// The camera-page port: the whole of it is CameraPageProxy, and nothing on it ever reaches the
// site - no page, no API, no static file. After authentication, because it admits nobody but an
// administrator's browser session.
var cameraPorts = cameraOn.Select(WebServerInfo.PortOf)
    .Where(p => p is not null).Select(p => p!.Value).ToHashSet();
if (cameraPorts.Count > 0)
{
    app.MapWhen(http => cameraPorts.Contains(http.Connection.LocalPort), branch =>
    {
        branch.UseWebSockets();
        branch.Run(CameraPageProxy.HandleAsync);
    });

    // A camera's page is the same *site* as OpenTrueView to a browser - different origin, same
    // host - so SameSite=Strict does not stop it sending requests here with the administrator's
    // session. Browsers put the Origin on every cross-origin write, so anything arriving from a
    // camera-page origin is refused outright. Camera firmware is not trusted to be benign.
    app.Use(async (http, next) =>
    {
        if (CameraPage.FromCameraPort(http.Request.Headers.Origin.ToString(), cameraPorts))
        {
            http.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }
        await next();
    });

    Console.WriteLine(
        $"Camera pages on {string.Join(", ", cameraOn)} - one camera's own web interface at a time, " +
        "for an administrator who opened it from the wall. Everybody else gets an empty 401.");
}

// The API-only door: after authentication, because the verdict needs to know whether a Bearer
// credential actually authenticated, and before everything else, so no page, no static file
// and no cookie endpoint exists on these ports at all. Everything refused is a uniform empty
// 401 - a scanner learns nothing, not even which rule it tripped.
var apiPorts = apiOn.Select(WebServerInfo.PortOf)
    .Where(p => p is not null).Select(p => p!.Value).ToHashSet();
if (apiPorts.Count > 0)
{
    app.Use(async (http, next) =>
    {
        if (!apiPorts.Contains(http.Connection.LocalPort)) { await next(); return; }

        var bearerAuthenticated =
            http.Request.Headers.Authorization.ToString()
                .StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) &&
            http.User.Identity?.IsAuthenticated == true;

        if (!ApiBinding.Allows(http.Request.Path.Value ?? "", bearerAuthenticated))
        {
            http.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }

        await next();
    });

    Console.WriteLine(
        $"API-only on {string.Join(", ", apiOn)} - nothing but the token-checked API is served " +
        "there. No page, no sign-in form, no cookie; a caller without a valid token gets an " +
        "empty 401 for everything.");
}

app.UseOpenTrueViewGate();
app.UseDefaultFiles();

// Every page and every shared script must revalidate.
//
// `UseStaticFiles` sends an ETag and a Last-Modified and *no* Cache-Control at all, which leaves
// the browser to guess - and Chrome's guess is roughly a tenth of the file's age, so a script that
// had sat unchanged for a few days gets held for hours after it changes. That is not a theoretical
// staleness: the navigation lives in session.js and the pages no longer carry their own, so a
// browser holding yesterday's copy of that one file renders every page with **no menu at all**.
// A site that looks broken is a worse outcome than any amount of revalidation traffic.
//
// "no-cache" does not mean do not cache - it means cache it, then ask before using it. The ETag
// is already there, so the usual answer is a 304 with no body. The whole site is thirteen files
// and about 300 KB, on a LAN, for a handful of people, so that costs nothing worth measuring.
//
// This applies to every static file rather than to a list of extensions, which is what made
// theme.css correct on the day it was added without anybody having to remember it - the same
// reason the [hidden] rule guards the absence rather than naming the offenders.
//
// The alternative - fingerprinted filenames - needs a build step this project does not have, and
// would put the version of each script into every page that references it: eight places to
// remember to update, which is precisely the shape of the bug that made this necessary.
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx =>
        ctx.Context.Response.Headers.CacheControl = "no-cache, must-revalidate"
});
app.UseWebSockets();
app.UseAuthorization();

// A refused save is an answer, not a crash.
//
// **503** is the one that fires today. Every endpoint that changes a setting goes through
// ConfigWriter.Update, so the ordinary two-tabs case queues rather than colliding - but the lock
// is bounded at ten seconds rather than waited on for ever, because a settings page that hangs is
// worse than one that says the file is busy. Measured end to end: with another process holding
// the lock, /api/cameras/order waits 10.1s and answers 503 with nothing written.
//
// **409 is deliberately here and is currently unreachable from this app**, which is worth saying
// plainly rather than leaving somebody to wonder. It fires when a config is saved outside Update -
// loaded, modified over some slow span, and written back to a file that moved underneath. No
// endpoint does that any more: adding a camera and writing an encoder setting both probe outside
// the lock and then splice their one result into a config re-read inside it, which never loses
// either change. The mapping stays because `Save()` is still the obvious thing for the next
// endpoint to reach for, and it should fail as a clean 409 rather than as a 500. The console keeps
// several genuine users of it - `config add`, `add-subnet`, `rescan`, `tune` - where the same
// exception ends up as one clear line and exit 1.
//
// Neither is a 500, because 500 says this app is broken and it is not: somebody else's change
// landed, or nobody's did, and repeating it works. The body is the same { errors: [...] } every
// page already renders, so no surface needed teaching about either.
app.Use(async (context, next) =>
{
    try
    {
        await next(context);
    }
    catch (ConfigChangedException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status409Conflict;
        await context.Response.WriteAsJsonAsync(new { errors = new[] { ex.Message } });
    }
    catch (ConfigBusyException ex) when (!context.Response.HasStarted)
    {
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        await context.Response.WriteAsJsonAsync(new { errors = new[] { ex.Message } });
    }
});

// Started here rather than lazily on the first request, so the trend is populated whether or not
// anybody has opened the page - which is the entire difference between a monitor and a readout.
app.Services.GetRequiredService<OpenTrueView.Web.MachineMonitor>();

app.MapSessionEndpoints();
SecondStepSignIn.Map(app);
OpenTrueView.Web.Certificates.Map(app, port80Listening: acmeOn.Length > 0);
app.Lifetime.ApplicationStarted.Register(() =>
    _ = OpenTrueView.Web.Certificates.RenewLoopAsync(app.Lifetime.ApplicationStopping));
app.MapExportEndpoints();

// ---------------------------------------------------------------- live wall

/// The wall polls this once per camera per second or so. It answers with the camera's own JPEG,
/// which is why it works for every camera on the fleet regardless of codec.
app.MapGet("/api/cameras/{id}/snapshot", async (
    string id, OpenTrueView.Web.SnapshotProxy proxy, HttpContext http, CancellationToken ct,
    bool main = false, int w = 0) =>
{
    // Through the memo rather than Load(): this is polled several times a second per camera,
    // and it was re-reading and re-parsing the whole config file on every poll.
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var cam = config.Find(id);
    if (cam is null) return Results.NotFound();

    // Clamped so a crafted query cannot ask the host to scale to something enormous.
    var width = w <= 0 ? 0 : Math.Clamp(w, 120, 1920);

    var jpeg = await proxy.GetAsync(cam, main, width, ct);

    // 503 rather than 404: the camera exists and is expected back, and the page distinguishes
    // "no such camera" from "this one is not answering right now".
    if (jpeg is null) return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    http.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate";

    // Tell the caller how soon this camera will have something new. The wall schedules from
    // this rather than from a fixed rate, so a camera that answers in 27 ms is not held to the
    // pace of one that takes 638 ms.
    http.Response.Headers["X-Poll-After"] =
        ((int)proxy.PollAfterMs(cam.Id, main, width)).ToString();

    return Results.File(jpeg, "image/jpeg");
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// Real video, for the cameras whose stream a browser can decode. The tiles pull the substream;
/// the expanded view may ask for the record stream with ?main=true, which is what makes a zoomed
/// view full-motion on a camera whose main stream this browser can play. Everything else stays
/// on stills - see LiveStreamHub for why the fleet splits here.
app.Map("/api/cameras/{id}/live", async (
    string id, OpenTrueView.Web.LiveStreamHub hub, HttpContext http, CancellationToken ct,
    bool main = false, bool audio = false) =>
{
    if (!http.WebSockets.IsWebSocketRequest)
        return Results.BadRequest(new { errors = new[] { "This endpoint speaks WebSocket." } });

    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var cam = config.Find(id);
    if (cam is null) return Results.NotFound();

    using var socket = await http.WebSockets.AcceptWebSocketAsync();

    // Refused after the upgrade rather than before it, so the page hears *why* on the socket it
    // already has and can fall back to stills with an explanation instead of a blank tile.
    // Supports() asks only whether the camera has the stream at all - the codec refusal it once
    // asked about was deleted when HEVC turned out to play, so the message must not claim it.
    var supported = main
        ? OpenTrueView.Web.LiveStreamHub.SupportsMain(cam)
        : OpenTrueView.Web.LiveStreamHub.Supports(cam);

    if (!supported)
    {
        await OpenTrueView.Web.LiveStreamHub.CloseAsync(socket,
            $"This camera has no {(main ? "record stream" : "substream")} configured; showing stills.",
            fatal: true);
        return Results.Empty;
    }

    // Listening is refused here rather than in the hub, because whether it is allowed is a
    // question about the site's config and the hub only knows about a camera and a socket. A
    // caller that asked and is not allowed still gets its video: the ready message says the
    // stream carries no audio and why, which is a better answer than a closed socket for a page
    // whose picture was working a moment ago.
    var listening = !audio ? OpenTrueView.Web.Listening.NotAsked
        : config.ListenEnabledFor(cam) ? OpenTrueView.Web.Listening.Allowed
        : OpenTrueView.Web.Listening.NotEnabled;

    await hub.ServeAsync(cam, main, listening, socket, ct);
    return Results.Empty;
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// Talking through a camera's speaker. The only endpoint in this app that emits anything into
/// the property, which is why it is operator work rather than a viewer's: a viewer may watch and
/// listen to everything here, and this is the line between observing a place and acting on it.
app.Map("/api/cameras/{id}/talk", async (
    string id, OpenTrueView.Web.TalkStreamHub talk, HttpContext http, CancellationToken ct) =>
{
    if (!http.WebSockets.IsWebSocketRequest)
        return Results.BadRequest(new { errors = new[] { "This endpoint speaks WebSocket." } });

    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var cam = config.Find(id);
    if (cam is null) return Results.NotFound();

    using var socket = await http.WebSockets.AcceptWebSocketAsync();

    // Refused after the upgrade, like the live path, so a client hears why on the socket it has
    // rather than having to infer it from a status code it cannot see.
    if (!config.TalkEnabledFor(cam))
    {
        await OpenTrueView.Web.LiveStreamHub.CloseAsync(socket,
            "Talking through this camera is not switched on. It is off by default and per camera: " +
            "'config set " + cam.Id + " talkAudio true', on a camera that has a speaker.",
            fatal: true);
        return Results.Empty;
    }

    await talk.ServeAsync(cam, socket, OpenTrueView.Web.Auth.ActorOf(http), ct);
    return Results.Empty;
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

// ---------------------------------------------------------------- health

/// Inspects one camera. One at a time on purpose: each check opens a real connection to a camera
/// that is also recording, and a page that fires fourteen of these at once is a burst of load on
/// the fleet for a screen nobody is watching yet. The page walks the list itself.
app.MapGet("/api/health/{id}", async (string id, HttpContext http, CancellationToken ct, bool wire = false) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    // The wire check is the only one that costs the fleet anything - twelve seconds of main
    // stream per camera, against cameras that are also recording - which is why it has always
    // been opt-in. That makes it an operator's call rather than anybody's: a viewer refreshing a
    // health page should not be able to pull twelve seconds of 4K off fourteen cameras at once.
    var onTheWire = wire && OpenTrueView.Web.Auth.AtLeast(http.User, UserRole.Operator);

    var report = await CameraHealth.InspectAsync(config, cam, onTheWire, ct);

    return Results.Ok(new
    {
        report.Camera,
        report.Name,
        report.Host,
        report.Healthy,
        report.HasWarnings,
        report.WebUi,
        report.Mac,
        // Said rather than silently downgraded, or a viewer would read a keyframe row that is
        // simply absent as a camera with nothing to report.
        wireRefused = wire && !onTheWire,
        checks = report.Checks.Select(c => new
        {
            c.Name,
            state = c.State.ToString().ToLowerInvariant(),
            c.Detail,
            c.Advice
        })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

// ---------------------------------------------------------------- camera time

/// What a camera's own clock read at a moment of recorded footage.
///
/// This is answered from `ClockHistory`, never by asking the camera - the camera can only say what
/// its clock reads now, and the question is always about a moment that has already passed. On this
/// fleet the difference is decades: a clip recorded on 2026-08-19 from cam-23 carries a burnt-in
/// overlay reading 2006, and that camera's clock is correct today.
///
/// It reads a file and never touches the fleet, so it is a viewer's call - the same viewer who can
/// already see the footage this describes. Deliberately does not go and take a fresh reading: doing
/// so would put an ONVIF call on a path the review page walks as the playhead moves, and the fresh
/// reading would be the one answer that is certainly not the one being asked for.
app.MapGet("/api/clock/{id}", (string id, long at) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    var moment = DateTimeOffset.FromUnixTimeMilliseconds(at).ToLocalTime();
    var estimate = ClockHistory.EstimateAt(cam.Id, moment);

    return Results.Ok(new
    {
        camera = cam.Id,
        known = estimate.Known,
        // Milliseconds, signed, camera minus us. The page adds it to the moment rather than
        // being handed a formatted string, so that one place formats a time of day and it is the
        // same place that formats every other one on that page.
        driftMs = estimate.Drift?.TotalMilliseconds,
        // What the camera's own screen read - the number burnt into the picture, which is not the
        // same as its UTC offset and on this fleet differs from it by an hour. That is the one the
        // readout shows, because it is the one a reviewer can see.
        faceMs = estimate.Face?.TotalMilliseconds,
        estimate.Confidence,
        measuredAt = estimate.From?.At,
        mode = estimate.From?.Mode,
        estimate.Corrected
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

// ---------------------------------------------------------------- clip archive

/// The listing. A directory walk over day folders, so a request for one day never opens another.
/// Whether footage is actually being written, per camera.
///
/// **Viewer-visible on purpose, and it is the one operational fact that is.** Everything else a
/// viewer is told is about watching; this is about whether there will be anything to watch later.
/// Somebody looking at a wall of moving pictures reasonably concludes it is being recorded, and
/// on this system that is a separate question with a separate answer - the live wall is its own
/// RTSP session and would look exactly the same with the recorder stopped. Withholding that from
/// the least-privileged role would leave the people most likely to be watching as the ones least
/// able to notice.
///
/// Its own endpoint rather than a field on /api/settings, which the wall fetches once at boot:
/// a page somebody leaves open all day would then show whether the recorder was running when
/// they opened it, which is a claim that rots into a lie without anything changing on screen.
app.MapGet("/api/recording", () =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var state = RecordingState.Read(config);

    return Results.Ok(new
    {
        recorderLooksStopped = state.RecorderLooksStopped,
        recorderRunning = state.RecorderRunning,
        recorderUptimeSeconds = state.RecorderUptime?.TotalSeconds,

        // Armed is not detecting. Fleet-level, because it is one fact about the recorder.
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
            c.LastMotion,
            quietFor = c.QuietFor
        })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// The same answer as /api/recording, pushed: a Server-Sent Events stream that sends the state
/// when it connects and again whenever it changes - within about a second of a clip opening or
/// closing. See RecordingFeed for why, and for what it costs. The wall falls back to asking
/// /api/recording if this stream cannot be held open.
app.MapGet("/api/recording/events", (HttpContext http) =>
    OpenTrueView.Web.RecordingFeed.StreamAsync(http, app.Lifetime.ApplicationStopping))
    .RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// Starting and stopping the recorder.
///
/// **Administrator only, and a POST.** Starting one puts real load on fourteen cameras and
/// begins writing to the footage volume; stopping one means the property is not being recorded.
/// Neither belongs behind a link somebody can follow by accident.
/// Whether anything is recording the property. Viewer, deliberately.
///
/// It is the first question anybody has about a security system, and until this existed the only
/// place to ask it was the machine page, which two of the three roles cannot open - so somebody
/// watching a wall of live cameras had no way to tell whether any of it was being kept. Nothing
/// here describes the machine; it is one bit about the site plus when it started.
app.MapGet("/api/recorder", () =>
{
    var beat = RecorderHeartbeat.Read();
    var age = beat?.Age(DateTimeOffset.UtcNow);
    // The one staleness definition, not a literal - this drives the menu-bar light, and a light
    // with its own private definition of "alive" is how the surfaces come to disagree.
    var running = age is { } a && a < RecorderHeartbeat.Stale;

    return Results.Ok(new
    {
        running,

        // A heartbeat that is present but old is the state worth telling somebody about: the
        // recorder removes the file when it shuts down cleanly, so this means it did not shut
        // down - it died, and nobody has noticed.
        stale = beat is not null && !running,
        since = beat?.StartedAt,
        cameras = beat?.Cameras.Count ?? 0,

        // Armed is not detecting, and this light is the thing that said otherwise for six hours.
        // Counted here rather than named because the bar has room for a light and a number; the
        // names are one click away on the health page, which is where the remedy is anyway.
        //
        // Only from a live heartbeat: a stale one describes a recorder that is already gone, and
        // reporting its last known detection state would be answering a question about a process
        // that no longer exists.
        notDetecting = running
            ? beat!.Cameras.Count(c => c.Detecting == false)
            : 0,

        // Running, but holding off until there are cameras to record - a fresh install's
        // recorder service sits here until setup finishes. See RunCommand.WaitForCamerasAsync.
        waiting = running && beat!.Waiting
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// The setup wizard's last step: get recording going. A recorder already running and waiting for
/// cameras (the packaged install's service) is told to look again, which starts it at once; with
/// no recorder at all (a Windows install with no start-up entry, or `dotnet run`) one is started.
app.MapPost("/api/wizard/finish", (HttpContext http) =>
{
    if (ConfigDirectory.Current is not { } config || !config.Cameras.Any(c => c.Enabled))
        return Results.BadRequest(new { errors = new[] { "Add at least one camera first." } });

    var beat = RecorderHeartbeat.Read();
    var running = beat is not null && beat.Age(DateTimeOffset.UtcNow) < RecorderHeartbeat.Stale;

    if (running)
    {
        RecorderControl.RequestReload();
        return Results.Ok(new
        {
            message = beat!.Waiting
                ? "Recording is starting."
                : "The recorder was already running. Restart it from the Machine page so it picks up the new cameras.",
            restartNeeded = !beat.Waiting
        });
    }

    var (started, message) = RecorderControl.Start();
    if (started)
        EventLog.Write(EventLog.RecorderStarted, OpenTrueView.Web.Auth.ActorOf(http), null, "started by the setup wizard");

    return started
        ? Results.Ok(new { message = "Recording is starting." })
        : Results.BadRequest(new { errors = new[] { message } });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/recorder/start", (HttpContext http) =>
{
    var (started, message) = RecorderControl.Start();

    if (started)
        EventLog.Write(EventLog.RecorderStarted, OpenTrueView.Web.Auth.ActorOf(http), null, message);

    return started
        ? Results.Ok(new { message })
        : Results.BadRequest(new { errors = new[] { message } });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/recorder/stop", (HttpContext http) =>
{
    var (stopping, message) = RecorderControl.Stop();

    if (stopping)
        EventLog.Write(EventLog.RecorderStopped, OpenTrueView.Web.Auth.ActorOf(http), null, message);

    return stopping
        ? Results.Ok(new { message })
        : Results.BadRequest(new { errors = new[] { message } });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Whether the recorder comes back by itself after this machine restarts.
///
/// **Administrator only, including the reading half**, which the recorder's own running/stopped
/// bit deliberately is not. That bit is one fact about the site and every role is entitled to it.
/// This is a fact about the host: it names an account, a path into the install, and what the host
/// manages its services with - the same reasons `/api/machine` is admin-only.
///
/// It also carries the two accounts side by side, because on a fleet whose camera passwords are
/// bound to one account the choice between a start-up entry and a log-on one is not a preference.
/// See `Autostart.AccountBoundCameras`.
app.MapGet("/api/autostart", () =>
{
    var accountBound = ConfigDirectory.Current is { } config
        ? Autostart.AccountBoundCameras(config)
        : [];

    // Both entries, always. "Does this site come back on its own" is a question about the site,
    // and answering it about the recorder alone is how somebody ends up with recording that
    // returns after a power cut and no pages to see it on.
    var entries = Autostart.Role.All.Select(role =>
    {
        var report = Autostart.Report(role);

        return new
        {
            role = role.Key,
            what = role.What,
            installed = report.Installed,
            unreadable = report.Unreadable,
            armed = report.Armed,
            runsAs = report.RunsAs,
            trigger = report.Trigger,
            command = report.Command,
            notes = report.Notes,
            faults = report.Faults,

            // For an entry that exists, the config *it* would resolve, worked out from its own
            // executable. For one that does not, what an install from here would land on - so the
            // panel can say it before anybody presses anything. An entry cannot carry
            // OPENTRUEVIEW_CONFIG, so neither is always the config this process is reading, and that
            // difference is the second thing the install refuses over.
            config = report.Config ?? Autostart.ConfigTheEntryWouldUse()
        };
    }).ToList();

    return Results.Ok(new
    {
        manager = Autostart.Manager(),
        entries,
        accountBound,

        // Named rather than counted, because the remedy differs per file - and because this is
        // what decides whether the web app can have a start-up entry at all.
        webSecretsUnreadable = Autostart.WebSecretsSystemCannotRead(),
        thisAccount = $"{Environment.UserDomainName}\\{Environment.UserName}"
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/autostart", (HttpContext http, AutostartRequest? body) =>
{
    if (!OpenTrueViewConfig.Exists())
        return Results.BadRequest(new { errors = new[] { "There is no config, so there is no site to arm." } });

    var atLogon = body?.AtLogon ?? false;
    var role = RoleOf(body?.Role);

    // The same judgements the command line makes, from the same method. A second copy here would
    // be a second opinion about whether an install is honest, and the one in the page is the one
    // people would believe.
    var armConfig = OpenTrueViewConfig.Load();

    var blockers = Autostart.Blockers(
        Autostart.AccountBoundCameras(armConfig),
        atLogon,
        OpenTrueViewConfig.ResolvePath(),
        Autostart.ConfigTheEntryWouldUse(),

        // Same judgement, different remedy: nobody reading this in a browser has a console in
        // front of them, and a refusal whose only way out is a command they cannot run is a
        // refusal with no way out.
        atAConsole: false,
        role,
        Autostart.WebSecretsSystemCannotRead(),
        Ffmpeg.Probe().ForAService,
        Ffmpeg.CamerasThatWouldRecordNothing(armConfig));

    if (blockers.Count > 0) return Results.BadRequest(new { errors = blockers });

    var (installed, message) = Autostart.Install(atLogon, role);

    if (installed)
        EventLog.Write(EventLog.AutostartChanged, OpenTrueView.Web.Auth.ActorOf(http), role.Key,
            $"{role.Key} will start {(atLogon ? "at log on" : "at start-up")}");

    return installed
        ? Results.Ok(new { message })
        : Results.BadRequest(new { errors = new[] { message } });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapDelete("/api/autostart", (HttpContext http, string? role) =>
{
    var which = RoleOf(role);
    var (removed, message) = Autostart.Remove(which);

    if (removed)
        EventLog.Write(EventLog.AutostartChanged, OpenTrueView.Web.Auth.ActorOf(http), which.Key,
            $"{which.Key} will no longer start by itself");

    return removed
        ? Results.Ok(new { message })
        : Results.BadRequest(new { errors = new[] { message } });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Letting a SYSTEM-run web app read its own account store and certificate. Its own endpoint
/// rather than a step inside the install, because it changes who can read a file full of password
/// verifiers - and that should be something somebody chose, not small print.
app.MapPost("/api/autostart/grant-system", (HttpContext http) =>
{
    var done = Autostart.GrantSystem();

    if (done.Count > 0)
        EventLog.Write(EventLog.AutostartChanged, OpenTrueView.Web.Auth.ActorOf(http), "grant-system",
            $"SYSTEM granted read on {string.Join(", ", done.Select(Path.GetFileName))}");

    return Results.Ok(new
    {
        message = done.Count == 0
            ? "Nothing to do — SYSTEM could already read them."
            : $"SYSTEM can now read {string.Join(" and ", done.Select(Path.GetFileName))}."
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

static Autostart.Role RoleOf(string? key) =>
    string.Equals(key, "web", StringComparison.OrdinalIgnoreCase)
        ? Autostart.Role.Web
        : Autostart.Role.Recorder;

// The poster strip is a face per camera, not a result - see the comment inside the endpoint -
// and finding one costs two directory listings per camera per request. Memoised briefly: a
// poster only changes when a newer clip closes, and ten seconds of staleness on a thumbnail id
// is invisible, where fourteen cameras' listings per archive refresh are not.
var posterCache = new System.Collections.Concurrent.ConcurrentDictionary<string, (string? Id, DateTime At)>();

string? PosterOf(OpenTrueViewConfig config, string cameraId)
{
    if (posterCache.TryGetValue(cameraId, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromSeconds(10))
        return hit.Id;

    var id = ClipIndex.Poster(config, cameraId);
    posterCache[cameraId] = (id, DateTime.UtcNow);
    return id;
}

app.MapGet("/api/clips", (string? camera, string? from, string? to,
                          string? fromTime, string? toTime, int limit = 200) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    // An unknown camera is a 404, not an empty list: "no clips" and "no such camera" are
    // different answers and the page says different things about them.
    if (camera is { Length: > 0 } && config.Find(camera) is null)
        return Results.NotFound(new { errors = new[] { $"No camera '{camera}'." } });

    // Both ends or neither. Half a window is not a window, and guessing the missing half -
    // midnight, or now - would answer a different question than the one that was asked.
    var (openAt, closeAt) = (Moment(fromTime), Moment(toTime));
    if (openAt is null || closeAt is null) (openAt, closeAt) = (null, null);

    var clips = ClipIndex.Query(
        config,
        camera is { Length: > 0 } ? config.Find(camera)!.Id : null,
        Day(from), Day(to),
        Math.Clamp(limit, 1, 2000),
        openAt, closeAt);

    return Results.Ok(new
    {
        clips = clips.Select(c => new
        {
            c.Id, c.Camera, c.Started, c.Seconds, c.Bytes, c.Frames,
            c.Width, c.Height, c.Codec, c.Trigger, c.TriggerAt, c.Subject,
            indexed = c.FromSidecar, c.Recording, c.Held
        }),
        // The poster is what lets the camera filter be a row of pictures. It is deliberately not
        // filtered by anything above: it is a face for the camera, not a result, so it must not
        // disappear the moment somebody narrows the listing to a different camera - which is
        // exactly when they need the others to still be recognisable enough to switch to.
        cameras = config.Cameras.Where(c => c.Enabled)
            .Select(c => new { c.Id, c.Name, poster = PosterOf(config, c.Id) }),

        // So the page can say "showing the newest 200 of these" rather than quietly ending. A
        // listing that stops at its cap with no mark looks identical to one that ran out of
        // footage, and on this archive those are very different facts.
        limit = Math.Clamp(limit, 1, 2000)
    });

    static DateOnly? Day(string? s) =>
        DateOnly.TryParseExact(s ?? "", "yyyy-MM-dd", out var d) ? d : null;

    // "22:00" and "22:00:00" both, because one comes from an <input type=time> and the other
    // from somebody typing into a URL.
    static TimeOnly? Moment(string? s) =>
        TimeOnly.TryParseExact(s ?? "", "HH:mm", out var t) ? t
        : TimeOnly.TryParseExact(s ?? "", "HH:mm:ss", out var u) ? u
        : null;
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

// The clip id contains slashes - it is {camera}/{date}/{file} - so it travels as a query
// parameter rather than in the path. A catch-all route segment cannot be followed by anything.
// Legal hold. A POST rather than a GET because it changes what retention will do, and it is the
// one thing on this page that can outlive the person who clicked it.
app.MapPost("/api/clips/hold", (HttpContext http, string id, bool release = false, string? reason = null) =>
{
    // Read-only against the config - what a hold writes is a marker beside the footage.
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    // Both ids are validated by their own index against the config and the date format, so a
    // path from a URL never reaches the filesystem unexamined.
    if (Holds.PathFor(config, id) is not { } path) return Results.NotFound();

    if (release)
    {
        // Read before releasing: the note says who placed it and why, and after the marker is
        // gone that is unrecoverable. A release with no record of what it undid is the entry
        // somebody would most want a year from now.
        var releasing = Holds.Read(Holds.MarkerFor(path));

        Holds.Release(path);

        EventLog.Write(EventLog.HoldReleased, OpenTrueView.Web.Auth.ActorOf(http), id,
            releasing is null ? null : $"placed {releasing.Placed.LocalDateTime:yyyy-MM-dd HH:mm}" +
                                       (releasing.By is { Length: > 0 } ? $" by {releasing.By}" : "") +
                                       (releasing.Reason is { Length: > 0 } ? $" - {releasing.Reason}" : ""));

        return Results.Ok(new { id, held = false });
    }

    // The hold's "by" field was written as a note to a future reader rather than a login, because
    // when it was built there were no logins. There are now, and this is the whole point of
    // having them: a year from now the question about a piece of protected evidence is who
    // decided to protect it, and the answer should not be whatever they typed.
    var hold = Holds.Place(path, reason, OpenTrueView.Web.Auth.NameOf(http.User));

    EventLog.Write(EventLog.HoldPlaced, OpenTrueView.Web.Auth.ActorOf(http), id, hold.Reason);

    return Results.Ok(new { id, held = true, placed = hold.Placed, hold.Reason, hold.By });
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

app.MapGet("/api/clips/thumb", async (
    string id, OpenTrueView.Web.ClipArchive archive, HttpContext http, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (ClipIndex.Find(config, id) is not { } clip) return Results.NotFound();

    if (await archive.ThumbnailAsync(clip, ct) is not { } jpeg)
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);

    // A clip never changes once closed, so its thumbnail can be cached hard. This is the one
    // place in the app where that is true - everything else here is live. A clip that is still
    // recording is the exception to its own rule: it will look different in ten seconds, and it
    // has no settled trigger position to render from yet.
    http.Response.Headers.CacheControl = clip.Recording
        ? "private, max-age=10"
        : "private, max-age=86400";

    return Results.File(jpeg, "image/jpeg");
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// The clip itself, range-served so the browser can seek without fetching the whole file.
app.MapGet("/api/clips/video", (string id) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (ClipIndex.Find(config, id) is not { } clip) return Results.NotFound();

    // enableRangeProcessing is what makes seeking work at all: without it the browser has to
    // pull a 50 MB clip from the start to show a frame in the middle.
    return Results.File(clip.Path, "video/mp4", enableRangeProcessing: true);
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

// ------------------------------------------------------- the continuous timeline
//
// The clip archive answers "show me what triggered something". This answers the harder question,
// which is the one the continuous tier exists for: "show me 14:20 to 14:40 on that camera, whether
// or not anything decided it was worth recording". Everything here is per camera and per day,
// because that is exactly one directory on disk.

/// Which days this camera has continuous footage for, so the page never offers an empty day.
/// Which days this camera has footage for, and what kind.
///
/// Replaced /api/continuous/days, which knew only about the substream tier - so a day with motion
/// clips and no continuous segments was invisible in the day picker and its clips unreachable from
/// the review page, even though the archive listed them. Footage that exists and cannot be found
/// is the one thing this page exists to prevent.
app.MapGet("/api/footage/days", (string camera) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(camera) is not { } cam) return Results.NotFound(new { errors = new[] { $"No camera '{camera}'." } });

    var days = FootageCalendar.For(config, cam.Id);

    return Results.Ok(new
    {
        camera = cam.Id,
        days = days.Select(d => new
        {
            day = d.Day.ToString("yyyy-MM-dd"),
            d.Clips,
            d.Segments,
            gb = Math.Round(d.Bytes / 1e9, 2),
            d.ClipsOnly,
            d.ContinuousOnly
        })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// One camera, one day: the segments, and the clips of the same day as markers on the same scale.
app.MapGet("/api/continuous", (string camera, string date) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(camera) is not { } cam) return Results.NotFound(new { errors = new[] { $"No camera '{camera}'." } });

    if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var day))
        return Results.BadRequest(new { errors = new[] { "date must be yyyy-MM-dd." } });

    var segments = ContinuousIndex.Query(config, cam.Id, day);

    // The clips of the same day belong on the same timeline. A reviewer scrubbing the safety net
    // is trying to find out whether anything happened, and the moments the recorder already
    // decided something did are the first places worth looking.
    var clips = ClipIndex.Query(config, cam.Id, day, day, limit: 2000);

    return Results.Ok(new
    {
        camera = new { cam.Id, cam.Name },
        date = day.ToString("yyyy-MM-dd"),
        view = cam.View?.Summary,

        // The frame rate each tier was pinned at. The reviewer's client needs it to ask for
        // frames at the rate the camera actually recorded: asking for more renders duplicates,
        // asking for fewer silently skips past the frame someone is looking for.
        substream = cam.View is null ? null : new { cam.View.Codec, cam.View.Fps, cam.View.Width, cam.View.Height },
        mainstream = cam.Record is null ? null : new { cam.Record.Codec, cam.Record.Fps, cam.Record.Width, cam.Record.Height },
        segments = segments.Select(s => new { s.Id, s.Started, s.Seconds, s.Bytes }),
        clips = clips.Select(c => new
        {
            c.Id, c.Started, c.Seconds, c.TriggerAt, c.Trigger, c.Subject, c.Codec, indexed = c.FromSidecar, c.Recording
        })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// A segment, range-served, exactly as a clip is: seeking inside it must not refetch it.
app.MapGet("/api/continuous/video", (string id) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (ContinuousIndex.Find(config, id) is not { } segment) return Results.NotFound();

    return Results.File(segment.Path, "video/mp4", enableRangeProcessing: true);
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// A run of frames as JPEG, for the footage this browser cannot decode. See FrameServer for why
/// this is a run rather than a frame, and why it does not contradict the no-transcode rule.
app.MapGet("/api/frames", async (
    string id, double t, OpenTrueView.Web.FrameServer frames, HttpContext http, CancellationToken ct,
    int n = 8, double fps = 6, int w = 640) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (OpenTrueView.Web.FrameServer.Resolve(config, id) is not { } path) return Results.NotFound();

    // Bounded because these are process launches. The ceiling on a run is what stops one request
    // occupying a core for a minute; the floor on fps stops a run covering half an hour of
    // footage in eight frames and looking like a stall.
    var run = await frames.RunAsync(
        path,
        Math.Max(0, t),
        Math.Clamp(n, 1, 48),
        Math.Clamp(fps, 0.5, 30),
        Math.Clamp(w, 160, 1920),
        ct);

    if (run is null) return Results.NoContent();

    // The client needs to know what it is looking at to put a clock on each frame, and it cannot
    // read that out of a JPEG.
    http.Response.Headers["X-Frame-Start"] = t.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
    http.Response.Headers["X-Frame-Fps"] = fps.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

    // Footage never changes once written, so a run is cacheable exactly as a thumbnail is - which
    // is what makes scrubbing back over ground already covered free.
    http.Response.Headers.CacheControl = "private, max-age=3600";

    return Results.File(run, OpenTrueView.Web.FrameServer.ContentType);
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

// ---------------------------------------------------------------- reading

/// <summary>
/// Everything the pages need to know about the fleet - and it answers differently depending on
/// who is asking.
///
/// <para>The awkwardness is real and worth stating: the live wall cannot draw a tile without the
/// camera list, and the camera list is also the part of this response that has kept the app on
/// loopback. So the inventory a viewer needs to see a picture - id, name, and what the stream is -
/// is separated from everything that describes how the site is run: where footage is written, the
/// retention policy, the tuning, the validation problems, and how each camera's password is held.
/// A viewer gets the first. An operator runs the place day to day and gets both, read-only; only
/// an admin can write any of it, which is enforced on the writing endpoints and not here.</para>
///
/// <para>Note what is <i>never</i> in either version: a password. That was true before there were
/// accounts and is not a thing roles made safe.</para>
/// </summary>
app.MapGet("/api/settings", (HttpContext http) =>
{
    var privileged = OpenTrueView.Web.Auth.AtLeast(http.User, UserRole.Operator);

    if (ConfigDirectory.Current is not { } config)
        return Results.Ok(new { configured = false, path = privileged ? OpenTrueViewConfig.ResolvePath() : null });

    if (!privileged)
        return Results.Ok(new
        {
            configured = true,
            cameras = config.Cameras.Select(c => new
            {
                c.Id,
                c.Name,
                c.Host,
                c.Enabled,
                record = c.Record is null ? null : new { c.Record.Width, c.Record.Height, c.Record.Codec },
                view = c.View is null ? null : new { c.View.Width, c.View.Height, c.View.Codec },
                live = OpenTrueView.Web.LiveStreamHub.Supports(c),

                // Whether ?audio=true would be honoured on this camera. A viewer gets this
                // because it decides whether to draw a listen control at all, and a control that
                // silently does nothing is worse than no control - but it is only the site's
                // switch, never the camera's microphone, which is a question for the stream.
                listen = config.ListenEnabledFor(c),

                // And the same for the other direction. A viewer gets it too, even though
                // talking is an operator's job and the endpoint refuses a viewer at the upgrade:
                // the page hides the control by role separately, and sending the switch to
                // everybody keeps this payload a statement about the fleet rather than about who
                // happens to be asking.
                talk = config.TalkEnabledFor(c),

                // And movement, spelled EXACTLY as it is in the admin payload below. That is not
                // tidiness: the wall reads whichever payload the signed-in role gets, and a fact
                // spelled one way for a viewer and another for an admin is a control that appears
                // for an operator and vanishes for an administrator. It happened to `listen`, and
                // nothing shows it unless both roles are driven.
                ptz = config.PtzEnabledFor(c),

                // And how hard it moves, under the same name the admin payload uses. A viewer
                // cannot move anything, but the wall reads whichever payload the signed-in role
                // gets and a field present for one role and absent for the other is the fault
                // `listen` had - so it goes in both or in neither.
                ptzPower = config.PtzPowerFor(c)
            })
        });

    return Results.Ok(new
    {
        configured = true,
        path = OpenTrueViewConfig.ResolvePath(),
        storage = new
        {
            root = config.Storage.Root,
            retentionDays = config.Storage.RetentionDays,
            continuousRetentionDays = config.Storage.ContinuousRetentionDays,
            minFreeGb = config.Storage.MinFreeGb
        },
        defaults = config.Defaults,

        // What OpenTrueView does when nobody has said otherwise, so the page can offer to put it back
        // without keeping a second copy of the numbers. It would only be a matter of time before
        // that copy disagreed with the recorder's - which is exactly what had happened between
        // the two copies inside the recorder itself, on post-roll, until RecordingDefaults.
        //
        // The storage root is deliberately absent. There is no built-in answer to where a site's
        // footage lives, and offering to reset it would be offering to undo the move off C:.
        builtins = new
        {
            recording = RecordingDefaults.Block,
            motionThreshold = RecordingDefaults.MotionThreshold,
            motionMode = RecordingDefaults.MotionMode,
            recordAudio = RecordingDefaults.RecordAudio,

            // Beside the other per-camera-only built-ins rather than in `recording` above, which
            // is the SITE defaults block - and movement power has no site default, so putting it
            // there would seed every new config with a key nothing can set.
            //
            // The page needs it for one specific reason: the inherit option has to say what
            // inheriting would GIVE, and the per-camera ptzPower says what the camera currently
            // resolves to. On a pinned camera those differ, and reading the second would label the
            // inherit option with the pin - offering "inherit (7)" as the way off 7.
            ptzPower = RecordingDefaults.PtzPower,
            storage = new
            {
                retentionDays = StorageOptions.DefaultRetentionDays,
                continuousRetentionDays = StorageOptions.DefaultContinuousRetentionDays,
                minFreeGb = StorageOptions.DefaultMinFreeGb
            }
        },
        problems = config.Validate(),
        cameras = config.Cameras.Select(c => new
        {
            c.Id,
            c.Name,
            c.Host,
            c.Enabled,
            hasEvents = c.EventsUrl is not null,
            c.Mac,
            // Where a person goes to change the six things OpenTrueView cannot. Built from the host
            // and never from a stored URL - one camera here hands out URIs with a live credential.
            webUi = CameraWeb.UrlFor(c),
            record = c.Record is null ? null : new { c.Record.Width, c.Record.Height, c.Record.Codec, c.Record.Fps, gop = c.Record.GopSeconds },
            view = c.View is null ? null : new { c.View.Width, c.View.Height, c.View.Codec, c.View.Fps, gop = c.View.GopSeconds },
            continuous = config.ContinuousEnabledFor(c),

            // What this camera has *pinned*, as opposed to what it currently resolves to. Null is
            // "inherits the site default", and until 2026-08-21 the page could not express that:
            // the safety net was a plain checkbox, so saving any camera pinned it either way and
            // the site default silently stopped reaching it from then on.
            continuousSet = c.Tuning?.Continuous,
            recordAudio = config.AudioEnabledFor(c),
            listenAudio = config.ListenEnabledFor(c),
            talkAudio = config.TalkEnabledFor(c),
            ptzControl = config.PtzEnabledFor(c),

            // How hard a nudge pushes, 1 to 10. Spelled identically in the viewer payload above -
            // see the note there, and the one below about `listen`.
            ptzPower = config.PtzPowerFor(c),

            // And what is *pinned*, which is a different question - null is "follows the built-in".
            // The settings page needs both or its control cannot express inherit, and a control
            // that cannot express inherit pins whichever value it happened to be showing on every
            // save. That is precisely what the substream tick-box did to ten of these fourteen
            // cameras before it became a three-state select.
            ptzPowerSet = c.Tuning?.PtzPower,

            // The same two facts again under the names the VIEWER payload uses, and this is not
            // redundancy for its own sake. The wall reads whichever of these two payloads the
            // signed-in role happens to get, so a fact spelled one way for a viewer and another
            // for an admin is a control that appears for an operator and vanishes for an
            // administrator - which is what happened, and which nothing shows unless both roles
            // are driven. `listen` is also the name PHONE-APP-BRIEF.md pins as the wire contract
            // for an app built outside this repository, so it is the spelling that cannot move;
            // `listenAudio` is the settings page's, matching the key `config set` takes.
            listen = config.ListenEnabledFor(c),
            talk = config.TalkEnabledFor(c),
            ptz = config.PtzEnabledFor(c),

            // What the camera last said it offers, so the page can say "this would record
            // silence" rather than letting somebody tick a box on one of the three cameras here
            // that send no audio at all and wonder later why the clips have none.
            audioOffered = c.Audio,
            // Whether the wall should open a video tile for this camera or poll its snapshots.
            // Decided here because "can a browser decode this" is fleet knowledge, not page logic.
            live = OpenTrueView.Web.LiveStreamHub.Supports(c),
            motionMode = config.MotionModeFor(c),
            motionModeSet = c.Tuning?.MotionMode,
            motionThreshold = c.Tuning?.MotionThreshold,

            // As text, in the same form the CLI takes, so there is one spelling of a zone.
            motionIgnore = c.Tuning?.MotionIgnore is { Length: > 0 } z ? Mask.Format(z) : "",
            motionWatched = c.Tuning?.MotionIgnore is { Length: > 0 } z2
                ? Mask.Build(z2, 160, 90).WatchedFraction
                : 1.0,

            // Resolved, so it says off on a site with no detector however the camera is set - and
            // separately what the camera has pinned, so the page can show a mode that is stored
            // and not in force rather than quietly agreeing with itself.
            aiMode = config.AiModeFor(c),
            aiModeSet = c.Tuning?.AiMode,
            aiConfigured = config.Ai is { Configured: true },
            c.TriggerTopics,
            c.ObjectClasses,
            tuning = c.Tuning,
            // Never the password itself - only how it is held.
            password = c.Password.Describe()
        })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

/// The storage estimate and the measured usage, on their own endpoint.
///
/// This used to ride inside /api/settings, which the wall and the health page both fetch on
/// every load - so an operator or admin opening the wall paid a stat-walk over the whole
/// measured archive to draw fourteen tiles that show none of it. Only the settings page reads
/// these numbers, so only the settings page fetches them.
/// The menu bar's storage gauge. Viewer-visible for the same reason /api/recording is: whether
/// there will be anything to watch later is worth knowing at every role. Nothing in it says where
/// anything is beyond the footage folder's own name, which every role already sees on Clips.
app.MapGet("/api/storage/gauge", () =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    return OpenTrueView.Web.StorageGauge.Read(config) is { } gauge ? Results.Ok(gauge) : Results.NoContent();
}).RequireAuthorization(OpenTrueView.Web.Auth.Viewer);

app.MapGet("/api/storage/estimate", () =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    return Results.Ok(new { estimate = Estimate(config) });
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

/// One frame of a camera's substream, in the geometry pixel detection works in, to draw a
/// detection zone on. Admin, because it is part of changing how the site records.
///
/// Not the snapshot endpoint above: cameras here answer a substream snapshot request with their
/// main-stream picture, which on the 4:3 substreams is a different coordinate space entirely.
/// See ZoneFrame.
app.MapGet("/api/cameras/{id}/zoneframe", async (
    string id, OpenTrueView.Web.ZoneFrame frames, CancellationToken ct, bool force = false) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var cam = config.Find(id);
    if (cam is null) return Results.NotFound();

    var jpeg = await frames.GetAsync(cam, force, ct);

    // 503 rather than 404, for the same reason the snapshot path does it: the camera exists and
    // is expected back, and the page says "no picture" rather than "no camera".
    return jpeg is null
        ? Results.StatusCode(503)
        : Results.File(jpeg, "image/jpeg");
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Every drive on the host with its size and free space. Admin, because it describes the machine
/// rather than the footage, and because it is only ever used to choose a storage root.
app.MapGet("/api/volumes", () => Results.Ok(StorageTarget.Volumes()))
   .RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// The object tier: what is configured, which cameras use it, and what may legally be installed.
///
/// The model list is here rather than in the page because it is a licence rule, and a licence
/// rule written down twice is one that will eventually disagree with itself - the same argument
/// that put every built-in default in RecordingDefaults. `config ai --models` reads the same table.
app.MapGet("/api/ai", () =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var ai = config.Ai;

    return Results.Ok(new
    {
        configured = ai is { Configured: true },
        command = ai?.Command,
        arguments = ai?.Arguments,
        classes = ai?.Classes ?? [],
        confidence = ai?.Confidence ?? new AiOptions().Confidence,
        width = ai?.Width ?? new AiOptions().Width,
        height = ai?.Height ?? new AiOptions().Height,
        fps = ai?.Fps ?? new AiOptions().Fps,
        windowSeconds = ai?.WindowSeconds ?? new AiOptions().WindowSeconds,

        problems = config.AiProblems(),

        modes = OpenTrueViewConfig.AiMode.All,
        cameras = config.Cameras.Select(c => new { id = c.Id, name = c.Name, mode = config.AiModeFor(c) }),

        summary = AiModels.Summary,
        licence = AiModels.LicenceRule,
        runtime = new { name = AiModels.RuntimeName, licence = AiModels.RuntimeLicence, url = AiModels.RuntimeUrl },
        models = AiModels.All.Select(m => new { m.Name, m.Licence, m.Url, m.What, m.Permitted })
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/ai", (AiUpdate update, HttpContext http) =>
{
    AiOptions? was = null;
    AiOptions? now = null;

    return ConfigWriter.Update<IResult>(config =>
    {
    var before = config.Ai;

    // An empty command is how the page says "switch it off", and it clears the block rather than
    // storing a blank one. Per-camera modes are deliberately left alone: with no detector every
    // camera resolves to off anyway, and a site putting one back should not have to set them all
    // again.
    var ai = string.IsNullOrWhiteSpace(update.Command)
        ? null
        : new AiOptions
        {
            Command = update.Command!.Trim(),
            Arguments = string.IsNullOrWhiteSpace(update.Arguments) ? null : update.Arguments,
            Classes = update.Classes?.Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).ToArray() ?? [],
            Confidence = update.Confidence ?? new AiOptions().Confidence,
            Width = update.Width ?? new AiOptions().Width,
            Height = update.Height ?? new AiOptions().Height,
            Fps = update.Fps ?? new AiOptions().Fps,
            WindowSeconds = update.WindowSeconds ?? new AiOptions().WindowSeconds
        };

    var updated = config with { Ai = ai };

    // AiProblems rather than Validate, and refused here rather than merely reported: refusing a
    // save is free, and this is the moment somebody is looking at the field they got wrong.
    // Validate stays clear of all of it, because run exits 2 on anything Validate returns and an
    // optional classifier must never be the reason this site stops recording.
    var problems = updated.AiProblems();
    if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

    was = before;
    now = ai;

    // WHAT THIS SAVE DID TO THE RUNNING RECORDER, which this panel did not say until 2026-08-23
    // and which every other settings surface already said. `config ai` at a console has always
    // warned - it ends in NoteIfRecording, whose unclassified key falls through to "needs a
    // restart" - so the console said it and the browser did not. One fact, two surfaces, and only
    // one of them telling anybody: the same shape as `config set` not recording a retention change
    // while the settings page did, found the day before, and inverted.
    //
    // It is not a cosmetic gap. Every key in this block is captured when the run builds its plans
    // - SubjectWindow is constructed once from the config loaded at start-up - while the per-camera
    // aiMode beside it IS live. So one half of this feature reported "picked up without a restart"
    // and the other half silently needed one, which is the most misleading arrangement available.
    // The site changed its class list here twice and was told only "saved".
    //
    // No camera is named: this block is site-wide, and a null camera resolves the one conditional
    // key to the cautious answer anyway.
    return (updated, Results.Ok(new
    {
        saved = true,
        configured = ai is not null,
        recorder = OpenTrueView.Web.RecorderState.Notice(SettingChanges.BetweenAi(before, ai))
    }));
    },
    stored: () => SiteEvents.AiChanged(OpenTrueView.Web.Auth.ActorOf(http), was, now));
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// The dynamic-DNS arrangement, for the settings page. The password is never in the response -
/// only whether one is stored - the same one-way rule the camera cards follow.
app.MapGet("/api/ddns", () =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    var ddns = config.Ddns;

    return Results.Ok(new
    {
        configured = ddns is { Configured: true },
        hostname = ddns?.Hostname,
        username = ddns?.Username,
        updateUrl = ddns?.UpdateUrl,
        defaultUrl = DynamicDns.DynuUpdateUrl,
        passwordStored = ddns is { Configured: true }
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/ddns", (DdnsUpdate update, HttpContext http) =>
{
    var config = OpenTrueViewConfig.Load();
    var before = config.Ddns;

    DdnsOptions? ddns;

    if (string.IsNullOrWhiteSpace(update.Hostname))
    {
        // An empty hostname is the page saying "switch it off" - and off when it already was is
        // a save that moved nothing, which writes no audit entry and reports no restart.
        if (before is not { Configured: true })
            return Results.Ok(new { saved = true, configured = false, recorder = (object?)null });

        ddns = null;
    }
    else
    {
        // A blank password keeps the stored secret; a typed one is protected machine-scope,
        // because the process that presents it is the recorder, which starts at boot as SYSTEM.
        Secret? secret;

        if (string.IsNullOrWhiteSpace(update.Password))
        {
            if (before is not { Configured: true })
                return Results.BadRequest(new { errors = new[]
                    { "A new arrangement needs the update password - for Dynu, the IP Update Password." } });

            secret = before.Password;
        }
        else
        {
            secret = Secret.Protect(update.Password, machineScope: true);

            if (secret is null)
                return Results.BadRequest(new { errors = new[]
                    { "The password could not be stored encrypted on this platform. Set it up at " +
                      "the console instead, where the environment-variable route is available." } });
        }

        ddns = new DdnsOptions
        {
            Hostname = update.Hostname.Trim(),
            Username = update.Username?.Trim(),
            Password = secret,
            UpdateUrl = string.IsNullOrWhiteSpace(update.UpdateUrl) ? null : update.UpdateUrl.Trim(),
        };
    }

    (config with { Ddns = ddns }).Save();
    ConfigDirectory.Changed();

    SiteEvents.DdnsChanged(OpenTrueView.Web.Auth.ActorOf(http), before, ddns);

    // The recorder reads this block once, when the run starts - the whole block is restart-only,
    // and the panel says so per key the same way every other panel does.
    return Results.Ok(new
    {
        saved = true,
        configured = ddns is not null,
        recorder = OpenTrueView.Web.RecorderState.Notice(SettingChanges.BetweenDdns(before, ddns))
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Is the record right, right now - what DNS says the name points at against what a STUN server
/// says this site is. On a click and never on load: the STUN question is the only packet this
/// panel sends anywhere.
app.MapPost("/api/ddns/check", async (CancellationToken ct) =>
{
    if (ConfigDirectory.Current?.Ddns is not { Configured: true } ddns)
        return Results.BadRequest(new { errors = new[] { "No dynamic DNS is set up." } });

    var dnsSays = await DynamicDns.ResolveAsync(ddns.Hostname!, ct);
    var seen = await InternetExposure.DiscoverAsync(ct);

    return Results.Ok(new
    {
        hostname = ddns.Hostname,
        dnsSays,
        publicAddress = seen.Address,
        failure = seen.Failure,
        agree = dnsSays is not null && dnsSays == seen.Address
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// One real update with the stored credential, and the provider's own one-word answer - the
/// install check, a real attempt rather than an inspection, like everything else here.
app.MapPost("/api/ddns/try", async (CancellationToken ct) =>
{
    if (ConfigDirectory.Current?.Ddns is not { Configured: true } ddns)
        return Results.BadRequest(new { errors = new[] { "No dynamic DNS is set up." } });

    if (ddns.Password.Reveal() is not { } password)
        return Results.BadRequest(new { errors = new[]
            { "The stored password cannot be read by this process - re-enter it and save." } });

    var seen = await InternetExposure.DiscoverAsync(ct);

    if (seen.Address is null)
        return Results.BadRequest(new { errors = new[] { seen.Failure ?? "No public address." } });

    var result = await DynamicDns.SendAsync(ddns, seen.Address, password, ct);

    return Results.Ok(new
    {
        raw = result.Raw,
        meaning = result.Meaning,
        ok = result.Answer is DdnsAnswer.Updated or DdnsAnswer.Unchanged,
        publicAddress = seen.Address
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Pulls one live frame from a camera and puts it through the configured detector, returning the
/// picture and the boxes together.
///
/// This is the install check, and it is a real attempt rather than an inspection of a path - the
/// same rule StorageTarget follows by writing a file to validate a footage root. A model that
/// loads and recognises nothing is the quiet failure of this whole tier, and a picture with no
/// boxes on it is the only thing that catches it.
///
/// The picture comes back as a data URI in the same response as the boxes on purpose: they have
/// to be the same frame. Fetching them separately would eventually draw one frame's boxes over
/// another frame's picture, which is a lie of exactly the kind this tier exists to avoid.
app.MapPost("/api/ai/try/{id}", async (string id, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();

    if (config.Ai is not { Configured: true } ai)
        return Results.BadRequest(new { errors = new[] { "No detector is configured." } });

    var cam = config.Find(id);
    if (cam is null) return Results.NotFound();

    var grabbed = await SubstreamFrame.GrabAsync(cam, _ => { }, ct);

    if (grabbed is not { } frame)
        return Results.Ok(new { got = false, failure = $"Could not get a picture from {cam.Display}." });

    var jpeg = await SubstreamFrame.RenderAsync(
        frame.AnnexB, frame.Hevc, OpenTrueView.Web.ZoneFrame.Width, OpenTrueView.Web.ZoneFrame.Height, ct);

    if (jpeg is null)
        return Results.Ok(new { got = false, failure = $"Could not decode {cam.Display}'s frame." });

    var temp = Path.Combine(Path.GetTempPath(), $"opentrueview-ai-{cam.Id}-{Environment.ProcessId}.jpg");

    try
    {
        await File.WriteAllBytesAsync(temp, jpeg, ct);

        var result = await ObjectDetector.TryAsync(ai, temp, ct);

        return Results.Ok(new
        {
            got = true,
            picture = "data:image/jpeg;base64," + Convert.ToBase64String(jpeg),
            ready = result.Ready?.Describe(),
            result.Failure,
            said = result.Said,
            ms = Math.Round(result.Milliseconds),

            // Every detection, with whether this site's own filter would keep it - so the panel
            // can draw the ones that count differently from the ones that do not, which is what
            // makes a class-name mismatch visible instead of merely disappointing.
            detections = result.Detections.Select(d => new
            {
                d.Class, d.Confidence, d.X, d.Y, d.W, d.H,
                counts = d.Confidence >= ai.Confidence && ai.Wanted(d.Class)
            })
        });
    }
    finally
    {
        try { File.Delete(temp); } catch { }
    }
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// How this app is reachable, and what it would take to change that.
///
/// Reports rather than changes: where it listens is decided by --urls on the command line that
/// started it, so a running server cannot move itself, and a port field with a Save button would
/// either lie or restart the server out from under whoever pressed it. `preview` runs a proposed
/// binding through the same WebExposure rules that will decide when somebody actually tries it.
app.MapGet("/api/webserver", (OpenTrueView.Web.UserDirectory directory, string? preview = null) =>
{
    var facts = WebServerInfo.Describe(listenOn, directory.Current);

    return Results.Ok(new
    {
        listeningOn = facts.ListeningOn,
        apiOnly = apiOn,
        facts.Encrypted,
        facts.Exposed,
        facts.AdministratorExists,
        firewall = facts.FirewallState,
        firewallTool = facts.Firewall.Tool,
        insecureHttpAcknowledged = insecureHttp,
        addresses = facts.Addresses.Select(a => new { a.Address, a.Interface, a.Scope }),
        certificate = facts.Certificate is not { } c ? null : new
        {
            c.Subject,
            c.Names,
            c.NotAfter,
            c.Fingerprint,
            daysLeft = (int)c.Remaining.TotalDays,
            c.Expired,
            c.DueForRenewal
        },
        // The tool is passed through rather than detected again: Describe has already worked it
        // out, and the command must be in the same dialect as the state shown beside it. The
        // port is the exposed one where there is one - opening a hole for a loopback port is
        // advice for a port nothing outside can reach either way.
        firewallCommand = (facts.ForwardPort ?? WebServerInfo.PortOf(listenOn[0])) is { } port
            ? HostFirewall.AllowCommand(port, "tcp", tool: facts.Firewall.Tool, name: $"OpenTrueView web {port}")
            : null,
        preview = preview is { Length: > 0 }
            ? WebServerInfo.Preview(preview, directory.Current) is var (refusals, warnings)
                ? new { url = preview, refusals, warnings, wouldStart = refusals.Count == 0 }
                : null
            : null
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// What the internet sees this site as, and what a raw port forward would expose. Its own
/// endpoint rather than a field on /api/webserver, because this is the one check on that panel
/// that sends a packet anywhere - one STUN question, on a click, never on page load - and the
/// passive panel's claim that it asks nothing has to stay true of the passive panel. A forward
/// itself is only visible from outside the router, so the answer includes the one test that
/// settles it rather than pretending to know.
/// <summary>
/// Everything the Remote access tab needs to say what to forward at a router and how to test it:
/// every binding this process has and what it serves, this machine's addresses, the dynamic DNS
/// name, and who must give an authenticator code. Reports only - a running server cannot move
/// itself, so changing a binding is a command the page hands over, not a button.
/// </summary>
app.MapGet("/api/remote-access", (OpenTrueView.Web.UserDirectory directory) =>
{
    // Read once per request: what the firewall does to each binding, so the page shows a tick or
    // a button instead of a PowerShell command under every port whether or not it was done.
    var fw = OperatingSystem.IsWindows() ? FirewallRules.Read() : null;
    var lan = RemoteAccessLan();

    object Binding(string url, string kind)
    {
        var host = OpenTrueView.Probe.CameraPage.Parts(url)?.Host ?? "";
        var port = WebServerInfo.PortOf(url);
        var loopback = WebExposure.IsLoopback(url);
        var verdict = loopback || port is null || fw is not { } f ? null
            : FirewallRules.Judge(f.Rules, port.Value, host, f.CurrentProfiles, f.On, Environment.ProcessPath);
        return new
        {
            url,
            kind,
            port,
            scheme = url.Split("://")[0].ToLowerInvariant(),
            loopbackOnly = loopback,
            host,
            firewall = verdict is null ? null : new
            {
                verdict.Open, verdict.FromAnywhere, verdict.From, verdict.BlockedBy, verdict.Rules
            },
            // Only off Windows, where the page cannot act and still has to hand over a command.
            firewallCommand = OperatingSystem.IsWindows() || loopback || port is null ? null
                : HostFirewall.AllowCommand(port.Value, "tcp", "0.0.0.0/0", name: $"OpenTrueView {kind} {port}")
        };
    }

    return Results.Ok(new
    {
        bindings = siteOn.Select(u => Binding(u, "site"))
            .Concat(apiOn.Select(u => Binding(u, "api")))
            .Concat(cameraOn.Select(u => Binding(u, "camera")))
            .Concat(acmeOn.Select(u => Binding(u, "acme"))),
        addresses = WebServerInfo.Addresses().Where(a => !a.Loopback)
            .Select(a => new { a.Address, a.Interface, a.Scope }),
        ddns = ConfigDirectory.Current?.Ddns is { Configured: true } d ? d.Hostname : null,
        signInLevel = directory.Current.SignInPolicy.Level.ToString().ToLowerInvariant(),
        arguments = string.Join(' ', new[]
        {
            siteOn.Length > 0 ? $"--urls \"{string.Join(';', siteOn)}\"" : null,
            apiOn.Length > 0 ? $"--api-urls \"{string.Join(';', apiOn)}\"" : null,
            cameraOn.Length > 0 ? $"--camera-urls \"{string.Join(';', cameraOn)}\"" : null,
            acmeOn.Length > 0 ? $"--acme-http-urls \"{string.Join(';', acmeOn)}\"" : null
        }.Where(x => x is not null)),
        lan,
        firewallReadable = fw is not null,
        canChange = OperatingSystem.IsWindows(),
        // What "listen on the local network" would add for each kind, or null when it already does.
        addSite = lan is null ? null : WebSelfChange.AddressToAdd(siteOn, lan, 5443),
        addCamera = lan is null || cameraOn.Length == 0 ? null : WebSelfChange.AddressToAdd(cameraOn, lan, 5445)
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Lets one of this app's own ports in through Windows Firewall, from anywhere - the button
/// beside a port on the Remote access tab. Only a port this app is listening on, on the address it
/// listens on: the page cannot be used to open an arbitrary port on this machine.
app.MapPost("/api/remote-access/firewall", (HttpContext http, RemoteAccessFirewallRequest body) =>
{
    if (!OperatingSystem.IsWindows())
        return Results.BadRequest(new { errors = new[] { "Only Windows Firewall can be changed from here; the page shows the command for this firewall." } });

    var mine = siteOn.Select(u => (u, "site")).Concat(apiOn.Select(u => (u, "api"))).Concat(cameraOn.Select(u => (u, "camera")))
        .FirstOrDefault(b => string.Equals(b.u, body.Url, StringComparison.OrdinalIgnoreCase));
    if (mine.u is null || WebExposure.IsLoopback(mine.u) || WebServerInfo.PortOf(mine.u) is not { } port)
        return Results.BadRequest(new { errors = new[] { "That is not a port this web app listens on off this computer." } });

    var host = OpenTrueView.Probe.CameraPage.Parts(mine.u)?.Host ?? "";
    var label = FirewallRules.IsWildcard(host) ? "every address" : host;
    var (done, message) = FirewallRules.AllowInbound($"OpenTrueView {mine.Item2} {port} ({label})", port, host);
    if (!done) return Results.BadRequest(new { errors = new[] { message } });

    EventLog.Write(EventLog.FirewallChanged, OpenTrueView.Web.Auth.ActorOf(http), $"{port}",
        $"TCP {port} allowed in from anywhere to {label} - from the Remote access tab");
    return Results.Ok(new { message });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Makes the site, or the camera pages, also listen on this computer's local network address -
/// what a router forward points at - by rewriting the web app's start-up entry and restarting it.
/// The new bindings go through the same refusals as 'autostart --web --install', and nothing is
/// written unless they pass and the entry is the one this process was started from.
app.MapPost("/api/remote-access/listen", (HttpContext http, OpenTrueView.Web.UserDirectory directory, RemoteAccessListenRequest body) =>
{
    if (!OperatingSystem.IsWindows())
        return Results.BadRequest(new { errors = new[] { "Only a Windows start-up entry can be changed from here; the page shows the command." } });
    if (RemoteAccessLan() is not { } lan)
        return Results.BadRequest(new { errors = new[] { "This computer has no local network address to listen on." } });

    var camera = string.Equals(body.Kind, "camera", StringComparison.OrdinalIgnoreCase);
    var add = camera ? (cameraOn.Length == 0 ? null : WebSelfChange.AddressToAdd(cameraOn, lan, 5445))
                     : WebSelfChange.AddressToAdd(siteOn, lan, 5443);
    if (add is null) return Results.BadRequest(new { errors = new[] { $"It already listens on {lan}." } });

    var site = camera ? siteOn : siteOn.Append(add).ToArray();
    var cams = camera ? cameraOn.Append(add).ToArray() : cameraOn;
    var (arguments, refusals) = Autostart.WebArguments(site, apiOn, directory.Current, cams, acmeOn);
    if (refusals.Count > 0) return Results.BadRequest(new { errors = refusals });

    var entry = Autostart.Report(Autostart.Role.Web);
    var folder = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath()) ?? ".";
    if (!entry.Installed || entry.Command is not { } command || !command.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new { errors = new[] { "This web app was not started by its start-up entry, so changing that entry would not change this app. Use the console command shown below instead." } });

    var (installed, message) = Autostart.Install(!entry.AtBoot, Autostart.Role.Web.WithArguments(arguments));
    if (!installed) return Results.BadRequest(new { errors = new[] { message } });

    EventLog.Write(EventLog.AutostartChanged, OpenTrueView.Web.Auth.ActorOf(http), "web",
        $"now also listens on {add} - from the Remote access tab");

    var (restarting, restartMessage) = WebSelfChange.ScheduleRestart(Autostart.Report(Autostart.Role.Web), folder);
    return Results.Ok(new { added = add, restarting, message = restartMessage });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// The one check that sends anything anywhere: asks a STUN server what this site looks like from
/// outside, and DNS what the dynamic name points at. On a click, never on page load.
app.MapPost("/api/remote-access/check", async (CancellationToken ct) =>
{
    var seen = await InternetExposure.DiscoverAsync(ct);
    var host = ConfigDirectory.Current?.Ddns is { Configured: true } d ? d.Hostname : null;
    var dnsSays = host is null ? null : await DynamicDns.ResolveAsync(host, ct);
    return Results.Ok(new
    {
        publicAddress = seen.Address,
        failure = seen.Failure,
        hostname = host,
        dnsSays,
        agree = host is not null && dnsSays is not null && dnsSays == seen.Address,
        // Carrier-grade NAT hands the router an address from 100.64.0.0/10. Seen here only if
        // STUN reports one - more often the symptom is a forward that never answers.
        carrierNat = seen.Address is { } a && System.Net.IPAddress.TryParse(a, out var ip) &&
                     ip.GetAddressBytes() is [100, var b, ..] && b is >= 64 and < 128
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapGet("/api/webserver/internet", async (OpenTrueView.Web.UserDirectory directory, CancellationToken ct) =>
{
    var seen = await InternetExposure.DiscoverAsync(ct);
    var facts = WebServerInfo.Describe(listenOn, directory.Current);

    // The port a forward would target, not the first binding's - see WebServerFacts.ForwardPort
    // for the measured reason those stopped being the same thing. And whether that port is one
    // of the API-only ones, which changes both what it exposes and how it is tested.
    var forwardPort = facts.ForwardPort;

    var report = InternetExposure.Describe(
        facts.Exposed, facts.Encrypted, forwardPort ?? WebServerInfo.PortOf(listenOn[0]), seen,
        apiOnly: forwardPort is { } fp && apiPorts.Contains(fp));

    return Results.Ok(new
    {
        publicAddress = report.Public.Address,
        seenBy = report.Public.Server,
        failure = report.Public.Failure,
        exposed = report.Exposed,
        canBeSaidFromHere = report.CanBeSaidFromHere,
        testUrl = report.TestUrl,
        standing = report.Standing,
        gaps = report.Gaps,
        advice = report.Advice
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// What the pairing panel needs before anybody presses anything: the address to prefill, the
/// certificate the QR would pin, and whether this app is actually serving HTTPS. Reading only -
/// the certificate is read off the store and never made or renewed here, because a pairing
/// panel that changed the fingerprint underneath a phone that had already pinned it would be
/// this project's oldest certificate fault arriving through its newest surface.
app.MapGet("/api/pair", (OpenTrueView.Web.UserDirectory directory) =>
{
    var facts = WebServerInfo.Describe(listenOn, directory.Current);
    var hostname = ConfigDirectory.Current?.Ddns?.Hostname;

    return Results.Ok(new
    {
        // The DDNS name by preference - a bare address stops finding home the day the
        // provider moves it, which is the whole reason that feature exists.
        hostname,
        suggestedPort = listenOn.Where(u => u.StartsWith("https", StringComparison.OrdinalIgnoreCase))
                            .Select(WebServerInfo.PortOf).FirstOrDefault() ?? 5443,
        servingHttps = facts.Encrypted == true,
        certificate = facts.Certificate is not { } c ? null : new
        {
            c.Fingerprint,
            c.NotAfter,
            daysLeft = (int)c.Remaining.TotalDays,
            c.DueForRenewal
        }
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// One scan instead of three transcriptions: issues a token through the same path as
/// /api/tokens - same refusals, same log entry - and returns it inside a QR carrying the
/// address and the certificate fingerprint, which is what the phone pins. The address and the
/// certificate are checked *before* the token is spent, so a refused pairing leaves nothing
/// behind to revoke.
app.MapPost("/api/pair", (
    OpenTrueView.Web.PairRequest write, HttpContext http, OpenTrueView.Web.UserDirectory directory) =>
{
    var problems = Pairing.Problems(write.Host, write.Port);
    if (problems.Count > 0) return Results.BadRequest(new { errors = problems });

    // The certificate the QR pins is the stored one - what this site serves over HTTPS. No
    // certificate yet means pairing has nothing safe to promise a phone, so it is a refusal
    // with the remedy rather than a QR missing its fingerprint.
    if (OpenTrueView.Probe.WebCertificate.Load() is not { } cert)
        return Results.BadRequest(new
        {
            errors = new[]
            {
                "This site has no web certificate yet, and the certificate fingerprint is what " +
                "the phone pins - without it, nothing vouches for the connection. One is made " +
                "the first time this app serves HTTPS, or at the console with: " +
                $"{OpenTrueView.Probe.Executable.Probe} cert --new"
            }
        });

    string fingerprint;
    using (cert) fingerprint = OpenTrueView.Probe.WebCertificate.Fingerprint(cert);

    var issued = OpenTrueView.Web.Sessions.IssueToken(directory, write.Account, write.Label, write.Role, http);
    if (issued.Failure is not null) return issued.Failure;
    var (_, secret, token, account) = issued;

    var payload = Pairing.PayloadFor(write.Host!, write.Port, fingerprint, secret!);

    return Results.Ok(new
    {
        svg = QrCode.Encode(payload).ToSvg(),
        payload,
        token = secret,
        fingerprint,
        write.Host,
        write.Port,
        account = account!.Name,
        label = token!.Label,
        role = token.Role.ToString().ToLowerInvariant(),
        note = OpenTrueView.Web.Sessions.CapNote(account, token.Role),
        shownOnce = "This code carries the token, which is shown exactly once. " +
                    "If it goes unscanned, revoke the token on the Accounts tab and pair again."
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// What this host is doing, and what OpenTrueView costs it. Admin for the same reason /api/volumes is:
/// it describes the machine rather than the footage, and it names every process and every
/// established connection on it.
app.MapGet("/api/machine", (OpenTrueView.Web.MachineMonitor monitor) =>
{
    var s = monitor.Latest();

    return Results.Ok(new
    {
        s.At,
        s.HostName,
        s.Os,
        s.Processors,
        uptimeSeconds = s.HostUptime.TotalSeconds,
        memory = new { s.Memory.TotalBytes, s.Memory.AvailableBytes, s.Memory.UsedBytes, s.Memory.UsedPercent },
        cpuPercent = s.CpuPercent,

        // The whole host, and OpenTrueView's share of it. Both here rather than computed in the page,
        // so the CLI and the panel cannot come to different answers about the same two numbers.
        hostCpuPercent = s.HostCpuPercent,
        openTrueViewShareOfHost = s.OpenTrueViewShareOfHost,

        // How many of those processes are in the table and not in the total. Sent even though it
        // is normally zero here - this app runs as SYSTEM on this site and can therefore price the
        // processes an ordinary console is refused - because "normally zero on this install" is
        // exactly the kind of assumption that made the console wrong for a day: a site running the
        // web app as an ordinary user sees precisely what the console saw.
        unpricedProcesses = s.UnpricedProcesses,
        processes = s.Processes.Select(p => new
        {
            p.Name,
            p.Pid,
            p.WorkingSetBytes,
            p.PrivateBytes,
            p.Handles,
            p.Threads,
            p.CpuPercent,
            p.Self,
            p.Cores,
            uptimeSeconds = p.Uptime?.TotalSeconds
        }),
        ffmpeg = new { count = s.FfmpegCount, cpuSeconds = s.FfmpegCpuSeconds },

        // How review decodes, and whether that was measured or is the default. It belongs beside
        // the ffmpeg count because ffmpeg is the only thing on this box that decodes anything, so
        // this is the one setting that changes what that count costs. Read from the pinned verdict
        // rather than measured here - measuring is thirty seconds of CPU against the archive and
        // is a console job, the same way `config tune --verify` is.
        decode = OpenTrueView.Probe.DecodeBench.Pinned() is { } verdict
            ? new
            {
                method = verdict.Use,
                measured = (DateTimeOffset?)verdict.At,
                against = $"{verdict.Codec} {verdict.Width}x{verdict.Height}, runs of {verdict.Frames}",
                saving = verdict.Saving,
                ms = verdict.Best?.Ms,
                softwareMs = verdict.Baseline?.Ms
            }
            : null,
        connections = new
        {
            s.Connections.Established,
            s.Connections.Other,
            byCamera = s.Connections.ByCamera.Select(c => new { c.Camera, c.Host, c.Rtsp, c.Http })
        },
        volumes = s.Volumes.Select(v => new
        {
            v.Name, v.Label, v.TotalBytes, v.FreeBytes, v.IsSystemDrive,
            footage = string.Equals(v.Name, s.FootageVolume, StringComparison.OrdinalIgnoreCase)
        }),
        s.Concerns,

        // An hour, sampled whether or not anybody was looking - which is the difference between
        // a monitor and a readout, and the only way the "nothing leaks" question has an answer.
        history = monitor.History(),
        intervalSeconds = OpenTrueView.Web.MachineMonitor.Interval.TotalSeconds
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

// Live feedback while the operator is still typing a path, so the page can say "that is the
// system drive" before Save rather than after.
app.MapGet("/api/storage/check", (string path) =>
{
    var config = ConfigDirectory.Current;
    return Results.Ok(StorageTarget.Check(path, config?.Storage.Root, config));
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

// ---------------------------------------------------------------- writing

app.MapPost("/api/storage", (StorageUpdate update, HttpContext http) =>
{
    // The two events are built inside and written outside, so a save that was refused cannot
    // leave an entry claiming this site's retention clock moved. That distinction matters more
    // here than anywhere else on this page: a retention change is invisible until a sweep acts on
    // it, and the footage that would date it is the footage it deleted.
    // The whole config either side, not just its Storage block: SiteEvents.StorageChanged is the
    // one writer both this page and `config set` go through, and it takes configs. Carrying the
    // narrower pair would mean a second copy of the wording here, which is exactly the drift
    // 867838c removed - the page's own copy had already lost the direction clause.
    OpenTrueViewConfig? was = null;
    OpenTrueViewConfig? now = null;

    return ConfigWriter.Update<IResult>(
        config =>
        {
            var check = StorageTarget.Check(update.Root, config.Storage.Root, config);

            if (!check.Usable)
                return (null, Results.BadRequest(new { errors = check.Errors }));

            var updated = config with
            {
                Storage = config.Storage with
                {
                    Root = check.Path,
                    RetentionDays = update.RetentionDays,
                    ContinuousRetentionDays = update.ContinuousRetentionDays,
                    MinFreeGb = update.MinFreeGb
                }
            };

            var problems = updated.Validate();
            if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

            // The checked path rather than what was typed: it is normalised, and it is what the
            // file now holds. An audit entry naming the raw input would eventually name something
            // that is not what retention is sweeping.
            was = config;
            now = updated;

            // The three clocks are live and the root is not, so what to say depends entirely on
            // which of them moved. This endpoint used to say nothing at all about the recorder,
            // which was wrong in both directions at once: silent about a root change that needs a
            // restart, and silent about clocks the running recorder will now adopt.
            return (updated, Results.Ok(new
            {
                saved = true,
                path = check.Path,
                warnings = check.Warnings,
                recorder = OpenTrueView.Web.RecorderState.Notice(
                    SettingChanges.Between(config.Storage, updated.Storage))
            }));
        },
        stored: () =>
            // One writer for both storage events, shared with `config set`. Two events and not
            // one: moving the root orphans footage at the old location - which retention then
            // stops expiring, silently - and that is never something to infer from a "saved" line.
            SiteEvents.StorageChanged(OpenTrueView.Web.Auth.ActorOf(http), was!, now!),
        // The setup wizard's storage step is the first write on a fresh install, so this is also
        // what creates the config - the same thing `config init` does on the console.
        orCreate: true);
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/defaults", (RecordingOverrides defaults) =>
    ConfigWriter.Update<IResult>(stored =>
    {
        var config = stored with { Defaults = defaults };

        var problems = config.Validate();
        if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

        // None of these is live yet - the clip timings are read when a clip opens and nothing
        // applies them mid-run - so this will say "restart" for now. It says it through the table
        // rather than in its own words, so the day post-roll becomes live this page changes with it.
        return (config, Results.Ok(new
        {
            saved = true,
            recorder = OpenTrueView.Web.RecorderState.Notice(
                SettingChanges.Between(stored.Defaults, defaults, "defaults."))
        }));
    }, orCreate: true)
).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

app.MapPost("/api/cameras/{id}", (string id, CameraUpdate update, HttpContext http) =>
{
    CameraConfig? was = null;
    CameraConfig? now = null;

    return ConfigWriter.Update<IResult>(config =>
    {
    var cam = config.Find(id);
    if (cam is null) return (null, Results.NotFound(new { errors = new[] { $"No camera '{id}'." } }));

    // Refused rather than clamped, matching 'config set' and the move endpoint. Every *read* of
    // this value clamps, because a config that will not load is worse than a fleet moving at 10;
    // every *write* refuses, because a number outside the scale is somebody who has misunderstood
    // it and saving the nearest legal value teaches them the scale is wider than it is.
    if (update.PtzPower is { } power &&
        (power < OpenTrueView.Probe.PtzPower.Lowest || power > OpenTrueView.Probe.PtzPower.Highest))
        return (null, Results.BadRequest(new
        {
            errors = new[]
            {
                $"Movement power is {OpenTrueView.Probe.PtzPower.Lowest} to " +
                $"{OpenTrueView.Probe.PtzPower.Highest} - " +
                $"{OpenTrueView.Probe.PtzPower.Lowest} is the gentlest nudge and " +
                $"{OpenTrueView.Probe.PtzPower.Highest} is full speed."
            }
        }));

    // Parsed before anything is changed, and a rectangle that will not parse refuses the whole
    // save. Saving the half that was understood would leave a camera watching a region somebody
    // believes it is ignoring, which is the one outcome this feature must never produce.
    MotionRegion[]? zone = null;

    if (update.MotionIgnore is not null)
    {
        var zoneProblems = new List<string>();
        var regions = Mask.Parse(update.MotionIgnore, zoneProblems);

        if (zoneProblems.Count > 0) return (null, Results.BadRequest(new { errors = zoneProblems }));

        if (regions.Count > 0 && Mask.Build(regions, 160, 90).WatchedPixels == 0)
            return (null, Results.BadRequest(new
            {
                errors = new[]
                {
                    $"That zone covers the whole picture, so {cam.Id} would never detect motion " +
                    "again. Set motion mode to 'off' if that is what you mean."
                }
            }));

        zone = regions.Count == 0 ? null : regions.ToArray();
    }

    // Refused here rather than left to AiProblems. A mode nothing recognises resolves to off, so
    // a stored typo reads on the page as filtering and does nothing - and refusing a save costs
    // nothing, while refusing to start the recorder over it would be the failure this whole tier
    // is shaped to avoid.
    if (!string.IsNullOrWhiteSpace(update.AiMode) && !OpenTrueViewConfig.AiMode.Known(update.AiMode))
        return (null, Results.BadRequest(new
        {
            errors = new[]
            {
                $"'{update.AiMode}' is not an object detector mode. It is one of " +
                $"{string.Join(", ", OpenTrueViewConfig.AiMode.All)}."
            }
        }));

    var tuning = (cam.Tuning ?? new RecordingOverrides()) with
    {
        PreRollSeconds = update.PreRollSeconds,
        PostRollSeconds = update.PostRollSeconds,
        MergeWindowSeconds = update.MergeWindowSeconds,
        MaxClipMinutes = update.MaxClipMinutes,
        Continuous = update.Continuous,
        SegmentMinutes = update.SegmentMinutes,

        // Absent is false rather than "inherit", unlike every other override here: audio takes
        // no site default, so there is nothing to inherit from and a null would silently mean
        // off anyway. Saying so explicitly keeps the stored file honest about what was chosen.
        //
        // All three read an absent field as off, which is only safe because this page is the one
        // caller and sends all three every time. A client that omitted one would switch it off -
        // which is exactly what the page itself did to RecordAudio until 2026-08-22, by rendering
        // the box and never sending it.
        RecordAudio = update.RecordAudio ?? false,
        ListenAudio = update.ListenAudio ?? false,
        TalkAudio = update.TalkAudio ?? false,

        // The same rule for the same reason - and the same standing hazard: this reads an absent
        // field as OFF, which is only safe while this page is the one caller and sends it every
        // time. A client that rendered the control and forgot to send it would switch movement off
        // on every unrelated save of that card, exactly as the page did to RecordAudio for months.
        PtzControl = update.PtzControl ?? false,

        // Absent means "unchanged", which is the opposite reading from the switch above and is the
        // right one for a number: there is no keep-what-is-stored value a boolean could carry, and
        // there is every reason for a client to save a card without an opinion about how hard the
        // camera should move. Out of range is refused before this point rather than clamped here.
        // Null is "follow the built-in", not "leave whatever is stored" - the same convention as
        // the four switches above, where an absent field means the no-override state. It has to be
        // one or the other and this way the page's inherit option can actually clear the pin;
        // an unchanged reading would leave a camera pinned for ever once anybody had touched it.
        //
        // Which carries the same standing hazard as those switches: a client that renders this
        // control and forgets to send it puts the camera back on the built-in every time it saves
        // the card. The dedicated ptz/power endpoint exists so a client with a slider and nothing
        // else - a phone - never has to post this record at all.
        PtzPower = update.PtzPower,

        // Empty means "inherit", which is not the same as any of the modes - and 'auto' is a
        // real choice rather than the absence of one, now that it audits the camera's detector.
        MotionMode = string.IsNullOrWhiteSpace(update.MotionMode) ? null : update.MotionMode,
        MotionThreshold = update.MotionThreshold,

        // Null in the request means the page did not send a zone at all, so keep the stored one.
        MotionIgnore = update.MotionIgnore is null ? cam.Tuning?.MotionIgnore : zone,

        // Stored only when it is something other than off, so a fleet that never uses the object
        // tier keeps a config with no trace of it in - and off written down is off inherited.
        AiMode = string.IsNullOrWhiteSpace(update.AiMode)
                 || update.AiMode.Equals(OpenTrueViewConfig.AiMode.Off, StringComparison.OrdinalIgnoreCase)
            ? null
            : update.AiMode.ToLowerInvariant()
    };

    var updated = cam with
    {
        Name = update.Name ?? cam.Name,
        Enabled = update.Enabled,
        Tuning = tuning.IsEmpty ? null : tuning,

        // Null rather than an empty array, so "no override" round-trips as an absent key instead
        // of an empty list that reads like "trigger on nothing".
        TriggerTopics = Clean(update.TriggerTopics),
        ObjectClasses = Clean(update.ObjectClasses)
    };

    var i = config.Cameras.FindIndex(c => c.Id == cam.Id);
    config.Cameras[i] = updated;

    var problems = config.Validate();
    if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

    was = cam;
    now = updated;

    // Saved is not the same as in force - and which of those two a save is depends on what it
    // moved, not on this page. A card posts fifteen fields at once, so the answer comes from
    // diffing what was stored against what is being stored and asking the one table about each
    // key: the threshold and the zone are picked up by the running recorder, the profile and the
    // audio track are not, and a rename is neither.
    //
    // It was a single boolean until now, true whenever any recorder was running, which meant this
    // page told somebody to restart for a detection zone that had already taken effect - the very
    // drift LiveTunable exists to prevent, on the one surface that had never read it.
    return (config, Results.Ok(new
    {
        saved = true,
        recorder = OpenTrueView.Web.RecorderState.Notice(SettingChanges.Between(cam, updated), cam.Id)
    }));
    },
    // A card posts fifteen fields and only one of them decides whether this camera is recorded at
    // all, so only that one is an event - and only when it moved, or every unrelated save of this
    // card would write a line claiming a decision nobody made. Same writer as both console
    // spellings, so the three cannot come to describe one change three ways.
    //
    // After the save rather than before it, which is what stops a refused write leaving an entry
    // saying a camera stopped being recorded when it did not.
    stored: () =>
    {
        if (was!.Enabled != now!.Enabled)
            SiteEvents.CameraInService(OpenTrueView.Web.Auth.ActorOf(http), now);
    });

    static string[]? Clean(string[]? values)
    {
        var kept = values?.Select(v => v.Trim()).Where(v => v.Length > 0).ToArray();
        return kept is { Length: > 0 } ? kept : null;
    }
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// <summary>
/// The event topics this camera advertises, each marked with what the built-in classifier makes
/// of it.
///
/// <para>Asking the camera is the point. A topic override exists for the case where a camera's
/// detector publishes under a name nothing recognises, and expecting an installer to type
/// <c>tns1:RuleEngine/CellMotionDetector/Motion</c> from memory is how a feature like that goes
/// unused. This is the list <c>probe</c> prints, with the classification <c>events</c> shows
/// live, offered as something to tick.</para>
/// </summary>
app.MapGet("/api/cameras/{id}/topics", async (string id, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    if (cam.EventsUrl is not { Length: > 0 })
        return Results.Ok(new
        {
            topics = Array.Empty<object>(),
            note = "This camera publishes no ONVIF event service, so nothing it says can trigger a clip."
        });

    var pass = cam.Password.Reveal(_ => { }) ?? "";

    try
    {
        // Resolved the same way every other caller does it, rather than by pointing the client
        // straight at the stored events URL: the device service is what knows where the event
        // service is today, and on this fleet that has moved before.
        var url = cam.DeviceServiceUrl ?? await OnvifDevice.ResolveDeviceUrlAsync(cam.Host, ct);
        var device = new OnvifDevice(url, cam.Username, pass);
        await device.ResolveServicesAsync(ct);

        var topics = await device.GetEventTopicsAsync(ct);

        return Results.Ok(new
        {
            // The topic name and the property list it advertises are separated here, and that is
            // not cosmetic: an override is matched against the topic of a live event with
            // Contains, so saving "RuleEngine/CellMotionDetector/Motion   [Rule, IsMotion]" as a
            // fragment would match nothing at all and silently stop the camera triggering
            // anything. The properties are worth showing and must never be part of the value.
            topics = topics.OrderBy(t => t).Select(t =>
            {
                var cut = t.IndexOf('[');
                var name = (cut > 0 ? t[..cut] : t).Trim();

                return new
                {
                    topic = name,
                    properties = cut > 0 ? t[cut..].Trim() : null,
                    trigger = EventTopics.IsRecordable(name),
                    selected = cam.TriggerTopics?.Any(f => name.Contains(f, StringComparison.OrdinalIgnoreCase)) ?? false
                };
            }),
            note = topics.Count == 0
                ? "This camera advertises no event topics at all."
                : null
        });
    }
    catch (Exception ex)
    {
        // Not a failure of the page, and not worth a red box. `.17` refuses this whenever its
        // event service is out of threads, and the field still works typed by hand.
        return Results.Ok(new
        {
            topics = Array.Empty<object>(),
            note = $"Could not read this camera's topics: {ex.Message.Trim()}"
        });
    }
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// <summary>
/// What this camera can actually do about sound: a microphone per tier, a speaker, a backchannel,
/// and whether the two together make it an intercom.
///
/// <para><b>It runs the same <see cref="CameraAudio.InspectAsync"/> the <c>audio</c> verb runs</b>,
/// so the console and this page cannot come to disagree about a camera - the rule that already
/// makes CameraHealth, CameraTuner and CameraProvision one implementation each.</para>
///
/// <para><b>On a click, and never on page load.</b> This opens an ONVIF connection and one
/// DESCRIBE per tier per camera; doing it for fourteen cards as the page renders would be a
/// burst of forty-odd calls against a fleet that is also recording the property, to answer a
/// question nobody had asked yet. The same restraint the machine page's "Ask" button follows.</para>
///
/// <para><b>Why the page needs it at all.</b> The stored <c>audio</c> string is written by
/// <c>config add</c> and <c>config rescan</c>, and it is <b>null</b> for any camera configured
/// before that field existed - thirteen of the fourteen here. Null is "never asked", and the card
/// rendered it as "this camera offers no audio track", which is a confident negative about ten
/// cameras that have a microphone. Absence is not an answer; this is how the page gets one.</para>
/// </summary>
app.MapGet("/api/cameras/{id}/audio", async (string id, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    var report = await CameraAudio.InspectAsync(config, cam, ct);

    return Results.Ok(new
    {
        // Per tier, because on this fleet they differ: cam-22 offers audio on its main stream and
        // none on its substream, so "has a microphone" is not a property of a camera. Which tier a
        // listener gets is whichever one they are watching.
        inbound = report.Inbound.Select(t => new
        {
            t.Tier, t.Codec, t.Rate, t.Channels, t.Understood, t.Summary
        }),

        // Two questions asked separately, and both have to be yes. An ONVIF audio output says the
        // camera has something to play a sound through; a backchannel says it will accept one over
        // the protocol we already speak. A camera can have either without the other - cam-23 is
        // exactly that today - and reporting the conjunction from one half is how a feature gets
        // built against hardware that cannot run it.
        speakers = report.Outputs.Count,
        report.OutputsUnknown,
        report.Backchannel,
        report.BackchannelDetail,
        backchannelFormats = report.BackchannelFormats.Select(f => f.Summary),

        canListen = report.CanListen,
        canTalk = report.CanTalk,

        // The conjunction, named, because it is a third answer rather than either half. cam-21 has
        // a speaker, a backchannel and no microphone at all: it can announce into a car park for
        // ever and can never answer anybody, so reporting it as talkable is true and reporting it
        // as a doorbell would not be.
        canIntercom = report.CanIntercom,

        // What the site has switched on, beside what the camera can do, so the two are read
        // together - a camera that can be talked through and is switched off is a different
        // sentence from one that cannot.
        report.Recording,
        report.Listening,
        report.Talking,

        problems = report.Problems
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// <summary>
/// What this camera says it can move, asked of the camera on a click and never on page load.
///
/// <para>Never on load, for the same reason the audio survey is not: answering costs an ONVIF
/// conversation and possibly a vendor-API login per camera, and doing that for fourteen cards as
/// the page renders would be forty-odd calls against a fleet that is also recording the property,
/// to answer a question nobody asked.</para>
///
/// <para>It goes through the same <see cref="OpenTrueView.Probe.CameraPtz.InspectAsync"/> the
/// <c>ptz</c> verb runs, so the console and the page cannot drift - the rule that already makes
/// CameraHealth, CameraTuner, CameraProvision and CameraAudio one implementation each.</para>
/// </summary>
/// <summary>
/// Open a camera's own web interface for this browser, on the camera-page port.
///
/// <para>Answers with the address to open rather than redirecting, so the wall can open it in a
/// new tab and say in words why when there is nowhere to send this browser - a binding on another
/// scheme or address would never receive the session, and an address that 401s for ever reads as
/// broken. Recorded in the event log: what is changed on the camera is invisible to OpenTrueView,
/// so this line is the only record somebody had its admin page open.</para>
/// </summary>
app.MapPost("/api/cameras/{id}/page", (string id, HttpContext http) =>
{
    var config = ConfigDirectory.Current;
    var cam = config?.Cameras.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.OrdinalIgnoreCase));
    if (cam is null) return Results.NotFound(new { errors = new[] { $"No camera '{id}'." } });

    var direct = CameraWeb.UrlFor(cam);
    if (direct is null)
        return Results.Conflict(new { errors = new[] { $"{cam.Id}'s host cannot be made into an address." } });

    if (http.User.Identity?.AuthenticationType != Auth.Scheme)
        return Results.Json(new { errors = new[] { "Camera pages are for a signed-in browser, not a token." } },
            statusCode: StatusCodes.Status403Forbidden);

    var url = CameraPage.UrlFor(cameraOn, http.Request.Scheme, http.Request.Host.Value ?? "",
        http.Connection.LocalIpAddress?.ToString());
    if (url is null)
        return Results.Json(new
        {
            direct,
            errors = new[]
            {
                cameraOn.Length == 0
                    ? "Camera pages are not served by this web app. Start it with --camera-urls " +
                      "(for example http://127.0.0.1:5088 beside the loopback site) to open them from here."
                    : $"Camera pages are not reachable the way you opened this site ({http.Request.Host}). " +
                      "Today they answer over Tailscale and on this computer. To open them from here too, an " +
                      "administrator can add them on Settings - Remote access, and forward that port at the router."
            }
        }, statusCode: StatusCodes.Status409Conflict);

    var name = Auth.NameOf(http.User) ?? "";
    CameraPageProxy.Open(http, cam.Id, name);
    EventLog.Write(EventLog.CameraPageOpened, Auth.ActorOf(http), cam.Id, $"{direct} through {url}");

    return Results.Ok(new { url, direct });
}).RequireAuthorization(Auth.Admin);

app.MapGet("/api/cameras/{id}/ptz", async (string id, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    var report = await OpenTrueView.Probe.CameraPtz.InspectAsync(config, cam, ct);

    return Results.Ok(new
    {
        // Which transport answered, and it is worth reporting rather than hiding behind a
        // boolean: on this fleet the four cameras that actually move answer on their own API and
        // list no ONVIF PTZ service at all, while a fixed dome advertises every ONVIF axis there
        // is. "How" is the difference between those two, and a page that showed only "yes" would
        // be hiding the one fact that explains the fleet.
        via = report.Via.ToString().ToLowerInvariant(),

        canMove = report.Addressable,
        report.PanTilts,
        report.Zooms,

        head = report.Native?.Describe,
        onvifService = report.OnvifService,

        presets = report.Presets.Select(p => new { p.Token, p.Name }),

        // The honest caveat, carried in the payload rather than left to the page to remember.
        // Neither protocol offers a way to ask whether a motor turns, so a client that renders
        // canMove as "this camera moves" is overstating what was measured.
        looksLikeAStub = report.LooksLikeAStub,

        // What the site has allowed, beside what the camera can do. Read together, because a
        // camera that can move and is switched off is a different sentence from one that cannot.
        report.Enabled,

        // And how hard it has been allowed to push, 1 to 10. Same field name as both /api/settings
        // payloads carry, deliberately: three spellings of one fact across three payloads is how a
        // control comes to appear on one surface and vanish on another.
        ptzPower = report.Power,
        powerRange = new { min = OpenTrueView.Probe.PtzPower.Lowest, max = OpenTrueView.Probe.PtzPower.Highest },

        problems = report.Problems
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// <summary>
/// Moves a camera. <b>The second endpoint in this app that acts on the property rather than
/// observing it</b>, after talkback, and operator work for the same reason: a viewer may watch
/// everything here, and this is the line between watching a place and changing it.
///
/// <para>One bounded nudge per request, never a start/stop pair. A hold-to-pan control is the
/// obvious shape and it is the wrong one across a network: it puts the stop in a second request,
/// so a dropped socket, a closed laptop or a phone going through a tunnel leaves a security camera
/// turning until it hits its limit - pointing somewhere nobody chose, with the recorder still
/// recording and every other signal on the site still green. A client that wants a smooth pan
/// sends several of these; each one stops itself, so the worst a lost client costs is the tail of
/// one nudge.</para>
/// </summary>
app.MapPost("/api/cameras/{id}/ptz/move", async (
    string id, PtzMove body, HttpContext http, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    if (!Enum.TryParse<OpenTrueView.Probe.PtzDirection>(body.Direction, ignoreCase: true, out var direction))
        return Results.BadRequest(new
        {
            errors = new[] { "Direction must be one of: left, right, up, down, in, out." }
        });

    // Refused rather than clamped, the same way 'config set' refuses it. A client sending 40 has
    // misunderstood the scale, and quietly moving at 10 would teach it the scale runs further than
    // it does - on a control that points a security camera somewhere else.
    if (body.Power is { } asked &&
        (asked < OpenTrueView.Probe.PtzPower.Lowest || asked > OpenTrueView.Probe.PtzPower.Highest))
        return Results.BadRequest(new
        {
            errors = new[]
            {
                $"power is {OpenTrueView.Probe.PtzPower.Lowest} to " +
                $"{OpenTrueView.Probe.PtzPower.Highest}. Leave it out to use this camera's own setting."
            }
        });

    // Asked before a single packet reaches the camera, and the refusal says which kind it is: a
    // client must not retry a camera that can never move, and must be free to retry one that is
    // merely busy because somebody else is driving it.
    if (OpenTrueView.Probe.CameraPtz.RefuseMove(config, cam, atAConsole: false) is { } refusal)
        return Results.Json(new { errors = new[] { refusal.Reason }, refusal.Fatal },
            statusCode: refusal.Fatal ? 409 : 429);

    try
    {
        var result = await OpenTrueView.Probe.CameraPtz.NudgeAsync(
            config, cam, direction, body.Speed, body.Power,
            TimeSpan.FromSeconds(body.Seconds ?? 0.4),
            OpenTrueView.Web.Auth.ActorOf(http), ct);

        return Results.Ok(new
        {
            moved = true,
            seconds = result.Took.TotalSeconds,

            // What actually went out, not what was asked for. Below a transport's measured floor
            // the speed is raised and the hold cut to match, and a client that asked for power 1
            // and drew a slider at 1 should be able to see that the camera was told 0.5 - which is
            // the difference between a compensation and a lie.
            power = result.Effort.Power,
            speed = result.Effort.Speed,
            held = result.Effort.Hold.TotalSeconds,
            adjusted = result.Effort.Adjusted,
            note = result.Effort.Describe
        });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        return Results.BadRequest(new { errors = new[] { ex.Message } });
    }
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

/// <summary>
/// How hard this camera's nudges push, 1 to 10 - read it, and set it.
///
/// <para><b>Its own endpoint because the settings page is not the only client any more.</b> The
/// power lives on the camera card with fourteen other fields, and a phone with a slider on the
/// movement screen has no business posting fifteen fields to change one - a client that renders a
/// control and forgets to send a neighbour switches that neighbour off, which is exactly what this
/// page did to <c>recordAudio</c> for months and to <c>ptzControl</c> for a day. One field in, one
/// field out, nothing else touched.</para>
///
/// <para><b>Operator rather than admin</b>, which is a deliberate departure from every other
/// camera setting, and the line is consent. <c>ptzControl</c> - whether this camera may be driven
/// at all - stays admin, because that is the decision that arms a motor. This one only says how
/// far a press moves a camera somebody has already been allowed to move, and refusing it to the
/// role that does the moving would mean an operator who finds a camera whipping across a car park
/// can drive it and cannot calm it down.</para>
///
/// <para>Deliberately not an event. Camera settings are not logged here - only whether a camera is
/// in service is - and this one is reconstructable from the config in a way "where is this camera
/// pointing" never is. What <i>is</i> logged is every move it governs, with the speed and hold
/// that actually went out.</para>
/// </summary>
app.MapGet("/api/cameras/{id}/ptz/power", (string id) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    return Results.Ok(new
    {
        // The same spelling the two /api/settings payloads and the ptz survey use. Four payloads
        // now carry this fact and all four spell it one way.
        ptzPower = config.PtzPowerFor(cam),

        // What is actually pinned, as opposed to what it resolves to - null is "follows the
        // built-in", which a slider cannot express and a client showing "5" would misreport as a
        // choice somebody made.
        pinned = cam.Tuning?.PtzPower,

        min = OpenTrueView.Probe.PtzPower.Lowest,
        max = OpenTrueView.Probe.PtzPower.Highest,
        builtIn = RecordingDefaults.PtzPower,

        // Whether this is worth showing at all. A power on a camera nothing can move is a control
        // that does nothing, and the client should not have to run the survey to find that out.
        enabled = config.PtzEnabledFor(cam)
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

app.MapPost("/api/cameras/{id}/ptz/power", (string id, PtzPowerUpdate body, HttpContext http) =>
    ConfigWriter.Update<IResult>(config =>
    {
        var cam = config.Find(id);
        if (cam is null) return (null, Results.NotFound(new { errors = new[] { $"No camera '{id}'." } }));

        // Null clears the override, so a client can put a camera back on the built-in rather than
        // pinning 5 and calling it the same thing. They are the same number today and different
        // futures the day the built-in moves.
        if (body.Power is { } power &&
            (power < OpenTrueView.Probe.PtzPower.Lowest || power > OpenTrueView.Probe.PtzPower.Highest))
            return (null, Results.BadRequest(new
            {
                errors = new[]
                {
                    $"Movement power is {OpenTrueView.Probe.PtzPower.Lowest} to " +
                    $"{OpenTrueView.Probe.PtzPower.Highest} - " +
                    $"{OpenTrueView.Probe.PtzPower.Lowest} is the gentlest nudge and " +
                    $"{OpenTrueView.Probe.PtzPower.Highest} is full speed. Send null to follow the built-in."
                }
            }));

        var tuning = cam.Tuning ?? new RecordingOverrides();
        var updated = cam with { Tuning = tuning with { PtzPower = body.Power } };

        // An override block that has been emptied goes back to null, so clearing the last pinned
        // field leaves an absent key rather than an empty object - the same rule the camera card's
        // save follows.
        updated = updated with { Tuning = updated.Tuning!.IsEmpty ? null : updated.Tuning };

        var i = config.Cameras.FindIndex(c => c.Id == cam.Id);
        config.Cameras[i] = updated;

        return (config, Results.Ok(new
        {
            saved = true,
            ptzPower = config.PtzPowerFor(updated),
            pinned = updated.Tuning?.PtzPower,

            // Nothing latches this, so there is nothing to restart and nothing to wait for. Said
            // rather than left out, because every other setting on this camera answers the
            // question and silence here would read as "unknown".
            inForce = "the next press"
        }));
    })).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

/// <summary>
/// Sends a camera back to one of its own saved positions.
///
/// <para>Here rather than left to the nudge endpoint because it is the only call that lands a
/// camera anywhere definite. Driving cam-32 for real settled it: an equal-and-opposite pair of
/// timed nudges came back 23.0 dB from where it started against a 34.6 dB still-scene floor, and
/// two preset recalls landed within 0.005 dB of each other. Anything that needs a camera to end up
/// somewhere in particular names a preset; a nudge is for looking around.</para>
///
/// <para>It needs no stop machinery, because a camera driving itself to a stored position stops
/// when it arrives - which is the whole reason this is the safe half of the feature.</para>
/// </summary>
app.MapPost("/api/cameras/{id}/ptz/preset", async (
    string id, PtzPresetRecall body, HttpContext http, CancellationToken ct) =>
{
    if (ConfigDirectory.Current is not { } config) return Results.NotFound();
    if (config.Find(id) is not { } cam) return Results.NotFound();

    if (string.IsNullOrWhiteSpace(body.Preset))
        return Results.BadRequest(new { errors = new[] { "Name a preset - its token or its name." } });

    if (OpenTrueView.Probe.CameraPtz.RefuseMove(config, cam, atAConsole: false) is { } refusal)
        return Results.Json(new { errors = new[] { refusal.Reason }, refusal.Fatal },
            statusCode: refusal.Fatal ? 409 : 429);

    try
    {
        await OpenTrueView.Probe.CameraPtz.GotoPresetAsync(
            config, cam, body.Preset, OpenTrueView.Web.Auth.ActorOf(http), ct);

        return Results.Ok(new { sent = true, body.Preset });
    }
    catch (Exception ex) when (ex is not OperationCanceledException)
    {
        return Results.BadRequest(new { errors = new[] { ex.Message } });
    }
}).RequireAuthorization(OpenTrueView.Web.Auth.Operator);

/// Re-enters a camera's password.
///
/// It goes straight into DPAPI and is never echoed back: everything this app reports about a
/// password is how it is held, never what it is. Loopback-only binding is doing real work here -
/// this endpoint accepts a credential in a request body, which is exactly the thing that should
/// not be reachable from the property network without authentication in front of it.
app.MapPost("/api/cameras/{id}/password", (string id, PasswordUpdate update, HttpContext http) =>
{
    var warnings = new List<string>();
    string? held = null;
    string? which = null;

    return ConfigWriter.Update<IResult>(
        config =>
        {
            var cam = config.Find(id);
            if (cam is null) return (null, Results.NotFound(new { errors = new[] { $"No camera '{id}'." } }));

            // An empty password is a real value on this fleet, not a missing one: the four
            // Reolinks genuinely have none, and Secret keeps that distinction so no caller has to
            // remember it.
            //
            // Null means the password could only have been written in the clear - no DPAPI, and
            // nothing in this request saying that was intended. It is refused rather than saved
            // with a warning attached, because a page that returns 200 with a warning has already
            // written the file.
            var secret = Secret.Protect(update.Password, update.MachineScope, warnings.Add);

            if (secret is null)
                return (null, Results.BadRequest(new { errors = warnings.ToArray() }));

            var i = config.Cameras.FindIndex(c => c.Id == cam.Id);
            config.Cameras[i] = cam with { Password = secret };

            var problems = config.Validate();
            if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

            held = secret.Describe();
            which = cam.Id;

            // A password is decrypted once, when the run builds its plans, so a new one is not in
            // force until the recorder is restarted - and this endpoint has never said so. It goes
            // in as a key the table does not know, which is exactly how an unclassified change
            // should be answered.
            return (config, Results.Ok(new
            {
                saved = true,
                held = secret.Describe(),
                warnings,
                recorder = OpenTrueView.Web.RecorderState.Notice(["password"], cam.Id)
            }));
        },
        // The camera and how the secret is held, never the secret. There is no field in a logged
        // event that could carry one, and this is the endpoint where that has to stay true.
        stored: () => EventLog.Write(
            EventLog.CameraPasswordSet, OpenTrueView.Web.Auth.ActorOf(http), which, held));
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Probes a host and adds it. One field an installer already knows - an IP - and everything else
/// discovered: which profile records, which feeds the wall, what the codec really is, whether the
/// keyframe interval will wreck pre-roll. Re-adding a configured camera refreshes it in place and
/// keeps its id, its name and anything tuned by hand.
app.MapPost("/api/cameras", async (CameraAdd add, HttpContext http, CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(add.Host))
        return Results.BadRequest(new { errors = new[] { "Give the camera's address." } });

    // The probe happens against a copy and OUTSIDE the lock, because it talks to the camera over
    // the network and can take seconds. Holding a cross-process lock across that would stall every
    // other writer on this site - including a console somebody is typing `config set` at - which
    // is the whole reason this path is not simply wrapped like the rest of the page.
    //
    // What lands is the camera it produced, spliced into a config re-read under the lock. So a
    // fleet that changed while the probe was running keeps its change rather than being rolled
    // back to whatever this request happened to read first.
    var config = OpenTrueViewConfig.Exists() ? OpenTrueViewConfig.Load() : new OpenTrueViewConfig();

    ProvisionResult result;

    try
    {
        result = await CameraProvision.AddAsync(
            config, add.Host.Trim(), add.Username ?? "admin", add.Password ?? "",
            name: string.IsNullOrWhiteSpace(add.Name) ? null : add.Name.Trim(),
            machineScope: add.MachineScope, ct: ct);
    }
    catch (Exception ex)
    {
        // Almost always a wrong login or a host that is not a camera, and the message from the
        // probe says which. Reported rather than thrown, because this is a form.
        //
        // Trimmed, because a host that answers ONVIF's path with a web page - the gateway does
        // exactly this - produces an error carrying several hundred characters of HTML. The
        // first line is the part that tells the operator anything.
        var why = ex.Message.Trim().ReplaceLineEndings(" ");
        if (why.Length > 200) why = why[..197] + "...";

        return Results.BadRequest(new { errors = new[] { why } });
    }

    if (result.Camera is not { } cam)
        return Results.BadRequest(new { errors = new[] { result.Failure ?? "this host is not a usable camera" } });

    var refreshed = false;

    return ConfigWriter.Update<IResult>(
        stored =>
        {
            // Replace-or-append, the same rule CameraProvision follows one layer down: re-adding
            // a configured camera refreshes it in place rather than duplicating the fleet. Asked
            // of the config as it is NOW rather than as the probe found it, so `Updated` describes
            // what this write actually did.
            var i = stored.Cameras.FindIndex(
                c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));

            refreshed = i >= 0;

            if (refreshed) stored.Cameras[i] = cam;
            else stored.Cameras.Add(cam);

            var problems = stored.Validate();
            if (problems.Count > 0) return (null, Results.BadRequest(new { errors = problems }));

            // A camera added while a recorder is running is not recorded until it is restarted,
            // and nothing here has ever said so - which is the same silence as the rest of this
            // page had, on the one change where it means a camera that looks configured and is
            // watching nothing. The id goes in as the key, because the table does not know it (so
            // it rounds to a restart) and because "cam-33 needs the recorder restarted" is what a
            // person wants to read.
            return (stored, Results.Ok(new
            {
                saved = true,
                Updated = refreshed,
                recorder = OpenTrueView.Web.RecorderState.Notice([cam.Id]),
                camera = new
                {
                    cam.Id,
                    cam.Name,
                    cam.Host,
                    record = cam.Record?.Summary,
                    view = cam.View?.Summary,
                    hasEvents = cam.EventsUrl is not null,
                    webUi = CameraWeb.UrlFor(cam),
                    password = cam.Password.Describe()
                },
                result.Notes
            }));
        },
        stored: () => SiteEvents.CameraAdded(OpenTrueView.Web.Auth.ActorOf(http), cam, refreshed),
        orCreate: true);
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// "Find cameras": every camera on this machine's subnets, asked every way this fleet answers to,
/// and which are already added. The same CameraFinder `find` runs, so the console and the page
/// cannot come to list the network differently.
///
/// One search at a time: two at once would put every broadcast on the camera network twice and
/// sweep the subnet twice for the same answer. A second caller waits for the first and gets a
/// fresh search of its own rather than the first one's result, which may be a minute old.
app.MapGet("/api/cameras/find", async (int? secs, CancellationToken ct) =>
{
    await OpenTrueView.Web.FindGate.Gate.WaitAsync(ct);
    try
    {
        var config = ConfigDirectory.Current;
        var listen = TimeSpan.FromSeconds(Math.Clamp(secs ?? 5, 2, 15));
        var found = await CameraFinder.FindAsync(config, listen, ct);

        return Results.Ok(new
        {
            subnets = CameraFinder.LocalSubnets().Select(l => l.Base + ".0/24"),
            cameras = found.Select(f => new
            {
                f.Address,
                mac = f.Mac,
                f.Vendor,
                f.Model,
                f.Name,
                f.Serial,
                f.Firmware,
                f.Activated,
                f.Dhcp,
                ports = f.OpenPorts,
                foundBy = f.FoundBy,
                configuredAs = f.ConfiguredAs,
                configuredName = f.ConfiguredName
            })
        });
    }
    catch (InvalidOperationException ex)
    {
        return Results.BadRequest(new { errors = new[] { ex.Message } });
    }
    finally { OpenTrueView.Web.FindGate.Gate.Release(); }
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// The order every surface shows the fleet in.
///
/// One list, moved rather than numbered - see OpenTrueViewConfig.Cameras for why there is no position
/// field. Takes the ids in the order wanted; anything left out keeps its relative place after
/// them, so a page that sends only the two rows it swapped is as valid as one that sends all
/// fourteen, and a stale page naming a camera somebody has just removed reorders the rest instead
/// of failing.
app.MapPost("/api/cameras/order", (CameraOrder order, HttpContext http) =>
{
    if (order.Ids is not { Length: > 0 })
        return Results.BadRequest(new { errors = new[] { "Give the camera ids in the order you want." } });

    // Read, reordered and written inside one lock, which is what makes the `order` this answers
    // with a fact about the file rather than about what this request computed. An arrow key held
    // down was measured producing two POSTs that landed together: the second answered 500 on the
    // sharing violation, and the pair that did NOT collide would have been worse - both writing,
    // the second winning whole, and the first move reported as saved and gone.
    var after = new List<string>();

    return ConfigWriter.Update<IResult>(
        config =>
        {
            var before = config.Cameras.Select(c => c.Id).ToList();
            var updated = config.Reorder(order.Ids);

            after = updated.Cameras.Select(c => c.Id).ToList();

            return before.SequenceEqual(after)
                ? (null, Results.Ok(new { saved = false, order = after }))
                : (updated, Results.Ok(new { saved = true, order = after }));
        },
        stored: () => SiteEvents.CamerasReordered(OpenTrueView.Web.Auth.ActorOf(http), after));
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Forgets a camera. Deliberately leaves its footage alone.
///
/// Retention already works this way - it will not touch a directory whose camera is not
/// configured - and the two must agree, or removing a camera would either orphan footage that
/// nothing will ever expire, or delete evidence as a side effect of tidying a list. Keeping it is
/// the safe half of that: someone has to delete it on purpose.
///
/// WHAT THIS DID NOT SAY, until 2026-08-23, is the other half of the same fact. A running recorder
/// goes on recording a camera that has been removed - the reload deliberately skips a plan whose
/// camera has gone, because adding and removing cameras needs a restart and half-applying that
/// would be the worst of both - so the tree keeps growing while retention has just stopped
/// sweeping it. Each half is a decision; together they compound, on a volume the drill says fills
/// on day 15. It also made the advice below wrong in a way nobody would predict: "delete the
/// folder by hand" cannot fully succeed while the recorder holds the clip it is writing open, so
/// it fails on exactly the newest file.
app.MapDelete("/api/cameras/{id}", (string id, HttpContext http) =>
{
    CameraConfig? gone = null;

    return ConfigWriter.Update<IResult>(
        config =>
        {
            var cam = config.Find(id);
            if (cam is null) return (null, Results.NotFound(new { errors = new[] { $"No camera '{id}'." } }));

            // Asked before the save, because the question is about the camera being removed and
            // the file is about to stop mentioning it.
            var still = OpenTrueView.Web.RecorderState.Removal(cam.Id);

            config.Cameras.RemoveAll(c => c.Id == cam.Id);

            gone = cam;

            var folder = Path.Combine(config.Storage.Root, cam.Id);
            var kept = Directory.Exists(folder);

            return (config, Results.Ok(new
            {
                removed = cam.Id,
                footageKept = kept,
                folder = kept ? folder : null,
                // The "delete it by hand" half is withheld while a recorder still has the camera
                // open, because there it is advice that cannot fully succeed - the recorder holds
                // the clip it is writing, so the delete fails on the newest file - and because the
                // sentence beside it says to restart first. Two instructions in tension is how
                // somebody follows the wrong one.
                note = kept
                    ? "Its footage is still on disk and retention will no longer expire it." +
                      (still is null ? " Delete the folder by hand when you mean to." : "")
                    : null,
                recorder = still
            }));
        },
        stored: () => SiteEvents.CameraRemoved(OpenTrueView.Web.Auth.ActorOf(http), gone!));
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

/// Writes frame rate, keyframe interval and bitrate to the camera itself.
///
/// These are camera settings, not recorder settings, and the no-transcode rule forces that:
/// without decoding there is no way to drop frames from an H.264 or H.265 stream. So there is
/// nothing for OpenTrueView to do with a frame-rate preference except pass it on - and then check.
///
/// A dry run unless `apply` is set, because it changes the fleet and not just our own file. With
/// `verify` it opens the stream afterwards and measures, which takes about twenty seconds and is
/// the only way to catch a camera that reports the new value and keeps sending the old one.
app.MapPost("/api/cameras/{id}/encoder", async (string id, EncoderUpdate update, HttpContext http, CancellationToken ct) =>
{
    var config = OpenTrueViewConfig.Load();
    var cam = config.Find(id);
    if (cam is null) return Results.NotFound(new { errors = new[] { $"No camera '{id}'." } });

    var request = new TuneRequest
    {
        Substream = update.Substream,
        Fps = update.Fps,
        Gop = update.GopAuto ? null : update.Gop,
        GopAuto = update.GopAuto,
        Bitrate = update.Bitrate,
        Apply = update.Apply,
        Verify = update.Verify
    };

    if (request.Empty)
        return Results.BadRequest(new { errors = new[] { "Nothing to change - set a frame rate, keyframe interval or bitrate." } });

    // Outside the lock, and for this endpoint that is not a nicety: `verify` opens the stream and
    // measures the real keyframe spacing, which takes about twenty seconds. Holding a
    // cross-process lock for twenty seconds would stall every other writer on the site.
    var report = await CameraTuner.ApplyAsync(config, cam, request, ct);

    // Saved only when something was written, and saved whatever the outcome: the config records
    // what the camera reports, so a refusal is worth persisting too.
    if (update.Apply && report.Outcome is not TuneOutcome.Skipped)
    {
        // What ApplyAsync changed is one camera's Record or View profile, so that is all that is
        // carried back into a config re-read under the lock. Writing the whole stale config would
        // undo anything else edited during those twenty seconds - a rename, a detection zone -
        // and it would report success while doing it.
        var tuned = config.Find(cam.Id);

        ConfigWriter.Update<bool>(
            stored =>
            {
                var i = stored.Cameras.FindIndex(
                    c => string.Equals(c.Id, cam.Id, StringComparison.OrdinalIgnoreCase));

                // Removed while the camera was being tuned. Nothing to write it back into, and
                // inventing the entry again would put back a camera somebody had just removed.
                if (i < 0 || tuned is null) return (null, false);

                stored.Cameras[i] = stored.Cameras[i] with
                {
                    Record = tuned.Record,
                    View = tuned.View
                };

                return (stored, true);
            },
            // Only a real write, never a dry run - the log is what was done to the fleet, and a
            // dry run is by definition not that.
            //
            // The note itself moved into SiteEvents when `config tune` gained one, and moving it
            // found that this line had been interpolating report.Plan - a List<string> - straight
            // into the text, so every entry it would have written read
            // "System.Collections.Generic.List`1[System.String]" where the change should be.
            // Latent rather than live, because this site has never used the encoder panel;
            // permanent in the audit trail if it had.
            stored: () => SiteEvents.CameraTuned(OpenTrueView.Web.Auth.ActorOf(http), report));
    }

    return Results.Ok(new
    {
        report.Camera,
        outcome = report.Outcome.ToString().ToLowerInvariant(),
        report.Before,
        report.After,
        report.Plan,
        report.Wire,
        report.Problem,
        report.Advice
    });
}).RequireAuthorization(OpenTrueView.Web.Auth.Admin);

// Checked here, after every endpoint is mapped, rather than trusted to a code review. See
// Auth.UndecidedEndpoints for the endpoint this caught the first time it ran.
if (OpenTrueView.Web.Auth.UndecidedEndpoints(((IEndpointRouteBuilder)app).DataSources)
    is { Count: > 0 } undecided)
{
    Console.Error.WriteLine("\nOpenTrueView.Web refuses to start: these API endpoints do not say who may call them.\n");
    foreach (var route in undecided) Console.Error.WriteLine($"  {route}");
    Console.Error.WriteLine("\nGive each one .RequireAuthorization(Auth.Viewer|Operator|Admin), or " +
                            ".AllowAnonymous() if it is genuinely public.\n");
    return 1;
}

// The same inversion for the one page that has to work before anybody has signed in. A stylesheet
// behind the gate is answered with a redirect to the sign-in page, which a browser discards
// without a word - so this fails at start-up rather than as an unstyled page nobody can explain.
if (OpenTrueView.Web.Auth.UnreachableLoginAssets(app.Environment.WebRootPath)
    is { Count: > 0 } unreachable)
{
    Console.Error.WriteLine("\nOpenTrueView.Web refuses to start: login.html needs these and the " +
                            "gate would not serve them to a caller who has not signed in.\n");
    foreach (var asset in unreachable) Console.Error.WriteLine($"  {asset}");
    Console.Error.WriteLine("\nA gated asset is a 302 to the sign-in page, and a browser handed " +
                            "HTML where it asked for CSS or\nJavaScript discards it without a word " +
                            "- so the result is a sign-in page with no palette,\nor one that " +
                            "ignores the theme somebody chose, and nothing in the console either " +
                            "way.\nAdd each one to Auth.IsPublic, with the reason, or stop " +
                            "login.html depending on it.\n");
    return 1;
}

// The moment somebody put this on the network is the entry nobody can reconstruct afterwards,
// and it is the one the whole exposure design turns on. Recorded whatever the binding, because
// "it has only ever run on loopback" is a claim a log should be able to support as well as
// refute.
EventLog.Write(EventLog.WebStarted, Actor.System, string.Join(", ", listenOn),
    WebExposure.PlainHttp(listenOn.Where(u => !WebExposure.IsLoopback(u))) is { Count: > 0 }
        ? "off loopback and NOT encrypted - --insecure-http was passed"
        : listenOn.Any(u => !WebExposure.IsLoopback(u))
            ? "reachable from the network, over TLS"
            : "loopback only");

app.Run();

// This computer's address on the local network, the one a router forward points at: the first
// private IPv4 address, never loopback or a Tailscale/CGNAT one.
static string? RemoteAccessLan() =>
    WebServerInfo.Addresses()
        .Where(a => !a.Loopback && System.Net.IPAddress.TryParse(a.Address, out var ip)
                    && ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
        .Select(a => a.Address)
        .FirstOrDefault(a => a.StartsWith("192.168.") || a.StartsWith("10.")
                             || (a.StartsWith("172.") && int.TryParse(a.Split('.')[1], out var b) && b is >= 16 and <= 31));


return 0;

// The port-80 listener answers Let's Encrypt and nothing else, so plain HTTP is its point - but it
// must not share a port with anything that is a site, and it must actually be plain HTTP.
static List<string> AcmeHttpRefusals(string[] acmeOn, string[] listenOn)
{
    var refusals = new List<string>();
    var taken = listenOn.Select(WebServerInfo.PortOf).Where(p => p is not null).ToList();
    foreach (var url in acmeOn)
    {
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            refusals.Add($"--acme-http-urls {url}: Let's Encrypt's check is fetched over plain http, on port 80.");
        else if (WebServerInfo.PortOf(url) is not { } port)
            refusals.Add($"--acme-http-urls {url}: the port cannot be read from it.");
        else if (taken.Contains(port))
            refusals.Add($"Port {port} is in --acme-http-urls and another binding. It answers only Let's Encrypt.");
    }
    return refusals;
}

static object Estimate(OpenTrueViewConfig config)
{
    var enabled = config.Cameras.Where(c => c.Enabled).ToList();

    var contMbps = enabled
        .Where(c => config.ContinuousEnabledFor(c) && c.View is not null)
        .Sum(c => Mbps(c.View));

    var clipMbps = enabled.Where(c => c.EventsUrl is not null).Sum(c => Mbps(c.Record));

    return new
    {
        continuousMbps = Math.Round(contMbps, 2),
        continuousGbPerDay = Math.Round(contMbps * 86400 / 8 / 1000, 1),
        continuousTb = Math.Round(contMbps * config.Storage.ContinuousRetentionDays * 86400 / 8 / 1e6, 2),
        clipMbps = Math.Round(clipMbps, 2),
        clipTb = Math.Round(clipMbps * config.Storage.RetentionDays * 86400 / 8 / 1e6, 2),
        freeGb = Retention.FreeBytes(config.Storage.Root) is { } f ? Math.Round(f / 1024.0 / 1024 / 1024, 1) : (double?)null,

        // What it has actually cost, beside what it might. The predicted pair brackets nothing:
        // the continuous floor is right and the clip ceiling assumes every camera triggers
        // without pause, which no site reaches. The first overnight run measured 194 GB/day
        // against a predicted 23.8 TB ceiling, and the fact that mattered - the configured policy
        // wants more than the disk has - was in neither number.
        measured = Measured(config)
    };

    static object? Measured(OpenTrueViewConfig config)
    {
        var use = StorageUsage.Measure(config);
        if (use.Days.Count == 0 || !use.Reliable) return null;

        var held = use.HeldAtPolicyGb(config.Storage.RetentionDays, config.Storage.ContinuousRetentionDays);
        var freeGb = use.FreeBytes / 1e9;
        var onDiskGb = use.TotalBytes / 1e9;

        return new
        {
            gbPerDay = Math.Round(use.GbPerDay, 1),
            clipGbPerDay = Math.Round(use.ClipGbPerDay, 1),
            continuousGbPerDay = Math.Round(use.ContinuousGbPerDay, 1),
            recordedHours = Math.Round(use.RecordedHours, 1),

            // Which clock the hours came from. The span-derived one reads high on a site that is
            // quiet overnight, and a page that quoted it without saying so is how this figure came
            // to be six times too large for two days with nobody noticing.
            measuredFrom = use.MeasuredFrom.ToString(),
            onDiskGb = Math.Round(onDiskGb, 1),
            heldAtPolicyTb = Math.Round(held / 1000, 2),

            // The two questions an admin is actually asking, answered from what happened rather
            // than from what was assumed.
            fits = held <= freeGb + onDiskGb,
            daysUntilFull = use.DaysUntilFull is { } d ? Math.Round(d, 1) : (double?)null,

            days = use.Days.Take(14).Select(d => new
            {
                day = d.Day.ToString("yyyy-MM-dd"),
                gb = Math.Round(d.Bytes / 1e9, 2),
                clipGb = Math.Round(d.ClipBytes / 1e9, 2),
                continuousGb = Math.Round(d.ContinuousBytes / 1e9, 2),
                d.Clips,
                d.Segments
            }),

            // Where it is going, which is never evenly and is the half a total cannot show. On
            // this fleet one camera is a quarter of the bill with fewer clips than average - and
            // no amount of lowering retention addresses that.
            cameras = use.Cameras.Select(c => new
            {
                c.Camera,
                gb = Math.Round(c.Bytes / 1e9, 2),
                clipGb = Math.Round(c.ClipBytes / 1e9, 2),
                continuousGb = Math.Round(c.ContinuousBytes / 1e9, 2),
                c.Clips,
                meanClipMb = Math.Round(c.MeanClipMb, 1),
                share = onDiskGb > 0 ? Math.Round(100 * c.Bytes / 1e9 / onDiskGb, 1) : 0
            })
        };
    }

    static double Mbps(ProfileRef? p)
    {
        if (p is null) return 0;
        if (p.Bitrate > 0) return p.Bitrate / 1000.0;
        if (p.Width <= 0 || p.Fps <= 0) return 0;
        var bpp = p.Codec?.Contains("265") == true ? 0.06 : 0.10;
        return (double)p.Width * p.Height * p.Fps * bpp / 1e6;
    }
}

record StorageUpdate(string Root, int RetentionDays, int ContinuousRetentionDays, int MinFreeGb);

record CameraUpdate(
    string? Name, bool Enabled,
    int? PreRollSeconds, int? PostRollSeconds, int? MergeWindowSeconds, int? MaxClipMinutes,
    bool? Continuous, int? SegmentMinutes, bool? RecordAudio,

    // The other two halves of sound, and deliberately three fields rather than one. They
    // are different exposures and a doorbell wants two of them and not the third - see
    // RecordingOverrides.ListenAudio.
    bool? ListenAudio, bool? TalkAudio,

    // And movement, the fourth switch on this record that acts on the property rather than
    // recording it. Off by default, per camera, no site default - see RecordingOverrides.PtzControl.
    bool? PtzControl,

    // How hard that movement pushes, 1 to 10, and null is "follow the built-in" - a real choice
    // rather than an omission, which is why the page's control is a select with an empty option
    // and not a number box. See where it is applied for what that costs a client that forgets to
    // send it, and for the one-field endpoint that exists so a phone never has to.
    int? PtzPower,

    string? MotionMode, double? MotionThreshold,

    // The same "x,y,w,h;x,y,w,h" text the CLI takes, parsed by the same Mask.Parse, so the page
    // and 'config set' cannot come to disagree about what a zone means. Null leaves the stored
    // zone alone; empty clears it.
    string? MotionIgnore,

    // off, observe or gate, and null or empty is off. The one setting on this record that can
    // stop a clip being recorded, which is why it has no site default to inherit from.
    string? AiMode,

    // Both live on the camera rather than in its tuning, because they describe what this camera
    // says rather than how we record it. Empty means "use the built-in classification", which is
    // right almost everywhere - see EventTopics.
    string[]? TriggerTopics, string[]? ObjectClasses);

/// <summary>
/// A camera's password, on its way in. It is never sent the other way - the settings payload
/// carries only how a password is held, never the value.
/// </summary>
record PasswordUpdate(string Password, bool MachineScope);

/// <summary>
/// One nudge. Seconds is a request rather than an instruction - it is clamped by
/// <see cref="OpenTrueView.Probe.CameraPtz.LongestNudge"/>, because a client asking for a long
/// move is asking for a camera that keeps turning if the client goes away.
/// </summary>
/// <summary>
/// One nudge. <paramref name="Power"/> is 1 to 10 and is the vocabulary every surface speaks;
/// omitting it uses the camera's own <c>ptzPower</c>, which is what a client should normally do,
/// so a site that softens a camera softens it for the wall and the phone at once.
///
/// <para><paramref name="Speed"/> is a raw 0-to-1 velocity sent verbatim, kept because it shipped
/// and because it is the instrument that measures where a motor stops responding. It wins over
/// <paramref name="Power"/> if a caller sends both - see CameraPtz.NudgeAsync, where that
/// precedence is written down once.</para>
/// </summary>
record PtzMove(string Direction, double? Speed, int? Power, double? Seconds);

/// <summary>A saved position, named by its token or by its name - both are accepted.</summary>
record PtzPresetRecall(string Preset);

/// <summary>
/// How hard this camera's nudges push, 1 to 10. <b>Null clears the override</b> and puts the
/// camera back on the built-in, which is a different thing from pinning the built-in's current
/// value - they agree today and would part company the day that value moves.
/// </summary>
record PtzPowerUpdate(int? Power);

record CameraAdd(string Host, string? Username, string? Password, string? Name, bool MachineScope);

/// The fleet in the order it should be shown. A partial list is a prefix - see the endpoint.
record CameraOrder(string[]? Ids);

/// <summary>
/// Where the outside classifier is and what to ask it. An empty <paramref name="Command"/> means
/// switch the whole tier off, which is what a site with no detector always is.
/// </summary>
record AiUpdate(
    string? Command, string? Arguments, string[]? Classes,
    double? Confidence, int? Width, int? Height, int? Fps, double? WindowSeconds);

record EncoderUpdate(
    bool Substream, int? Fps, int? Gop, bool GopAuto, int? Bitrate, bool Apply, bool Verify);

/// <summary>
/// The dynamic-DNS arrangement as the settings page posts it. An empty <paramref name="Hostname"/>
/// means switch it off; an empty <paramref name="Password"/> means keep the stored one, the same
/// one-way convention as a camera card's password field - the value is never sent to the browser,
/// so a blank field is "unchanged" and never "clear it".
/// </summary>
record DdnsUpdate(string? Hostname, string? Username, string? Password, string? UpdateUrl);

/// <summary>
/// Which of the two autostart entries to install. Defaults to false, i.e. at start-up, because
/// that is the one somebody asking for autostart means - a log-on entry is the compromise a
/// fleet reaches for when its camera passwords are bound to an account, not the plain answer.
/// </summary>
record AutostartRequest(bool AtLogon, string? Role);

record RemoteAccessFirewallRequest(string Url);

record RemoteAccessListenRequest(string Kind);

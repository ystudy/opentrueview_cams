using System.Net;
using System.Security.Claims;
using OpenTrueView.Probe;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace OpenTrueView.Web;

/// <summary>
/// Who is asking, and whether they may.
///
/// <para><b>This is the gate the loopback binding has been standing in for.</b> The app has been
/// bound to 127.0.0.1 since it was written, because it edits where footage is written, lists the
/// camera inventory, takes camera passwords and can release a legal hold. Authentication is what
/// lets any of that be reachable from the property network - so the binding and the accounts are
/// one decision, and <see cref="WebExposure"/> refuses to let them come apart.</para>
///
/// <para>Cookie authentication and PBKDF2 are both in the framework, so the zero-NuGet line
/// holds; see <see cref="Users"/> for the storage and hashing side.</para>
/// </summary>
public static class Auth
{
    public const string Scheme = CookieAuthenticationDefaults.AuthenticationScheme;

    /// <summary>The claim carrying <see cref="UserAccount.Stamp"/>, so a revoked session dies on its next request.</summary>
    public const string StampClaim = "opentrueview:stamp";

    public const string Viewer = "viewer";
    public const string Operator = "operator";
    public const string Admin = "admin";

    public static void AddOpenTrueViewAuth(this IServiceCollection services)
    {
        services.AddSingleton<UserDirectory>();
        services.AddSingleton<SignInThrottle>();

        services.AddAuthentication(Scheme)
            .AddCookie(Scheme, options =>
            {
                options.Cookie.Name = "opentrueview";
                options.Cookie.HttpOnly = true;

                // Strict rather than Lax: nothing here is ever legitimately reached by following
                // a link from another site, and a release-hold or delete-camera request that a
                // third-party page can cause the browser to make is exactly what that costs.
                options.Cookie.SameSite = SameSiteMode.Strict;

                // Not Always. On loopback there is no HTTPS and Always would mean the cookie is
                // set and never sent back - a sign-in that silently does nothing. WebExposure is what
                // insists on HTTPS for the case where that matters, which is being off loopback.
                options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;

                // Sliding, so a wall left open all day stays signed in and an abandoned session
                // does not. The wall polls constantly, which is what keeps it alive.
                options.ExpireTimeSpan = TimeSpan.FromHours(8);
                options.SlidingExpiration = true;

                options.LoginPath = "/login.html";
                options.LogoutPath = "/api/session/signout";
                options.AccessDeniedPath = "/login.html";

                options.Events.OnValidatePrincipal = ValidateAsync;

                // An API call must hear 401/403, not a redirect to a login page it will then
                // parse as JSON. The pages check for the status and redirect themselves.
                options.Events.OnRedirectToLogin = context => Status(context, StatusCodes.Status401Unauthorized);
                options.Events.OnRedirectToAccessDenied = context => Status(context, StatusCodes.Status403Forbidden);
            });

        services.AddAuthorizationBuilder()
            .AddPolicy(Viewer, p => p.RequireAuthenticatedUser())
            .AddPolicy(Operator, p => p.RequireAuthenticatedUser().RequireRole(Operator, Admin))
            .AddPolicy(Admin, p => p.RequireAuthenticatedUser().RequireRole(Admin));
    }

    private static Task Status(RedirectContext<CookieAuthenticationOptions> context, int code)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = code;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Runs on every authenticated request. The cookie is signed and cannot be forged, but it is
    /// still a claim about the past: it says what this account's role was when they signed in.
    /// Checking the stamp against the store turns "you were an admin eight hours ago" into "you
    /// are one now", which is the difference between revoking access and asking someone to please
    /// close their browser.
    /// </summary>
    private static Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var directory = context.HttpContext.RequestServices.GetRequiredService<UserDirectory>();

        var name = context.Principal?.Identity?.Name;
        var stamp = context.Principal?.FindFirst(StampClaim)?.Value;

        var account = name is null ? null : directory.Current.Find(name);

        var stillValid = account is { Disabled: false } &&
                         stamp is { Length: > 0 } &&
                         string.Equals(stamp, account.Stamp, StringComparison.Ordinal);

        if (!stillValid)
        {
            context.RejectPrincipal();
            return context.HttpContext.SignOutAsync(Scheme);
        }

        // The role travels in the cookie, but the store is the authority and it has just been
        // consulted - so the cookie's copy is only a cache. Rebuilding the principal when they
        // disagree is what makes a demotion take effect on the very next click without ending the
        // session, and it costs nothing, because the lookup happened either way.
        if (context.Principal!.IsInRole(account!.Role.ToString().ToLowerInvariant())) return Task.CompletedTask;

        context.ReplacePrincipal(PrincipalFor(account));
        context.ShouldRenew = true;
        return Task.CompletedTask;
    }

    /// <summary>The identity written into the cookie.</summary>
    public static ClaimsPrincipal PrincipalFor(UserAccount account)
    {
        var identity = new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, account.Name),
            new Claim(ClaimTypes.Role, account.Role.ToString().ToLowerInvariant()),
            new Claim(StampClaim, account.Stamp)
        ], Scheme, ClaimTypes.Name, ClaimTypes.Role);

        return new ClaimsPrincipal(identity);
    }

    /// <summary>
    /// Everything that is reachable without signing in. Short on purpose, and every entry is here
    /// for a stated reason rather than because a page happened to need it.
    ///
    /// <para><c>theme.css</c> is the palette, and it has to be here because <c>login.html</c> is:
    /// a gated stylesheet is answered with a 302 to the sign-in page, which a browser will not
    /// apply as CSS, so the sign-in page would render with no palette, no fonts and no layout and
    /// nothing anywhere would report an error. It gives away a dozen colours - strictly less than
    /// the page linking it already does.</para>
    /// </summary>
    private static bool IsPublic(PathString path) =>
        path.StartsWithSegments("/login.html") ||       // the sign-in page itself
        path.StartsWithSegments("/theme.css") ||        // ...which cannot be styled without it
        path.StartsWithSegments("/theme.js") ||         // ...or honour a chosen theme without this
        path.StartsWithSegments("/api/session") ||      // sign in, sign out, and "who am I"
        path.StartsWithSegments("/api/setup") ||        // first run, and only from this machine
        path.StartsWithSegments("/favicon.ico");

    /// <summary>
    /// Stands in front of the static files.
    ///
    /// <para>Endpoint authorization covers the API, but <c>UseStaticFiles</c> has no endpoint and
    /// no policy: without this, <c>/settings.html</c> is served to anybody who asks. The page
    /// would be empty because every call behind it is refused - but an empty settings page is a
    /// confusing way to be told to sign in, and the page's own shape is more than a stranger
    /// needs.</para>
    ///
    /// <para>It also enforces the one thing a role cannot express: an account whose password was
    /// chosen by somebody else gets no further than changing it.</para>
    /// </summary>
    public static void UseOpenTrueViewGate(this WebApplication app)
    {
        app.Use(async (context, next) =>
        {
            if (IsPublic(context.Request.Path))
            {
                await next();
                return;
            }

            var api = context.Request.Path.StartsWithSegments("/api");

            if (context.User.Identity?.IsAuthenticated != true)
            {
                if (api) context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                else context.Response.Redirect($"/login.html?next={Uri.EscapeDataString(context.Request.Path + context.Request.QueryString)}");
                return;
            }

            var directory = context.RequestServices.GetRequiredService<UserDirectory>();

            if (directory.Current.Find(context.User.Identity.Name ?? "") is { MustChangePassword: true })
            {
                if (api)
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    await context.Response.WriteAsJsonAsync(new
                    {
                        errors = new[] { "Choose your own password before using OpenTrueView." },
                        mustChangePassword = true
                    });
                }
                else
                {
                    context.Response.Redirect("/login.html?change=1");
                }

                return;
            }

            await next();
        });
    }

    public static UserRole RoleOf(ClaimsPrincipal? user) =>
        user?.IsInRole(Admin) == true ? UserRole.Admin
        : user?.IsInRole(Operator) == true ? UserRole.Operator
        : UserRole.Viewer;

    public static bool AtLeast(ClaimsPrincipal? user, UserRole role) =>
        user?.Identity?.IsAuthenticated == true && RoleOf(user) >= role;

    /// <summary>Who to record against a legal hold. See the hold endpoint.</summary>
    public static string? NameOf(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true ? user.Identity.Name : null;

    /// <summary>
    /// Who to write in the event log: the signed-in name, the role they held at the time, and the
    /// address they came from.
    ///
    /// <para>The address is the <b>connection's</b>, never <c>X-Forwarded-For</c> - the same rule
    /// <c>/api/setup</c> already follows, and for the same reason. That header is written by
    /// whoever is in front, and when nothing is in front it is written by the caller. An audit
    /// trail whose "from" column can be chosen by the person being audited is worse than one with
    /// no such column, because it will be believed.</para>
    /// </summary>
    public static Actor ActorOf(HttpContext http, string? nameIfAnonymous = null) => new(
        NameOf(http.User) ?? nameIfAnonymous ?? "anonymous",
        NameOf(http.User) is null ? null : RoleOf(http.User).ToString().ToLowerInvariant(),
        http.Connection.RemoteIpAddress?.ToString());

    // ------------------------------------------------------------------ start-up

    /// <summary>
    /// Refuses to start if any API endpoint was registered without saying who may call it.
    ///
    /// <para><b>Why this exists.</b> Attaching a policy per endpoint is an allowlist, and an
    /// allowlist is a thing you can forget to add to. It was forgotten immediately: the first pass
    /// over this file gave twenty-one endpoints a policy and missed <c>/api/volumes</c>, because
    /// that one is written on a single line and did not match the shape of the others. It listed
    /// every drive on the host, with free space, to anybody signed in at all - which nothing about
    /// reading the code would have told you, since the endpoint looked exactly as it always had.</para>
    ///
    /// <para>So the guarantee is inverted: instead of checking that the protected endpoints are
    /// protected, check that there is no endpoint which is neither. A new endpoint added a year
    /// from now either declares a policy or the app does not start, and the mistake is made at the
    /// moment somebody is looking rather than found later by someone else.</para>
    /// </summary>
    public static List<string> UndecidedEndpoints(IEnumerable<EndpointDataSource> sources)
    {
        var undecided = new List<string>();

        foreach (var endpoint in sources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            if (!endpoint.RoutePattern.RawText?.StartsWith("/api", StringComparison.OrdinalIgnoreCase) ?? true)
                continue;

            var metadata = endpoint.Metadata;

            var decided = metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAuthorizeData>() is not null ||
                          metadata.GetMetadata<Microsoft.AspNetCore.Authorization.IAllowAnonymous>() is not null;

            if (!decided) undecided.Add(endpoint.RoutePattern.RawText!);
        }

        return undecided.Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Every same-origin stylesheet and script the sign-in page links, which the gate refuses to
    /// serve to somebody who has not signed in - so the page that exists to let them sign in comes
    /// up unstyled and nothing anywhere reports an error.
    ///
    /// <para><b>Why this is a check and not a comment.</b> A gated stylesheet is not a 403, it is a
    /// <b>302 to the sign-in page</b>, and a browser handed HTML where it asked for CSS discards it
    /// silently - no console error, no failed request, just a page with no palette, no layout and
    /// the browser's default fonts. That is indistinguishable from a page somebody has not styled
    /// yet, and it is the first thing anyone sees of this system.</para>
    ///
    /// <para>It nearly happened the day <c>theme.css</c> was extracted: seven pages moved to a
    /// shared stylesheet and one of the seven was the sign-in page. So this inverts the guarantee
    /// the same way <see cref="UndecidedEndpoints"/> does - instead of remembering to add each new
    /// public asset to <c>IsPublic</c>, check that nothing login.html depends on is missing from
    /// it. Fonts and anything else off-origin are not our gate's business and are skipped.</para>
    /// </summary>
    /// <param name="webRoot">
    /// Nullable because <c>WebRootPath</c> is: a missing web root is its own refusal a few lines
    /// earlier in start-up - the one that stops this app binding a port and serving 404 for every
    /// page - so there is nothing for this check to say about it that has not already been said.
    /// </param>
    public static List<string> UnreachableLoginAssets(string? webRoot)
    {
        if (string.IsNullOrEmpty(webRoot)) return [];

        var login = Path.Combine(webRoot, "login.html");
        if (!File.Exists(login)) return [];

        var html = File.ReadAllText(login);
        var missing = new List<string>();

        // Deliberately a blunt scan for same-origin hrefs and srcs rather than an HTML parse: the
        // question is only "which absolute paths does this page pull", and a dependency this misses
        // is a dependency that was written in some way nobody else here writes one.
        foreach (System.Text.RegularExpressions.Match m in
                 System.Text.RegularExpressions.Regex.Matches(html, """(?:href|src)\s*=\s*"(/[^"]*)"?"""))
        {
            var path = m.Groups[1].Value;

            // Only the assets the browser must fetch to render the page. A link to another page is
            // a place to go, not something login.html needs in order to be legible.
            if (!path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) &&
                !path.EndsWith(".js", StringComparison.OrdinalIgnoreCase)) continue;

            if (!IsPublic(new PathString(path))) missing.Add(path);
        }

        return missing.Distinct().OrderBy(p => p, StringComparer.Ordinal).ToList();
    }
}

/// <summary>
/// The account store, read once and re-read when the file changes.
///
/// <para>Every authenticated request checks the signed-in account's stamp, and the wall makes a
/// great many requests, so this cannot be a file read each time. It also cannot be a snapshot
/// taken at start-up: <c>users disable</c> from the command line has to take effect without
/// restarting the app, which is the recovery path when an account is being abused right now.</para>
///
/// <para>So: cached, with the file's write time consulted at most once a second. Same shape as the
/// snapshot cache and the ONVIF lookup cache, and the same lesson applies as the one that took the
/// wall down - a failure to read is not cached as an answer.</para>
/// </summary>
public sealed class UserDirectory
{
    private readonly Lock _gate = new();
    private Users _users = new();
    private DateTime _stamp = DateTime.MinValue;
    private DateTime _checked = DateTime.MinValue;
    private string _path = "";

    public UserDirectory() => Reload();

    public Users Current
    {
        get
        {
            lock (_gate)
            {
                if (DateTime.UtcNow - _checked < TimeSpan.FromSeconds(1)) return _users;
                _checked = DateTime.UtcNow;

                var path = Users.ResolvePath();
                var written = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;

                if (path == _path && written == _stamp) return _users;
            }

            return Reload();
        }
    }

    /// <summary>Call after writing, so the next request does not have to wait out the memo.</summary>
    public Users Reload()
    {
        var path = Users.ResolvePath();

        Users loaded;
        try
        {
            loaded = Users.Load(path);
        }
        catch (Exception)
        {
            // A corrupt file must not read as "no accounts", which is the state that opens
            // first-run setup. Keep whatever was last known good and let the request fail closed.
            lock (_gate)
            {
                _checked = DateTime.UtcNow;
                return _users;
            }
        }

        lock (_gate)
        {
            _users = loaded;
            _path = path;
            _stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : DateTime.MinValue;
            _checked = DateTime.UtcNow;
            return _users;
        }
    }

    public void Save(Users users)
    {
        users.Save();
        Reload();
    }
}

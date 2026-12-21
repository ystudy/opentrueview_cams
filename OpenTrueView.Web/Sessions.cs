using System.Net;
using OpenTrueView.Probe;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;

namespace OpenTrueView.Web;

public sealed record SignInRequest(string Name, string Password);
public sealed record SetupRequest(string Name, string Password, string? Code = null);
public sealed record ChangePasswordRequest(string Current, string Password);
public sealed record UserWrite(string Name, string? Password, string? Role, bool? Disabled, bool? MustChange);
public sealed record TokenWrite(string Account, string Label, string? Role);
public sealed record PairRequest(string Account, string Label, string? Role, string Host, int Port);

/// <summary>
/// Signing in, signing out, and managing who may.
///
/// <para>Kept out of <c>Program.cs</c> for the same reason the snapshot path and the live path
/// are: it is one concern with its own rules, and one of those rules - the first-run flow - is
/// the only place in the app that deliberately answers an unauthenticated caller.</para>
/// </summary>
public static class Sessions
{
    public static void MapSessionEndpoints(this WebApplication app)
    {
        // ------------------------------------------------------------ who am I

        /// Answers for anonymous callers too, because the pages need to know whether to show a
        /// sign-in form, a first-run form, or the site.
        app.MapGet("/api/session", (HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;
            var account = Auth.NameOf(http.User) is { } name ? users.Find(name) : null;

            return Results.Ok(new
            {
                signedIn = account is not null,

                // The first-run form is only offered where it can actually be used - see Setup.
                // From another computer it needs the setup code, and only exists while one does.
                setupAvailable = !users.Configured && (IsLocal(http) || SetupCode.Read() is not null),
                setupNeedsCode = !users.Configured && !IsLocal(http),

                // Named so somebody who has two configs on this machine can tell which set of
                // logins they are looking at, the same way `config path` exists. Only to this
                // machine or a signed-in administrator: since first run can happen over the
                // network, an anonymous caller on the LAN is a real audience for this response.
                store = IsLocal(http) || (account is not null && Auth.AtLeast(http.User, UserRole.Admin))
                    ? Users.ResolvePath() : null,

                name = account?.Name,

                // The principal's role, not the account's. They are the same thing for a cookie -
                // the validate hook refreshes the claim from the store - and can differ for a
                // token, whose effective role is capped. A page or a client shown "admin" while
                // every admin call answers 403 has been lied to in the reassuring direction.
                role = account is null ? null : Auth.RoleOf(http.User).ToString().ToLowerInvariant(),
                mustChangePassword = account?.MustChangePassword ?? false,

                can = new
                {
                    hold = Auth.AtLeast(http.User, UserRole.Operator),
                    probeFleet = Auth.AtLeast(http.User, UserRole.Operator),
                    administer = Auth.AtLeast(http.User, UserRole.Admin)
                }
            });
        }).AllowAnonymous();

        // ------------------------------------------------------------ signing in

        app.MapPost("/api/session/signin", async (
            [FromBody] SignInRequest request, HttpContext http,
            UserDirectory directory, SignInThrottle throttle, AddressThrottle addresses) =>
        {
            // The connection's own address, never a forwarded header - a header is written by
            // whoever is in front, and when nothing is in front, by the caller.
            var remote = http.Connection.RemoteIpAddress;

            // An address over its limit is refused at the door: no hash is spent on it, and
            // deliberately no log entry either - the failures that filled its window were each
            // logged already, and a scanner hammering a shut door must not be able to roll the
            // bounded event log with one line per knock. Same wording as the account throttle,
            // because the response must not say which limit was met.
            if (addresses.Blocked(remote) is { } wait)
                return Results.Json(
                    new { error = new OpenTrueView.Probe.SignInResult(SignInOutcome.Throttled, RetryAfter: wait).Message },
                    statusCode: StatusCodes.Status429TooManyRequests);

            var users = directory.Current;
            var password = request.Password ?? "";
            var result = users.Verify(request.Name ?? "", password, throttle);

            if (!result.Succeeded)
            {
                // Every failure counts against the address as well as the account - spraying one
                // password across many names is exactly the attack the account throttle cannot
                // see. A success deliberately clears nothing here; see AddressThrottle.
                addresses.Failed(remote);

                // 429 for a throttled attempt so the page can say how long, 401 otherwise. The
                // *message* does not distinguish a bad name from a bad password - see SignInResult.
                var code = result.Outcome == SignInOutcome.Throttled
                    ? StatusCodes.Status429TooManyRequests
                    : StatusCodes.Status401Unauthorized;

                // The name as typed and the outcome, never the password.
                //
                // The outcome says whether the name existed, which the *response* deliberately
                // never does. That is safe here for one reason rather than by oversight: this log
                // is admin-only, and an administrator can already list every account. Nothing is
                // revealed that /api/users does not hand over anyway, and the distinction is
                // exactly what separates "somebody is guessing at usernames" from "somebody is
                // guessing at this person's password" - two different situations with two
                // different responses.
                EventLog.Write(EventLog.SignInRefused,
                    Auth.ActorOf(http, nameIfAnonymous: request.Name ?? "?"),
                    request.Name, result.Outcome.ToString().ToLowerInvariant());

                return Results.Json(new { error = result.Message }, statusCode: code);
            }

            var account = result.User!;

            // A password that checks out is not yet a session where this site or this account
            // asks for an authenticator code - see SecondStepSignIn. The page is handed a ticket
            // and asks for the code; the session is made when it arrives.
            if (SecondStepSignIn.Demand(http, users, account) is { } demand)
                return Results.Ok(demand);

            // Records the sign-in and re-hashes if the stored cost is below the current one; this
            // is the only moment the plaintext exists to re-hash from.
            directory.Save(users.SignedIn(account, password));
            account = directory.Current.Find(account.Name)!;

            await http.SignInAsync(Auth.Scheme, Auth.PrincipalFor(account),
                new AuthenticationProperties { IsPersistent = true });

            EventLog.Write(EventLog.SignedIn, Auth.ActorOf(http, account.Name), account.Name,
                account.MustChangePassword ? "must choose their own password before anything else" : null);

            return Results.Ok(new
            {
                name = account.Name,
                role = account.Role.ToString().ToLowerInvariant(),
                mustChangePassword = account.MustChangePassword
            });
        }).AllowAnonymous();

        app.MapPost("/api/session/signout", async (HttpContext http) =>
        {
            // Read before signing out, or the actor is already anonymous by the time it is
            // written down.
            var actor = Auth.ActorOf(http);

            await http.SignOutAsync(Auth.Scheme);

            if (actor.Role is not null) EventLog.Write(EventLog.SignedOut, actor, actor.Name);

            return Results.Ok(new { signedOut = true });
        }).AllowAnonymous();

        // ------------------------------------------------------------ first run

        /// <summary>
        /// Creates the very first administrator, and is the one endpoint that answers a caller who
        /// has not signed in. Two conditions, both required, both checked here rather than trusted
        /// from the page:
        ///
        /// <list type="bullet">
        /// <item>there are no accounts at all - so this can never be a way to add one later;</item>
        /// <item>the request came from this machine - so it is not a way in from the network.</item>
        /// </list>
        ///
        /// The second is what makes the first safe. Anyone who can reach loopback here can already
        /// read opentrueview.json and run the recorder's own `users add`, which is strictly more power
        /// than this grants, so refusing them would protect nothing and would only mean a fresh
        /// install has no way to start.
        /// </summary>
        app.MapPost("/api/setup", async (
            [FromBody] SetupRequest request, HttpContext http, UserDirectory directory, AddressThrottle addresses) =>
        {
            var users = directory.Current;

            if (users.Configured)
                return Results.BadRequest(new { errors = new[] { "Accounts already exist. Sign in instead." } });

            // From another computer the setup code stands in for standing at the machine - see
            // SetupCode. A wrong code counts against the address exactly like a failed sign-in,
            // and an address over its limit is refused before the code is even compared.
            var local = IsLocal(http);
            if (!local)
            {
                var remote = http.Connection.RemoteIpAddress;

                if (addresses.Blocked(remote) is { } wait)
                    return Results.Json(
                        new { errors = new[] { $"Too many tries. Wait {Math.Ceiling(wait.TotalMinutes)} minute(s) and try again." } },
                        statusCode: StatusCodes.Status429TooManyRequests);

                if (SetupCode.Read() is null)
                    return Results.Json(
                        new { errors = new[] { "The first account has to be created at the machine itself." } },
                        statusCode: StatusCodes.Status403Forbidden);

                if (!SetupCode.Matches(request.Code))
                {
                    addresses.Failed(remote);
                    EventLog.Write(EventLog.SignInRefused, Auth.ActorOf(http, nameIfAnonymous: request.Name ?? "?"),
                        request.Name, "wrong setup code");
                    return Results.Json(
                        new { errors = new[] { "That setup code is not right. It was shown when Open True View was installed." } },
                        statusCode: StatusCodes.Status403Forbidden);
                }
            }

            // Named locals rather than the nullable fields, so what is validated and what is
            // hashed are provably the same two strings. Both validators reject empty, so a missing
            // field cannot reach Create.
            var name = request.Name ?? "";
            var password = request.Password ?? "";

            var problems = Users.ValidateName(name);
            problems.AddRange(Users.ValidatePassword(password, name));
            if (problems.Count > 0) return Results.BadRequest(new { errors = problems });

            var account = Users.Create(name, password, UserRole.Admin);
            directory.Save(users.With(account));
            SetupCode.Clear();

            await http.SignInAsync(Auth.Scheme, Auth.PrincipalFor(account),
                new AuthenticationProperties { IsPersistent = true });

            // The first line in the log, and the one that dates everything after it: this is the
            // moment the site stopped being open to whoever could reach it.
            EventLog.Write(EventLog.AccountCreated, Auth.ActorOf(http, account.Name), account.Name,
                local ? "the first administrator, created at this machine on first run"
                      : "the first administrator, created over the network with the setup code");

            return Results.Ok(new { name = account.Name, role = "admin" });
        }).AllowAnonymous();

        // ------------------------------------------------------------ my own password

        /// Anyone may change their own, and must know the current one to do it - otherwise an
        /// unattended browser is a permanent account takeover rather than a session someone
        /// else can use until it expires.
        app.MapPost("/api/session/password", async (
            [FromBody] ChangePasswordRequest request, HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;

            if (Auth.NameOf(http.User) is not { } name || users.Find(name) is not { } account)
                return Results.Unauthorized();

            if (!users.Verify(name, request.Current ?? "").Succeeded)
                return Results.BadRequest(new { errors = new[] { "That is not your current password." } });

            var password = request.Password ?? "";

            var problems = Users.ValidatePassword(password, name);
            if (problems.Count > 0) return Results.BadRequest(new { errors = problems });

            var updated = Users.WithPassword(account, password, mustChange: false);
            directory.Save(users.With(updated));

            // The new stamp signs out every other session this account had open, including this
            // one - so re-issue the cookie here or changing your password logs you out of the
            // page you changed it on.
            await http.SignInAsync(Auth.Scheme, Auth.PrincipalFor(updated),
                new AuthenticationProperties { IsPersistent = true });

            EventLog.Write(EventLog.PasswordChanged, Auth.ActorOf(http), name, "their own");

            return Results.Ok(new { saved = true });
        }).RequireAuthorization(Auth.Viewer);

        // ------------------------------------------------------------ managing accounts

        // ------------------------------------------------------------ the event log

        /// <summary>
        /// What was done to this site, and by whom.
        ///
        /// <para><b>Admin, not operator</b>, and the reasoning is the one thing about this endpoint
        /// that is not obvious. An operator can place a hold and take an export, so it is tempting
        /// to let them read their own trail. But this log also carries a list of usernames and the
        /// addresses they signed in from, and every refused sign-in - which is a slow way of
        /// enumerating accounts and of spotting which one is worth guessing at. The rest of the
        /// design goes to some trouble to stop an unknown username being distinguishable from a
        /// known one; handing over the whole list would undo it.</para>
        /// </summary>
        app.MapGet("/api/log", (int days = 14, string? who = null, string? did = null, int limit = 500) =>
        {
            var entries = EventLog.Read(days, who, did, Math.Clamp(limit, 1, 2000));

            return Results.Ok(new
            {
                path = EventLog.ResolvePath(),
                days,
                entries = entries.Select(e => new
                {
                    e.At,
                    e.Did,
                    e.Who,
                    e.Role,
                    e.From,
                    e.Console,
                    e.What,
                    e.Note
                }),

                // A single wrong password is a typo; several against one account is the thing
                // worth noticing, and it is invisible in a list of individually unremarkable
                // lines. Computed here rather than in the page, so the CLI and the page cannot
                // disagree about what counts as a run.
                runs = entries
                    .Where(e => e.Did == EventLog.SignInRefused)
                    .GroupBy(e => e.What ?? "?", StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() >= 3)
                    .Select(g => new { name = g.Key, count = g.Count(), last = g.Max(e => e.At) })
            });
        }).RequireAuthorization(Auth.Admin);

        app.MapGet("/api/users", (UserDirectory directory) =>
        {
            var users = directory.Current;

            return Results.Ok(new
            {
                store = Users.ResolvePath(),
                warnings = users.Warnings(),
                signInPolicy = new
                {
                    level = users.SignInPolicy.Level.ToString().ToLowerInvariant(),
                    users.SignInPolicy.ExemptThisMachine
                },
                accounts = users.Accounts
                    .OrderByDescending(a => a.Role).ThenBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(a => new
                    {
                        a.Name,
                        role = a.Role.ToString().ToLowerInvariant(),
                        a.Created,
                        a.LastSignIn,
                        a.MustChangePassword,
                        a.Disabled,
                        authenticator = a.Authenticator is not null,
                        // Never the hash or the salt. There is nothing a page can do with them
                        // except leak them into a cache. The same goes for a token's hash.
                        tokens = a.Tokens.Select(t => new
                        {
                            t.Label,
                            role = t.Role.ToString().ToLowerInvariant(),
                            t.Created,
                            t.CreatedBy
                        })
                    })
            });
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/users", (
            [FromBody] UserWrite write, HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;
            var existing = users.Find(write.Name ?? "");

            var problems = new List<string>();
            if (existing is null) problems.AddRange(Users.ValidateName(write.Name ?? ""));

            if (write.Password is { Length: > 0 })
                problems.AddRange(Users.ValidatePassword(write.Password, write.Name));
            else if (existing is null)
                problems.Add("a new account needs a password");

            var role = ParseRole(write.Role) ?? existing?.Role ?? UserRole.Viewer;
            if (write.Role is { Length: > 0 } && ParseRole(write.Role) is null)
                problems.Add($"'{write.Role}' is not a role - use viewer, operator or admin");

            if (problems.Count > 0) return Results.BadRequest(new { errors = problems });

            // The last-administrator rules, in one place, because every one of them is a way to
            // lock the site out of itself from a page rather than from the machine.
            if (LastAdminProblem(users, existing, role, write.Disabled) is { } refusal)
                return Results.BadRequest(new { errors = new[] { refusal } });

            var account = existing is null
                ? Users.Create(write.Name!, write.Password!, role, write.MustChange ?? true)
                : existing;

            if (existing is not null)
            {
                if (write.Password is { Length: > 0 })
                    account = Users.WithPassword(account, write.Password, write.MustChange ?? true);

                account = Users.WithRole(account, role);
                if (write.Disabled is { } disabled) account = Users.WithDisabled(account, disabled);
            }

            directory.Save(users.With(account));

            // One write can be several things at once - a role change and a password reset and a
            // suspension - so each is logged separately rather than folded into an "account
            // updated" that says nothing. A demotion and a password reset have entirely different
            // consequences, and a log that cannot tell them apart is a log that answers no
            // question anyone asks of it.
            var actor = Auth.ActorOf(http);

            if (existing is null)
            {
                EventLog.Write(EventLog.AccountCreated, actor, account.Name,
                    $"as {account.Role.ToString().ToLowerInvariant()}");
            }
            else
            {
                if (existing.Role != account.Role)
                    EventLog.Write(EventLog.AccountRoleChanged, actor, account.Name,
                        $"{existing.Role.ToString().ToLowerInvariant()} -> {account.Role.ToString().ToLowerInvariant()}");

                if (write.Password is { Length: > 0 })
                    EventLog.Write(EventLog.PasswordChanged, actor, account.Name,
                        "reset by an administrator - every session they had open is now signed out");

                if (existing.Disabled != account.Disabled)
                    EventLog.Write(account.Disabled ? EventLog.AccountDisabled : EventLog.AccountEnabled,
                        actor, account.Name);
            }

            return Results.Ok(new
            {
                saved = true,
                created = existing is null,
                name = account.Name,
                // Worth saying plainly: an admin resetting a password has just signed that person
                // out of wherever they were, and they will not otherwise know why.
                signedOut = existing is not null &&
                            (write.Password is { Length: > 0 } || account.Stamp != existing.Stamp)
            });
        }).RequireAuthorization(Auth.Admin);

        // ------------------------------------------------------------ api tokens

        /// <summary>
        /// Issues a standing credential for a caller that is not a browser. The response carries
        /// the token exactly once; only its hash is stored, so there is no way to show it again.
        /// </summary>
        app.MapPost("/api/tokens", (
            [FromBody] TokenWrite write, HttpContext http, UserDirectory directory) =>
        {
            var issued = IssueToken(directory, write.Account, write.Label, write.Role, http);
            if (issued.Failure is not null) return issued.Failure;
            var (_, secret, token, account) = issued;

            return Results.Ok(new
            {
                token = secret,
                shownOnce = "Copy it now - only its hash is stored. If it is lost, revoke it and issue another.",
                account = account!.Name,
                label = token!.Label,
                role = token.Role.ToString().ToLowerInvariant(),
                note = CapNote(account, token.Role)
            });
        }).RequireAuthorization(Auth.Admin);

        app.MapDelete("/api/tokens/{account}/{label}", (
            string account, string label, HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;

            if (users.Find(account) is not { } owner)
                return Results.NotFound(new { errors = new[] { $"No account called '{account}'." } });

            // Read before revoking - who issued it and when go into the log entry, and the moment
            // the token is gone from the store that answer is gone with it. Same rule as a hold
            // release recording what it undid.
            if (owner.Tokens.FirstOrDefault(t =>
                    string.Equals(t.Label, label, StringComparison.OrdinalIgnoreCase)) is not { } token)
                return Results.NotFound(new { errors = new[] { $"'{account}' has no token labelled '{label}'." } });

            directory.Save(users.With(Users.WithoutToken(owner, label)));
            SiteEvents.TokenRevoked(Auth.ActorOf(http), owner.Name, token);

            return Results.Ok(new
            {
                revoked = true,
                note = "Anything still presenting that token is refused from its next request."
            });
        }).RequireAuthorization(Auth.Admin);

        app.MapDelete("/api/users/{name}", (string name, HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;

            if (users.Find(name) is not { } account)
                return Results.NotFound(new { errors = new[] { $"No account called '{name}'." } });

            if (LastAdminProblem(users, account, null, null) is { } refusal)
                return Results.BadRequest(new { errors = new[] { refusal } });

            directory.Save(users.Without(name));

            EventLog.Write(EventLog.AccountRemoved, Auth.ActorOf(http), account.Name,
                $"was {account.Role.ToString().ToLowerInvariant()}; holds it placed still name it");

            return Results.Ok(new
            {
                removed = true,
                // The account is gone; what it did is not, and somebody reading a hold in a year
                // needs to know the name they are looking at no longer resolves to anyone.
                note = "Legal holds this account placed still name it, and still protect their footage."
            });
        }).RequireAuthorization(Auth.Admin);
    }

    /// <summary>
    /// Whether the last enabled administrator is about to stop being one. Removing, suspending or
    /// demoting them all look different from a page and are the same mistake.
    /// </summary>
    private static string? LastAdminProblem(Users users, UserAccount? subject, UserRole? newRole, bool? disabling)
    {
        if (subject is not { Role: UserRole.Admin, Disabled: false }) return null;

        var losingIt = newRole is not null and not UserRole.Admin || disabling == true || newRole is null;
        if (!losingIt) return null;

        var others = users.Accounts.Count(a =>
            a is { Role: UserRole.Admin, Disabled: false } &&
            !string.Equals(a.Name, subject.Name, StringComparison.OrdinalIgnoreCase));

        return others > 0
            ? null
            : $"'{subject.Name}' is the only administrator left. Make somebody else an administrator first, " +
              "or nothing here could ever be changed again.";
    }

    /// <summary>
    /// The one implementation of issuing an API token, shared by <c>/api/tokens</c> and
    /// <c>/api/pair</c> - two surfaces of one act, and the refusals and the log entry must not
    /// drift between them. A non-null <c>Failure</c> is the whole answer; otherwise the secret
    /// is the once-only token string and only its hash was stored.
    /// </summary>
    internal static (IResult? Failure, string? Secret, ApiToken? Token, UserAccount? Account) IssueToken(
        UserDirectory directory, string? accountName, string? label, string? roleText, HttpContext http)
    {
        var users = directory.Current;

        if (users.Find(accountName ?? "") is not { } account)
            return (Results.NotFound(new { errors = new[] { $"No account called '{accountName}'." } }),
                null, null, null);

        var problems = Users.ValidateTokenLabel(label ?? "");

        var role = ParseRole(roleText) ?? UserRole.Viewer;
        if (roleText is { Length: > 0 } && ParseRole(roleText) is null)
            problems.Add($"'{roleText}' is not a role - use viewer, operator or admin");

        // Refused rather than replaced: reissuing under a name that already exists would
        // silently kill the old credential, and whatever is still using it would start
        // failing with nothing in the log to say why.
        if (account.Tokens.Any(t => string.Equals(t.Label, label, StringComparison.OrdinalIgnoreCase)))
            problems.Add($"'{account.Name}' already has a token labelled '{label}'. Revoke it first.");

        if (problems.Count > 0)
            return (Results.BadRequest(new { errors = problems }), null, null, null);

        var secret = Users.NewTokenSecret();
        var token = new ApiToken
        {
            Label = label!,
            Hash = Users.TokenHash(secret),
            Role = role,
            Created = DateTimeOffset.Now,
            CreatedBy = Auth.NameOf(http.User)
        };

        directory.Save(users.With(Users.WithToken(account, token)));
        SiteEvents.TokenIssued(Auth.ActorOf(http), account.Name, token);

        return (null, secret, token, account);
    }

    /// <summary>
    /// The cap is honest even when it exceeds what it caps: a token capped above its account's
    /// role acts as the account's role, and saying so at issue beats somebody discovering it as
    /// a 403.
    /// </summary>
    internal static string? CapNote(UserAccount account, UserRole cap) => cap > account.Role
        ? $"'{account.Name}' is {account.Role.ToString().ToLowerInvariant()}, so this token acts as " +
          $"{account.Role.ToString().ToLowerInvariant()} until the account is promoted."
        : null;

    private static UserRole? ParseRole(string? value) => value?.ToLowerInvariant() switch
    {
        "viewer" => UserRole.Viewer,
        "operator" => UserRole.Operator,
        "admin" => UserRole.Admin,
        _ => null
    };

    /// <summary>
    /// Whether this request came from the machine itself.
    ///
    /// <para>Deliberately the connection's own address and not the bind address or any forwarded
    /// header: <c>X-Forwarded-For</c> is written by whoever is in front, and if nothing is in
    /// front it is written by the caller. This app has no reverse proxy in its design, so trusting
    /// that header would mean a header away from a first-run admin account.</para>
    /// </summary>
    private static bool IsLocal(HttpContext http)
    {
        var remote = http.Connection.RemoteIpAddress;
        return remote is not null && IPAddress.IsLoopback(remote);
    }
}

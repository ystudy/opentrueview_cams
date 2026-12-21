using System.Collections.Concurrent;
using System.Net;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using OpenTrueView.Probe;

namespace OpenTrueView.Web;

public sealed record CodeRequest(string? Ticket, string? Code);
public sealed record SignInPolicyRequest(string? Level, bool? ExemptThisMachine);

/// <summary>
/// The second sign-in step, in the browser: a password that checks out is not yet a session when
/// the site or the account asks for a code. The password answer becomes a short-lived ticket, and
/// the session is only made when a code goes with it. Everything about whether a code is right is
/// <see cref="SecondStep"/>'s and <see cref="Users.CheckCode"/>'s; this is the flow.
/// </summary>
public static class SecondStepSignIn
{
    /// <summary>Something proved by a password and still waiting for its code.</summary>
    private sealed class Pending
    {
        public required string Name { get; init; }

        /// <summary>Set when this account has no authenticator yet and must add one to finish:
        /// the secret it is being shown, which only becomes the account's once a code proves the
        /// phone has it.</summary>
        public string? Enrolling { get; init; }

        public DateTimeOffset Expires { get; init; } = DateTimeOffset.UtcNow.AddMinutes(5);
        public int Failures { get; set; }
    }

    /// <summary>Wrong codes on one ticket before the password has to be typed again.</summary>
    public const int TriesPerTicket = 5;

    private static readonly ConcurrentDictionary<string, Pending> Tickets = new();

    private static string Issue(Pending pending)
    {
        foreach (var (key, old) in Tickets)
            if (old.Expires < DateTimeOffset.UtcNow) Tickets.TryRemove(key, out _);

        var ticket = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        Tickets[ticket] = pending;
        return ticket;
    }

    /// <summary>What a person sees to add an authenticator: the QR, and the same secret as text
    /// for an app on the machine that cannot scan its own screen.</summary>
    private static object EnrolView(string secret, string name) => new
    {
        secret,
        uri = SecondStep.OtpauthUri(secret, name, Environment.MachineName),
        qr = QrCode.Encode(SecondStep.OtpauthUri(secret, name, Environment.MachineName)).ToSvg()
    };

    /// <summary>
    /// Called by the password step once the password checked out. Null when no code is needed -
    /// the caller signs in as it always has. Otherwise what the page needs to ask for one.
    /// </summary>
    public static object? Demand(HttpContext http, Users users, UserAccount account)
    {
        if (!SecondStep.Required(users.SignInPolicy, account, IsLocal(http))) return null;

        if (account.Authenticator is null)
        {
            var secret = SecondStep.NewSecret();
            var ticket = Issue(new Pending { Name = account.Name, Enrolling = secret });
            return new { second = "enrol", ticket, enrol = EnrolView(secret, account.Name) };
        }

        return new { second = "code", ticket = Issue(new Pending { Name = account.Name }) };
    }

    public static void Map(WebApplication app)
    {
        // ------------------------------------------------------------ the code, at sign-in

        app.MapPost("/api/session/signin/code", async (
            [FromBody] CodeRequest request, HttpContext http,
            UserDirectory directory, SignInThrottle throttle, AddressThrottle addresses) =>
        {
            var remote = http.Connection.RemoteIpAddress;
            if (addresses.Blocked(remote) is { } wait)
                return Results.Json(
                    new { error = new OpenTrueView.Probe.SignInResult(SignInOutcome.Throttled, RetryAfter: wait).Message },
                    statusCode: StatusCodes.Status429TooManyRequests);

            if (request.Ticket is null || !Tickets.TryGetValue(request.Ticket, out var pending) ||
                pending.Expires < DateTimeOffset.UtcNow)
                return Results.Json(new { error = "That took too long. Sign in again." },
                    statusCode: StatusCodes.Status401Unauthorized);

            var users = directory.Current;
            if (users.Find(pending.Name) is not { Disabled: false } account)
            {
                Tickets.TryRemove(request.Ticket, out _);
                return Results.Json(new { error = "Sign in again." }, statusCode: StatusCodes.Status401Unauthorized);
            }

            List<string>? recovery = null;
            int? recoveryLeft = null;
            var now = DateTimeOffset.UtcNow;

            bool ok;
            if (pending.Enrolling is { } secret)
            {
                ok = SecondStep.Verify(secret, request.Code, now, null) is { } step;
                if (ok)
                {
                    recovery = SecondStep.NewRecoveryCodes();
                    var sealedSecret = Secret.Protect(secret, machineScope: true, allowPlaintext: false);
                    if (sealedSecret is null)
                        return Results.Json(new { error = "The authenticator could not be stored securely on this machine." },
                            statusCode: StatusCodes.Status500InternalServerError);

                    users = users.WithAuthenticator(account.Name, new Authenticator
                    {
                        Secret = sealedSecret,
                        Since = now,
                        LastStep = SecondStep.Verify(secret, request.Code, now, null),
                        Recovery = recovery.Select(SecondStep.HashRecovery).ToList()
                    });
                }
            }
            else
            {
                ok = users.CheckCode(account.Name, request.Code, now, out var spent, out recoveryLeft);
                if (ok) users = spent;
            }

            if (!ok)
            {
                // A wrong code counts against the account and the address exactly as a wrong
                // password does - a password alone must not buy unlimited guesses at the code.
                throttle.Failed(account.Name);
                addresses.Failed(remote);
                if (++pending.Failures >= TriesPerTicket) Tickets.TryRemove(request.Ticket, out _);

                EventLog.Write(EventLog.SignInRefused, Auth.ActorOf(http, nameIfAnonymous: account.Name),
                    account.Name, "wrong authenticator code");

                return Results.Json(new
                {
                    error = pending.Failures >= TriesPerTicket
                        ? "Too many wrong codes. Sign in again."
                        : SecondStep.LooksLikeRecovery(request.Code)
                            ? "That recovery code is not right, or it has already been used."
                            : "That code is not right. Codes change every 30 seconds - use the newest one."
                }, statusCode: StatusCodes.Status401Unauthorized);
            }

            Tickets.TryRemove(request.Ticket, out _);
            throttle.Succeeded(account.Name);

            account = users.Find(account.Name)! with { LastSignIn = now };
            users = users.With(account);
            directory.Save(users);
            account = directory.Current.Find(account.Name)!;

            await http.SignInAsync(Auth.Scheme, Auth.PrincipalFor(account),
                new AuthenticationProperties { IsPersistent = true });

            if (recovery is not null)
                EventLog.Write(EventLog.SecondStepAdded, Auth.ActorOf(http, account.Name), account.Name,
                    "added at sign-in, because the site requires it");

            EventLog.Write(EventLog.SignedIn, Auth.ActorOf(http, account.Name), account.Name,
                recoveryLeft is { } left ? $"with a recovery code - {left} left" : "with an authenticator code");

            return Results.Ok(new
            {
                name = account.Name,
                role = account.Role.ToString().ToLowerInvariant(),
                mustChangePassword = account.MustChangePassword,
                recovery,
                recoveryLeft
            });
        }).AllowAnonymous();

        // ------------------------------------------------------------ one's own account

        app.MapGet("/api/session/second-step", (HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;
            if (users.Find(Auth.NameOf(http.User) ?? "") is not { } account) return Results.Unauthorized();

            return Results.Ok(new
            {
                level = users.SignInPolicy.Level.ToString().ToLowerInvariant(),
                levelText = SecondStep.Describe(users.SignInPolicy.Level),
                exemptThisMachine = users.SignInPolicy.ExemptThisMachine,
                enrolled = account.Authenticator is not null,
                since = account.Authenticator?.Since,
                recoveryLeft = account.Authenticator?.Recovery.Count,
                required = SecondStep.Required(users.SignInPolicy, account with { Authenticator = null }, false),
                offered = users.SignInPolicy.Level != SecondStepLevel.Off || account.Authenticator is not null
            });
        }).RequireAuthorization(Auth.Viewer);

        app.MapPost("/api/session/second-step/begin", (HttpContext http, UserDirectory directory) =>
        {
            if (!ByBrowser(http)) return NotForTokens();
            var users = directory.Current;
            if (users.Find(Auth.NameOf(http.User) ?? "") is not { } account) return Results.Unauthorized();

            if (users.SignInPolicy.Level == SecondStepLevel.Off && account.Authenticator is null)
                return Results.Json(new { error = "This site does not offer an authenticator at sign-in." },
                    statusCode: StatusCodes.Status409Conflict);

            var secret = SecondStep.NewSecret();
            var ticket = Issue(new Pending { Name = account.Name, Enrolling = secret, Expires = DateTimeOffset.UtcNow.AddMinutes(10) });
            return Results.Ok(new { ticket, enrol = EnrolView(secret, account.Name), replacing = account.Authenticator is not null });
        }).RequireAuthorization(Auth.Viewer);

        app.MapPost("/api/session/second-step/confirm", ([FromBody] CodeRequest request, HttpContext http, UserDirectory directory) =>
        {
            if (!ByBrowser(http)) return NotForTokens();
            var name = Auth.NameOf(http.User) ?? "";
            if (request.Ticket is null || !Tickets.TryGetValue(request.Ticket, out var pending) ||
                pending.Expires < DateTimeOffset.UtcNow || pending.Enrolling is not { } secret ||
                !string.Equals(pending.Name, name, StringComparison.OrdinalIgnoreCase))
                return Results.Json(new { error = "That took too long. Start again." }, statusCode: StatusCodes.Status409Conflict);

            var now = DateTimeOffset.UtcNow;
            if (SecondStep.Verify(secret, request.Code, now, null) is not { } step)
            {
                if (++pending.Failures >= TriesPerTicket) Tickets.TryRemove(request.Ticket, out _);
                return Results.Json(new { error = "That code is not right. Use the newest one the app shows." },
                    statusCode: StatusCodes.Status400BadRequest);
            }

            if (Secret.Protect(secret, machineScope: true) is not { } sealedSecret)
                return Results.Json(new { error = "The authenticator could not be stored securely on this machine." },
                    statusCode: StatusCodes.Status500InternalServerError);

            Tickets.TryRemove(request.Ticket, out _);
            var recovery = SecondStep.NewRecoveryCodes();
            var users = directory.Current;
            var replacing = users.Find(name)?.Authenticator is not null;
            directory.Save(users.WithAuthenticator(name, new Authenticator
            {
                Secret = sealedSecret,
                Since = now,
                LastStep = step,
                Recovery = recovery.Select(SecondStep.HashRecovery).ToList()
            }));

            EventLog.Write(EventLog.SecondStepAdded, Auth.ActorOf(http), name,
                replacing ? "replaced with a new phone" : "added by its owner");

            return Results.Ok(new { recovery });
        }).RequireAuthorization(Auth.Viewer);

        app.MapPost("/api/session/second-step/remove", ([FromBody] CodeRequest request, HttpContext http, UserDirectory directory) =>
        {
            if (!ByBrowser(http)) return NotForTokens();
            var users = directory.Current;
            var name = Auth.NameOf(http.User) ?? "";
            if (users.Find(name) is not { Authenticator: not null } account)
                return Results.Json(new { error = "There is no authenticator on this account." }, statusCode: StatusCodes.Status409Conflict);

            if (SecondStep.Required(users.SignInPolicy, account with { Authenticator = null }, false))
                return Results.Json(new { error = "This site requires an authenticator for your account. Ask an administrator if you have lost your phone." },
                    statusCode: StatusCodes.Status409Conflict);

            // A current code to take it off, so a session left open on somebody else's screen is
            // not enough to strip the account's protection.
            if (!users.CheckCode(name, request.Code, DateTimeOffset.UtcNow, out _, out _))
                return Results.Json(new { error = "That code is not right." }, statusCode: StatusCodes.Status400BadRequest);

            directory.Save(users.WithAuthenticator(name, null));
            EventLog.Write(EventLog.SecondStepRemoved, Auth.ActorOf(http), name, "removed by its owner");
            return Results.Ok(new { removed = true });
        }).RequireAuthorization(Auth.Viewer);

        app.MapPost("/api/session/second-step/recovery", ([FromBody] CodeRequest request, HttpContext http, UserDirectory directory) =>
        {
            if (!ByBrowser(http)) return NotForTokens();
            var users = directory.Current;
            var name = Auth.NameOf(http.User) ?? "";
            if (users.Find(name)?.Authenticator is not { } auth)
                return Results.Json(new { error = "There is no authenticator on this account." }, statusCode: StatusCodes.Status409Conflict);

            // A code from the app, not a recovery code: making new recovery codes with an old one
            // would let one leaked code mint ten more.
            if (SecondStep.LooksLikeRecovery(request.Code) ||
                !users.CheckCode(name, request.Code, DateTimeOffset.UtcNow, out var spent, out _))
                return Results.Json(new { error = "That code is not right - use the one your app shows now." },
                    statusCode: StatusCodes.Status400BadRequest);

            var recovery = SecondStep.NewRecoveryCodes();
            directory.Save(spent.WithAuthenticator(name, spent.Find(name)!.Authenticator! with
            {
                Recovery = recovery.Select(SecondStep.HashRecovery).ToList()
            }));
            EventLog.Write(EventLog.SecondStepAdded, Auth.ActorOf(http), name, "new recovery codes made; the old ones no longer work");
            return Results.Ok(new { recovery });
        }).RequireAuthorization(Auth.Viewer);

        // ------------------------------------------------------------ administrators

        app.MapPost("/api/users/{name}/second-step/reset", (string name, HttpContext http, UserDirectory directory) =>
        {
            var users = directory.Current;
            if (users.Find(name) is not { } account) return Results.NotFound(new { errors = new[] { $"No account '{name}'." } });
            if (account.Authenticator is null) return Results.Ok(new { removed = false });

            directory.Save(users.WithAuthenticator(account.Name, null));
            EventLog.Write(EventLog.SecondStepRemoved, Auth.ActorOf(http), account.Name,
                "reset by an administrator - the account adds a new one at its next sign-in if the site requires it");
            return Results.Ok(new { removed = true });
        }).RequireAuthorization(Auth.Admin);

        app.MapPost("/api/sign-in-policy", ([FromBody] SignInPolicyRequest request, HttpContext http, UserDirectory directory) =>
        {
            if (!Enum.TryParse<SecondStepLevel>(request.Level ?? "", ignoreCase: true, out var level))
                return Results.BadRequest(new { errors = new[] { "level is off, optional, admins or everyone" } });

            var users = directory.Current;
            var before = users.SignInPolicy;
            var policy = new SecondStepPolicy
            {
                Level = level,
                ExemptThisMachine = request.ExemptThisMachine ?? before.ExemptThisMachine
            };

            // The administrator making the change must not be locked out by it: requiring a code
            // of administrators while this one has none would end their session at its next
            // sign-in with no way to add one from here. Refused, with the remedy.
            var me = users.Find(Auth.NameOf(http.User) ?? "");
            if (me is not null && me.Authenticator is null &&
                SecondStep.Required(policy, me, atThisMachine: false))
                return Results.Json(new
                {
                    errors = new[] { "Add an authenticator to your own account first (below), so this cannot lock you out." }
                }, statusCode: StatusCodes.Status409Conflict);

            directory.Save(users.WithSignInPolicy(policy));
            EventLog.Write(EventLog.SignInPolicyChanged, Auth.ActorOf(http), level.ToString().ToLowerInvariant(),
                $"{SecondStep.Describe(level)}; this machine {(policy.ExemptThisMachine ? "exempt" : "not exempt")}" +
                $" - was {before.Level.ToString().ToLowerInvariant()}");

            return Results.Ok(new { level = level.ToString().ToLowerInvariant(), policy.ExemptThisMachine });
        }).RequireAuthorization(Auth.Admin);
    }

    private static bool ByBrowser(HttpContext http) => http.User.Identity?.AuthenticationType == Auth.Scheme;

    private static IResult NotForTokens() =>
        Results.Json(new { error = "An authenticator is set up from a signed-in browser, not with a token." },
            statusCode: StatusCodes.Status403Forbidden);

    private static bool IsLocal(HttpContext http) =>
        http.Connection.RemoteIpAddress is { } remote && IPAddress.IsLoopback(remote);
}

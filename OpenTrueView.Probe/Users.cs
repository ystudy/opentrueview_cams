using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>
/// What a signed-in person is allowed to do. Ordered, so a check reads
/// <c>role &gt;= UserRole.Operator</c> rather than listing every role that qualifies - adding a
/// fourth role later must not mean revisiting every endpoint.
/// </summary>
public enum UserRole
{
    /// <summary>Look at footage: the wall, the archive, the review timeline. Changes nothing.</summary>
    Viewer = 0,

    /// <summary>
    /// The day-to-day job. Everything a viewer can do, plus placing and releasing legal holds and
    /// running the health checks that touch the fleet.
    /// </summary>
    Operator = 1,

    /// <summary>
    /// Everything, including where footage is written, the camera inventory, camera passwords,
    /// encoder settings on the cameras themselves, and these accounts.
    /// </summary>
    Admin = 2
}

/// <summary>One account. The password is never here - only the verifier for it.</summary>
public sealed record UserAccount
{
    public string Name { get; init; } = "";

    public UserRole Role { get; init; } = UserRole.Viewer;

    /// <summary>PBKDF2-HMAC-SHA256 of the password, base64.</summary>
    public string Hash { get; init; } = "";

    public string Salt { get; init; } = "";

    /// <summary>
    /// Stored per account rather than assumed, so the cost can be raised years from now without
    /// invalidating every existing password. An account is re-hashed at its next successful
    /// sign-in, which is the only moment the plaintext is available to re-hash from.
    /// </summary>
    public int Iterations { get; init; } = Users.DefaultIterations;

    public DateTimeOffset Created { get; init; }

    public DateTimeOffset? LastSignIn { get; init; }

    /// <summary>
    /// Set when an admin creates or resets an account, cleared when the person chooses their own
    /// password. An account nobody has ever signed into with a password only the admin knows is
    /// not really that person's account yet.
    /// </summary>
    public bool MustChangePassword { get; init; }

    /// <summary>
    /// Re-rolled whenever this account's sessions should stop working: a password change, a
    /// suspension. The sign-in cookie carries it and every request checks it, so revoking access
    /// takes effect on the next click rather than whenever the cookie happens to expire.
    ///
    /// <para>Note what is <i>not</i> here: a role change. See <see cref="Users.WithRole"/>.</para>
    /// </summary>
    public string Stamp { get; init; } = "";

    /// <summary>
    /// Suspended without being deleted. Deleting an account destroys the only record of who
    /// placed the legal holds it placed, which is exactly the wrong thing to lose.
    /// </summary>
    public bool Disabled { get; init; }

    /// <summary>API tokens issued for this account. See <see cref="ApiToken"/>.</summary>
    public List<ApiToken> Tokens { get; init; } = [];

    /// <summary>The account's authenticator app, when it has one. See <see cref="SecondStep"/>.</summary>
    public Authenticator? Authenticator { get; init; }
}

/// <summary>
/// A credential for a caller that is not a browser - a phone app, Home Assistant, a script.
/// The token itself is never here: only the hash of it, shown once at issue and gone.
///
/// <para><b>Why the cookie was not enough.</b> Everything until 2026-08-25 was a sliding
/// eight-hour cookie behind a PBKDF2 sign-in form, which is right for people and wrong for a
/// machine that has to reconnect at three in the morning: a machine cannot fill in a form, and a
/// credential that expires when nobody is watching is a credential that fails exactly when it is
/// unattended. Both items on the backlog that talk to this app from outside a browser were
/// blocked on this one piece.</para>
///
/// <para><b>The role is a cap, not a grant.</b> What a token may do is
/// <c>min(token.Role, account.Role)</c>, read from the store on every request the same way the
/// cookie's role is - so demoting the account demotes every token it issued, suspending it
/// suspends them, and removing it removes them. A token can never outrank the account it belongs
/// to, and there is no such thing as a token whose owner cannot be pointed at.</para>
///
/// <para><b>Deliberately outside the stamp.</b> The stamp means <i>sessions granted by a password
/// that is no longer the password</i>, and a token is not derived from the password - it is its
/// own credential, revoked by deleting it. Coupling them would mean Home Assistant dies every
/// time somebody rotates their password, which trains people not to rotate passwords.</para>
/// </summary>
public sealed record ApiToken
{
    /// <summary>
    /// What this token is for - "home-assistant", "phone-kitchen". Unique per account, because it
    /// is how a token is named when it is revoked, and two tokens with one name means revoking
    /// the wrong one while believing the right one is gone.
    /// </summary>
    public string Label { get; init; } = "";

    /// <summary>SHA-256 of the token string, base64. Never the token.</summary>
    public string Hash { get; init; } = "";

    /// <summary>The cap. Effective role is the lesser of this and the account's current role.</summary>
    public UserRole Role { get; init; } = UserRole.Viewer;

    public DateTimeOffset Created { get; init; }

    /// <summary>Who issued it - an administrator's name, or "(console)".</summary>
    public string? CreatedBy { get; init; }
}

/// <summary>How presenting a token ended. As with sign-ins, rich here and vague on the wire.</summary>
public enum TokenOutcome
{
    Ok,

    /// <summary>Not a token this store has ever seen - revoked, mistyped, or guessed.</summary>
    Unknown,

    /// <summary>The token is real and its account is suspended, which suspends it.</summary>
    AccountDisabled
}

public sealed record TokenResult(
    TokenOutcome Outcome, UserAccount? Account = null, ApiToken? Token = null)
{
    public bool Succeeded => Outcome == TokenOutcome.Ok && Account is not null && Token is not null;

    /// <summary>The lesser of the cap and the account's current role - see <see cref="ApiToken"/>.</summary>
    public UserRole Effective => Account is null || Token is null
        ? UserRole.Viewer
        : (UserRole)Math.Min((int)Token.Role, (int)Account.Role);
}

/// <summary>How a sign-in attempt ended. Rich here, deliberately vague on the page - see <see cref="Users.Verify"/>.</summary>
public enum SignInOutcome
{
    Ok,
    NoSuchUser,
    WrongPassword,
    Disabled,

    /// <summary>Too many recent failures. Says nothing about whether the password was right.</summary>
    Throttled
}

public sealed record SignInResult(SignInOutcome Outcome, UserAccount? User = null, TimeSpan RetryAfter = default)
{
    public bool Succeeded => Outcome == SignInOutcome.Ok && User is not null;

    /// <summary>
    /// What the sign-in page is allowed to say. One message for a bad name and a bad password
    /// alike: a page that distinguishes them is a way to enumerate who has an account here, and
    /// on a system whose whole inventory is cameras pointed at a property that is worth denying.
    /// </summary>
    public string Message => Outcome switch
    {
        SignInOutcome.Ok => "",
        SignInOutcome.Disabled => "That account has been suspended. An administrator can restore it.",
        SignInOutcome.Throttled =>
            $"Too many failed attempts. Try again in {Math.Ceiling(RetryAfter.TotalSeconds)} seconds.",
        _ => "That username and password do not match."
    };
}

/// <summary>
/// Accounts for the web app, and the roles that decide what each one may do.
///
/// <para><b>Why this exists at all.</b> <c>OpenTrueView.Web</c> is bound to loopback deliberately,
/// because it edits where footage is written, lists the camera inventory, takes camera passwords
/// and can release a legal hold. Every one of those is a reason it cannot go on the property
/// network, and every one of them stops being a reason once there is a login in front of it. This
/// is the gate on remote access, on an event log worth reading, and on a legal hold that means
/// anything - a protection anybody can quietly remove is not much of a protection.</para>
///
/// <para><b>No NuGet package.</b> <see cref="Rfc2898DeriveBytes"/> is in the framework and so is
/// cookie authentication, so the zero-dependency line holds. PBKDF2-HMAC-SHA256 at 600,000
/// iterations is the current OWASP figure and measures <b>50 ms</b> on this host - affordable for
/// a handful of people signing in, and the reason the throttle below exists rather than being
/// left to the hash to make brute force expensive.</para>
///
/// <para><b>Accounts live in their own file, not in <c>opentrueview.json</c>.</b> That file is an
/// account of the fleet: it is read by the recorder at start-up, copied between machines and
/// pasted into support tickets, which is precisely the argument <see cref="Secret"/> already
/// makes for not putting camera passwords in it in the clear. Logins have a different lifetime, a
/// different blast radius and no business being loaded by a recorder. <c>users.json</c> sits
/// beside whichever config is in force, so a development config gets development accounts.</para>
/// </summary>
public sealed record Users
{
    /// <summary>
    /// OWASP's current recommendation for PBKDF2-HMAC-SHA256. Measured at 50 ms on this host,
    /// against 8 ms at 100,000 - the whole range is affordable, so take the expensive end.
    /// </summary>
    public const int DefaultIterations = 600_000;

    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    public List<UserAccount> Accounts { get; init; } = [];

    /// <summary>Who must give an authenticator code at sign-in - each site's own choice. See
    /// <see cref="SecondStep"/>. Absent in every store written before it existed, which reads as
    /// the default: optional, which changes nothing for anybody.</summary>
    public SecondStepPolicy SignInPolicy { get; init; } = new();

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    // ------------------------------------------------------------------ where it lives

    /// <summary>
    /// Beside whichever <c>opentrueview.json</c> is in force, or wherever <c>OPENTRUEVIEW_USERS</c> says.
    ///
    /// <para>Following the config is deliberate and has a sharp edge worth knowing: the same rule
    /// that lets a stray <c>opentrueview.json</c> in a working directory silently aim a command at a
    /// different fleet will silently aim the web app at a different set of logins. That is the
    /// right trade - a development config sharing the site's real accounts would be worse - but it
    /// is why <c>users --path</c> exists and why the sign-in page names the file it read.</para>
    /// </summary>
    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_USERS") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath());
        return Path.Combine(beside ?? ".", "users.json");
    }

    public static bool Exists(string? path = null) => File.Exists(path ?? ResolvePath());

    /// <summary>An absent file is an empty store, not an error - that is the first-run state.</summary>
    public static Users Load(string? path = null)
    {
        path ??= ResolvePath();

        if (!File.Exists(path)) return new Users();

        try
        {
            return JsonSerializer.Deserialize<Users>(File.ReadAllText(path), Json) ?? new Users();
        }
        catch (JsonException ex)
        {
            // Never silently fall back to an empty store: "no accounts" is the state that opens
            // first-run setup, so a corrupt file must not read as an invitation to create an admin.
            throw new InvalidDataException($"{path} is not valid JSON: {ex.Message}", ex);
        }
    }

    /// <summary>Temp file then replace, so a crash mid-save cannot leave a site nobody can sign into.</summary>
    public void Save(string? path = null)
    {
        path ??= ResolvePath();
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));

        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);

        Harden(path);
    }

    /// <summary>
    /// Down to the owner plus Administrators - this file holds password verifiers, and the ACL a
    /// folder under ProgramData hands out by inheritance is wider than that. Shared with the web
    /// certificate's private key, which needs exactly the same treatment; a failure is reported by
    /// <see cref="Warnings"/> rather than thrown.
    /// </summary>
    private static void Harden(string path) => SecureFile.Harden(path);

    /// <summary>
    /// Things worth saying out loud about the store as it stands. Returned rather than thrown, the
    /// same way <see cref="OpenTrueViewConfig.Validate"/> is, so every one can be printed at once.
    /// </summary>
    public List<string> Warnings(string? path = null)
    {
        path ??= ResolvePath();
        var warnings = new List<string>();

        if (Accounts.Count == 0)
            warnings.Add("no accounts exist, so the web app can only run on loopback");

        if (!Accounts.Any(a => a is { Role: UserRole.Admin, Disabled: false }))
            warnings.Add("no enabled administrator - nobody can change settings or accounts");

        if (Accounts.Any(a => a.MustChangePassword))
            warnings.Add($"{Accounts.Count(a => a.MustChangePassword)} account(s) still on a password " +
                         "an administrator chose, never used by their owner");

        // Asked of SecureFile, which is what set the mode, and asked on every platform. The
        // Windows-only version of this check meant a Linux install's account store could be
        // world-readable with nothing to say so.
        if (SecureFile.ReadableByOthers(path) is true)
            warnings.Add($"{path} is readable by more than its owner - it holds password verifiers");

        return warnings;
    }

    // ------------------------------------------------------------------ reading

    public UserAccount? Find(string name) =>
        Accounts.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    [JsonIgnore] public bool AnyEnabled => Accounts.Any(a => !a.Disabled);

    /// <summary>
    /// Whether the site has been set up at all. False is the first-run state and is treated very
    /// differently depending on where the app is listening - see the web app's start-up check.
    /// </summary>
    [JsonIgnore] public bool Configured => Accounts.Count > 0;

    // ------------------------------------------------------------------ writing

    /// <summary>
    /// Names are case-insensitive and stored as typed. Refusing a name that differs only in case
    /// matters more here than it usually does: two accounts called <c>Admin</c> and <c>admin</c>
    /// are a way to be signed in as someone else without anybody noticing.
    /// </summary>
    public static List<string> ValidateName(string name)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(name)) problems.Add("a username is required");
        else if (name.Trim() != name) problems.Add("a username cannot start or end with a space");
        else if (name.Length > 64) problems.Add("that username is too long (64 characters at most)");
        else if (name.Any(c => char.IsControl(c) || c == '"' || c == '\\'))
            problems.Add("a username cannot contain control characters, quotes or backslashes");

        return problems;
    }

    /// <summary>
    /// What a password has to clear. Deliberately a length floor rather than a character-class
    /// puzzle: the fleet's own cameras are the argument, one of which sits on <c>123456</c>, and
    /// a rule that produces <c>Passw0rd!</c> has not helped anybody.
    /// </summary>
    public static List<string> ValidatePassword(string password, string? name = null)
    {
        var problems = new List<string>();

        if (password.Length < 10) problems.Add("a password of at least 10 characters is required");
        if (password.Length > 256) problems.Add("that password is too long (256 characters at most)");

        // Only for names long enough that containing one means something. A two- or three-letter
        // username appears inside ordinary words, so the shorter version of this rule rejects good
        // passphrases for no gain - it turned down "vals-own-passphrase" for the account "val".
        if (name is { Length: >= 4 } && password.Contains(name, StringComparison.OrdinalIgnoreCase))
            problems.Add("a password cannot contain the username");

        foreach (var obvious in new[] { "password", "opentrueview", "123456", "qwerty", "letmein" })
            if (password.Contains(obvious, StringComparison.OrdinalIgnoreCase))
                problems.Add($"'{obvious}' is one of the first things anyone tries");

        return problems;
    }

    public Users With(UserAccount account)
    {
        var accounts = Accounts.Where(a => !string.Equals(a.Name, account.Name, StringComparison.OrdinalIgnoreCase))
                               .Append(account)
                               .OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                               .ToList();

        return this with { Accounts = accounts };
    }

    // ------------------------------------------------------------------ the second step

    /// <summary>The account with this authenticator, and fresh recovery codes - or without one.</summary>
    public Users WithAuthenticator(string name, Authenticator? authenticator) =>
        Find(name) is { } account ? With(account with { Authenticator = authenticator }) : this;

    public Users WithSignInPolicy(SecondStepPolicy policy) => this with { SignInPolicy = policy };

    /// <summary>
    /// Check a code typed at sign-in: an authenticator code, or one of the recovery codes. On
    /// success the store comes back with that step or that recovery code spent, so neither works
    /// twice - the caller saves it. <paramref name="recoveryLeft"/> is null for an app code.
    /// </summary>
    public bool CheckCode(string name, string? typed, DateTimeOffset now, out Users spent, out int? recoveryLeft)
    {
        spent = this;
        recoveryLeft = null;

        if (Find(name)?.Authenticator is not { } auth) return false;

        if (SecondStep.LooksLikeRecovery(typed))
        {
            var hash = SecondStep.HashRecovery(typed!);
            var match = auth.Recovery.FirstOrDefault(r => CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(r), Encoding.UTF8.GetBytes(hash)));
            if (match is null) return false;

            var left = auth.Recovery.Where(r => r != match).ToList();
            recoveryLeft = left.Count;
            spent = WithAuthenticator(name, auth with { Recovery = left });
            return true;
        }

        if (auth.Secret.Reveal() is not { Length: > 0 } secret) return false;
        if (SecondStep.Verify(secret, typed, now, auth.LastStep) is not { } step) return false;

        spent = WithAuthenticator(name, auth with { LastStep = step });
        return true;
    }

    public Users Without(string name) => this with
    {
        Accounts = Accounts.Where(a => !string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase)).ToList()
    };

    /// <summary>Builds an account, hashing the password. Does not save.</summary>
    public static UserAccount Create(string name, string password, UserRole role, bool mustChange = false)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);

        return new UserAccount
        {
            Name = name,
            Role = role,
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(Derive(password, salt, DefaultIterations)),
            Iterations = DefaultIterations,
            Created = DateTimeOffset.Now,
            MustChangePassword = mustChange,
            Stamp = NewStamp()
        };
    }

    /// <summary>
    /// Replaces the password and re-rolls the stamp, which signs out every session the account
    /// had open. That is the point: a password is changed either because the person wants a new
    /// one or because the old one is suspected, and the second case is the one that matters.
    /// </summary>
    public static UserAccount WithPassword(UserAccount account, string password, bool mustChange = false)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);

        return account with
        {
            Salt = Convert.ToBase64String(salt),
            Hash = Convert.ToBase64String(Derive(password, salt, DefaultIterations)),
            Iterations = DefaultIterations,
            MustChangePassword = mustChange,
            Stamp = NewStamp()
        };
    }

    /// <summary>
    /// Changes what an account may do, and deliberately leaves the stamp alone.
    ///
    /// <para>The first version re-rolled it, on the reasoning that a demotion has to be immediate.
    /// It is - but re-rolling achieves that by ending the session, which also means promoting a
    /// colleague to operator throws them out of whatever they were looking at. The web app reads
    /// the role from the store on every request anyway, so the role in a cookie is only ever a
    /// cache of it: a demotion takes effect on the very next click without anybody being signed
    /// out, and so does a promotion.</para>
    ///
    /// <para>That leaves the stamp meaning exactly one thing - <i>this session is revoked</i> -
    /// which is what a password change and a suspension need and a role change does not.</para>
    /// </summary>
    public static UserAccount WithRole(UserAccount account, UserRole role) =>
        account.Role == role ? account : account with { Role = role };

    public static UserAccount WithDisabled(UserAccount account, bool disabled) =>
        account.Disabled == disabled ? account : account with { Disabled = disabled, Stamp = NewStamp() };

    public static string NewStamp() => Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    // ------------------------------------------------------------------ signing in

    /// <summary>
    /// Checks a password.
    ///
    /// <para><b>An unknown username still costs a full hash.</b> Returning early would make a name
    /// that exists measurably slower to reject than one that does not, which is the same
    /// enumeration leak as a distinct error message, only quieter and harder to notice. So an
    /// unknown name is verified against a throwaway salt and always fails.</para>
    ///
    /// <para>The comparison is <see cref="CryptographicOperations.FixedTimeEquals"/> rather than
    /// <c>==</c>, for the ordinary reason.</para>
    /// </summary>
    public SignInResult Verify(string name, string password, SignInThrottle? throttle = null)
    {
        if (throttle?.Blocked(name) is { } wait)
            return new SignInResult(SignInOutcome.Throttled, RetryAfter: wait);

        var account = Find(name);

        if (account is null)
        {
            // Burn the same work anyway. The result is discarded; the timing is the point.
            Derive(password, RandomNumberGenerator.GetBytes(SaltBytes), DefaultIterations);
            throttle?.Failed(name);
            return new SignInResult(SignInOutcome.NoSuchUser);
        }

        var expected = Convert.FromBase64String(account.Hash);
        var actual = Derive(password, Convert.FromBase64String(account.Salt), account.Iterations);

        if (!CryptographicOperations.FixedTimeEquals(expected, actual))
        {
            throttle?.Failed(name);
            return new SignInResult(SignInOutcome.WrongPassword);
        }

        // Checked after the password, on purpose: telling an attacker "that account is suspended"
        // before they have proved they know its password is another way to enumerate accounts.
        if (account.Disabled)
        {
            throttle?.Failed(name);
            return new SignInResult(SignInOutcome.Disabled, account);
        }

        throttle?.Succeeded(name);
        return new SignInResult(SignInOutcome.Ok, account);
    }

    /// <summary>
    /// Records the sign-in, and quietly upgrades a password hashed at an older cost. This is the
    /// only moment the plaintext exists, so it is the only moment a re-hash is possible.
    /// </summary>
    public Users SignedIn(UserAccount account, string password)
    {
        var updated = account.Iterations < DefaultIterations
            ? WithPassword(account, password, account.MustChangePassword) with { Stamp = account.Stamp }
            : account;

        return With(updated with { LastSignIn = DateTimeOffset.Now });
    }

    private static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashBytes);

    // ------------------------------------------------------------------ api tokens

    /// <summary>
    /// The prefix every token starts with. It makes a leaked token recognisable for what it is -
    /// in a log, a config file, a paste - and greppable, which is most of what a prefix is for.
    /// </summary>
    public const string TokenPrefix = "otv_";

    /// <summary>
    /// A fresh token: the prefix plus 32 random bytes, base64url. This string is shown exactly
    /// once and never stored; what lands in the file is <see cref="TokenHash"/> of it.
    /// </summary>
    public static string NewTokenSecret() =>
        TokenPrefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            .TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>
    /// A single SHA-256, and that is a decision rather than a shortcut. PBKDF2's 600,000
    /// iterations exist because a password is something a person chose - low-entropy, guessable,
    /// worth 50 ms to check <i>once per session</i>. A token is 256 bits out of the CSPRNG, which
    /// no amount of guessing reaches, and it is presented on <b>every request</b>: hashing it at
    /// password cost would spend 50 ms of CPU per API call, which on the wall's polling is a
    /// self-inflicted denial of service dressed as rigour.
    /// </summary>
    public static string TokenHash(string token) =>
        Convert.ToBase64String(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// Tighter than a username on purpose: a label travels in URLs (the revoke endpoint) and in
    /// other people's config files, so it is letters, digits, dot, dash and underscore only.
    /// </summary>
    public static List<string> ValidateTokenLabel(string label)
    {
        var problems = new List<string>();

        if (string.IsNullOrWhiteSpace(label)) problems.Add("a token needs a label - what it is for");
        else if (label.Length > 64) problems.Add("that label is too long (64 characters at most)");
        else if (label.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '-' or '_')))
            problems.Add("a label is letters, digits, dots, dashes and underscores only - it travels in URLs");

        return problems;
    }

    /// <summary>
    /// The account with this token added, replacing any existing token of the same label. The
    /// surfaces refuse a duplicate label out loud before calling this - a silent replace here is
    /// only the storage operation being idempotent, never the way a token gets rotated unnoticed.
    /// </summary>
    public static UserAccount WithToken(UserAccount account, ApiToken token) => account with
    {
        Tokens = account.Tokens
            .Where(t => !string.Equals(t.Label, token.Label, StringComparison.OrdinalIgnoreCase))
            .Append(token)
            .OrderBy(t => t.Label, StringComparer.OrdinalIgnoreCase)
            .ToList()
    };

    public static UserAccount WithoutToken(UserAccount account, string label) => account with
    {
        Tokens = account.Tokens
            .Where(t => !string.Equals(t.Label, label, StringComparison.OrdinalIgnoreCase))
            .ToList()
    };

    /// <summary>
    /// Checks a presented token against every account's tokens.
    ///
    /// <para>Lookup is by hash with <see cref="CryptographicOperations.FixedTimeEquals"/> per
    /// candidate, so an unknown token costs the same as a known one - the fleet holds a handful
    /// of tokens, not thousands, and the hash of the presented string is computed exactly once
    /// either way.</para>
    ///
    /// <para><b>The account's state is consulted here, at presentation time</b> - the same rule
    /// the cookie follows by checking the store on every request. A suspended account's tokens
    /// answer <see cref="TokenOutcome.AccountDisabled"/>, and a removed account's tokens went
    /// with it, so there is no such thing as a token that outlives who it belonged to.</para>
    /// </summary>
    public TokenResult VerifyToken(string presented)
    {
        if (string.IsNullOrEmpty(presented)) return new TokenResult(TokenOutcome.Unknown);

        var hash = System.Text.Encoding.UTF8.GetBytes(TokenHash(presented));

        foreach (var account in Accounts)
        foreach (var token in account.Tokens)
        {
            if (!CryptographicOperations.FixedTimeEquals(
                    hash, System.Text.Encoding.UTF8.GetBytes(token.Hash))) continue;

            return account.Disabled
                ? new TokenResult(TokenOutcome.AccountDisabled, account, token)
                : new TokenResult(TokenOutcome.Ok, account, token);
        }

        return new TokenResult(TokenOutcome.Unknown);
    }
}

/// <summary>
/// Whether it is safe for the web app to be listening where it is listening.
///
/// <para><b>The binding and the accounts are one decision.</b> <c>OpenTrueView.Web</c> has been bound
/// to loopback since it was written, because it edits where footage is written, lists the camera
/// inventory, takes camera passwords and can release a legal hold. Authentication is what makes it
/// safe to bind anywhere else - so the two must not be able to come apart, and the failure that
/// would let them is quiet and plausible: somebody adds <c>--urls http://0.0.0.0:5087</c> to reach
/// the wall from the leasing office, and it works, and nothing about a working page says that
/// nobody had created an account yet.</para>
///
/// <para>It lives in the recorder rather than in the web app for the reason everything else shared
/// does: it is a rule about this site, the self-test can drive it, and <c>users</c> can report on
/// it without starting a web server.</para>
/// </summary>
public static class WebExposure
{
    /// <summary>
    /// Reasons not to start at all. Empty means go ahead.
    ///
    /// <para>Loopback with no accounts is allowed, and is the first-run state: reaching loopback
    /// already means standing at this machine, which is strictly more power than any account here
    /// grants.</para>
    ///
    /// <para><paramref name="plainHttpAcknowledged"/> is <c>--insecure-http</c>, and it exists for
    /// one real case: something in front of this - a reverse proxy - is terminating TLS already,
    /// and the plain-HTTP hop is a loopback-shaped hop this code cannot see.</para>
    /// </summary>
    /// <para><paramref name="setupCodeArmed"/> is the web app saying a one-time setup code is in
    /// force (see <see cref="SetupCode"/>). With it, no accounts off loopback is allowed: the only
    /// things an unauthenticated caller can reach are the sign-in page and first-run setup, and
    /// setup demands the code. Plain HTTP is still refused, so the code never crosses in the clear.</para>
    public static List<string> Refusals(
        IEnumerable<string> urls, Users users, bool plainHttpAcknowledged = false, bool setupCodeArmed = false)
    {
        var refusals = new List<string>();
        var exposed = urls.Where(u => !IsLoopback(u)).ToList();

        if (exposed.Count == 0) return refusals;

        if (!users.Configured && setupCodeArmed && PlainHttp(exposed).Count == 0)
        {
            // Allowed: first run over the network, behind the setup code.
        }
        else if (!users.Configured)
            refusals.Add(
                $"Listening on {string.Join(", ", exposed)} with no accounts would put the camera " +
                "inventory, the storage settings and the legal holds on the network with nothing in " +
                "front of them.\n" +
                $"  Create the first administrator first:  {Executable.Probe} users add <name> admin");
        else if (!users.Accounts.Any(a => a is { Role: UserRole.Admin, Disabled: false }))
            refusals.Add("There is no enabled administrator, so nobody could fix a mistake made here.");

        // Plain HTTP off loopback was a warning until 2026-08-20, when it stopped needing to be
        // one. A start-up warning is read once by whoever typed the command and by nobody
        // afterwards, and a password that has crossed the network in the clear cannot be
        // un-crossed - the same shape as the export's gap refusal, and the same answer. What
        // changed is that the remedy became free: HTTPS here needs no certificate to be bought,
        // installed or decided on, because OpenTrueView makes its own.
        if (PlainHttp(exposed) is { Count: > 0 } clear && !plainHttpAcknowledged)
            refusals.Add(
                $"Listening on {string.Join(", ", clear)} means the sign-in password and the\n" +
                "  session cookie cross the property network in the clear, where anything on that\n" +
                "  switch can read them.\n" +
                "  Serve HTTPS instead - the certificate is made for you:  --urls https://0.0.0.0:5443\n" +
                $"  Check its fingerprint before trusting it:               {Executable.Probe} cert\n" +
                "  If something in front of this already terminates TLS:   --insecure-http");

        return refusals;
    }

    /// <summary>Worth saying, not worth refusing to start over.</summary>
    public static List<string> Warnings(IEnumerable<string> urls, Users users, bool plainHttpAcknowledged = false)
    {
        var warnings = new List<string>();
        var exposed = urls.Where(u => !IsLoopback(u)).ToList();

        if (exposed.Count == 0) return warnings;

        // Only reachable with --insecure-http, since otherwise this is a refusal. Said anyway,
        // because the flag is typed once and then lives in a service definition forever.
        if (plainHttpAcknowledged && PlainHttp(exposed) is { Count: > 0 } clear)
            warnings.Add($"Serving plain HTTP on {string.Join(", ", clear)} because --insecure-http was " +
                         "passed. That is only safe if something in front of this is terminating TLS; " +
                         "otherwise every sign-in is readable on the network.");

        if (users.Accounts.Any(a => a.MustChangePassword))
            warnings.Add($"{users.Accounts.Count(a => a.MustChangePassword)} account(s) are still on a " +
                         "password an administrator chose and their owner has never used.");

        return warnings;
    }

    /// <summary>Which of these listen on plain HTTP.</summary>
    public static List<string> PlainHttp(IEnumerable<string> urls) =>
        urls.Where(u => u.StartsWith("http://", StringComparison.OrdinalIgnoreCase)).ToList();

    /// <summary>Whether any of these asks for TLS, which is what makes a certificate needed.</summary>
    public static bool WantsHttps(IEnumerable<string> urls) =>
        urls.Any(u => u.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// Whether a listen URL is loopback.
    ///
    /// <para><b>Deliberately fails towards "exposed".</b> A URL this cannot parse, and a wildcard
    /// binding like <c>http://+:5087</c> or <c>http://*:5087</c> - which are exactly how somebody
    /// puts this on the network - are all treated as reachable. Being wrong in the other direction
    /// is the entire thing this exists to prevent.</para>
    /// </summary>
    public static bool IsLoopback(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return false;

        if (uri.Host is "localhost") return true;
        if (System.Net.IPAddress.TryParse(uri.Host, out var ip)) return System.Net.IPAddress.IsLoopback(ip);

        return false;
    }
}

/// <summary>
/// The rules of an API-only binding - a port that serves nothing but the token-checked API,
/// which is what the phone-app plan forwards at the router. The full site keeps its own
/// binding; this one exists so that what an internet scanner meets is not a sign-in form, a
/// first-run flow and a page tree to fingerprint, but a uniform empty 401 for everything it
/// has no token for.
///
/// <para><b>Bearer or nothing, and never a cookie.</b> A cookie is a browser's session,
/// obtained on the site binding, and honouring one here would quietly put the whole
/// cookie-authenticated surface on the exposed port after all. So the door requires a Bearer
/// credential that actually authenticated, and the four endpoints whose job is the cookie
/// itself - sign-in, sign-out, the password form and first-run setup - are refused even to a
/// valid token: an API binding never issues a cookie either.</para>
///
/// <para>Lives in the recorder like <see cref="WebExposure"/> and for the same reason: it is a
/// judgement, the self-test can drive every case of it, and the web app stays a caller rather
/// than a second implementation.</para>
/// </summary>
public static class ApiBinding
{
    /// <summary>
    /// The endpoints that exist to mint or manage a cookie session, refused on an API binding
    /// even to a valid token. Setup is loopback-gated anyway; it is in this list so the rule
    /// does not depend on that one staying true.
    /// </summary>
    public static readonly string[] CookieOnlyPaths =
        ["/api/session/signin", "/api/session/signin/code", "/api/session/signout", "/api/session/password", "/api/setup"];

    /// <summary>
    /// Whether a request on an API-only binding may proceed. Everything refused here is a
    /// uniform empty 401, so the answer never teaches a scanner which of the three rules it
    /// tripped.
    /// </summary>
    public static bool Allows(string path, bool bearerAuthenticated)
    {
        if (!bearerAuthenticated) return false;

        // /api and below, and never a lookalike like /apiary. Case-insensitive both ways:
        // routing matches paths case-insensitively, so /API/clips would otherwise slip past
        // this test and still reach an endpoint.
        if (!path.StartsWith("/api", StringComparison.OrdinalIgnoreCase)) return false;
        if (path.Length > 4 && path[4] != '/') return false;

        return !CookieOnlyPaths.Any(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Reasons the two lists of bindings cannot start together. A port in both would make one
    /// socket both the full site and the locked-down one, decided by whichever matched first -
    /// and a port this cannot be read from cannot be enforced at all, so unsure refuses.
    /// </summary>
    public static List<string> Refusals(IEnumerable<string> siteUrls, IEnumerable<string> apiUrls)
    {
        var refusals = new List<string>();
        var sitePorts = siteUrls.Select(WebServerInfo.PortOf).Where(p => p is not null).ToList();

        foreach (var url in apiUrls)
        {
            if (WebServerInfo.PortOf(url) is not { } port)
                refusals.Add($"--api-urls {url}: the port cannot be read from it, so the binding " +
                             "cannot be told apart from the full site's - which defeats the point.");
            else if (sitePorts.Contains(port))
                refusals.Add($"Port {port} is in both --urls and --api-urls. One socket cannot be " +
                             "both the full site and the API-only binding; give them different ports.");
        }

        return refusals;
    }
}

/// <summary>
/// Slows down guessing.
///
/// <para>A 50 ms hash is not by itself a defence: it allows something like twenty guesses a
/// second per core, which is thousands an hour against a password somebody chose. So failures
/// are counted per account and the delay grows - and it grows on the *account*, not on the
/// connection, because the web app sits behind loopback or a single LAN and every attempt looks
/// like it came from the same place.</para>
///
/// <para>The clock is injected, the same way <see cref="TriggerAudit"/>'s and
/// <see cref="Retention"/>'s are, so the self-test can drive an hour of lockout through it in a
/// millisecond rather than sleeping.</para>
/// </summary>
public sealed class SignInThrottle(Func<DateTimeOffset>? clock = null)
{
    /// <summary>Free attempts before any delay. Enough for a typo and a wrong keyboard layout.</summary>
    public const int Grace = 3;

    /// <summary>Where the doubling stops. Long enough to make guessing useless, short enough that
    /// locking a colleague out for the afternoon is not an available prank.</summary>
    public static readonly TimeSpan Ceiling = TimeSpan.FromMinutes(5);

    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.Now);
    private readonly Dictionary<string, (int Failures, DateTimeOffset Until)> _state = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    /// <summary>How long this name must wait, or null if it may try now.</summary>
    public TimeSpan? Blocked(string name)
    {
        lock (_gate)
        {
            if (!_state.TryGetValue(name, out var entry)) return null;

            var wait = entry.Until - _now();
            return wait > TimeSpan.Zero ? wait : null;
        }
    }

    public void Failed(string name)
    {
        lock (_gate)
        {
            var failures = (_state.TryGetValue(name, out var entry) ? entry.Failures : 0) + 1;

            var delay = failures <= Grace
                ? TimeSpan.Zero
                : TimeSpan.FromSeconds(Math.Min(Math.Pow(2, failures - Grace), Ceiling.TotalSeconds));

            _state[name] = (failures, _now() + delay);
        }
    }

    /// <summary>
    /// A correct password clears the count outright. Anything else means the person who owns the
    /// account is locked out by someone else's guessing, which turns the throttle into the attack.
    /// </summary>
    public void Succeeded(string name)
    {
        lock (_gate) _state.Remove(name);
    }

    /// <summary>Names currently serving a delay, for the health view.</summary>
    public IReadOnlyList<(string Name, TimeSpan Wait)> Locked()
    {
        lock (_gate)
            return _state.Where(kv => kv.Value.Until > _now())
                         .Select(kv => (kv.Key, kv.Value.Until - _now()))
                         .ToList();
    }
}

/// <summary>
/// Limits how fast one address can fail to sign in - the other axis of
/// <see cref="SignInThrottle"/>, built for the exposed port the phone-app plan needs. The
/// per-account throttle is deliberately blind to addresses (on a LAN every caller looks the
/// same), which leaves one attack it cannot see: the open internet's scanners spray one password
/// across many <i>names</i>, staying under every account's grace for ever. This counts the
/// failures where that attack is visible - per address.
///
/// <para><b>A window, not a counter, and a success clears nothing.</b> Both are deliberate
/// differences from the account throttle, and both come from what an address is. An address is
/// shared - a household NAT, a carrier's NAT above it - so a count that only ever grew would
/// ratchet a shared address towards lockout over weeks of ordinary typos; failures age out of a
/// rolling window instead. And a success must not clear the window, because an attacker who
/// knows one valid credential could use it to refill their allowance between sprays - the
/// mirror of the reason a success <i>does</i> clear the account throttle.</para>
///
/// <para><b>IPv6 is limited by /64, not by address.</b> Every v6 connection comes with a
/// subnet's worth of addresses for free, so a per-address limit on v6 limits nothing at
/// all.</para>
///
/// <para><b>Loopback is never limited.</b> Standing at this machine is already more power than
/// any account grants - and anything terminating TLS in front of this app makes every caller
/// loopback, at which point rate limiting is that proxy's job rather than a reason to lock the
/// whole site out on its behalf.</para>
///
/// <para><b>What it deliberately does not cover: token presentations.</b> A token is 256 bits
/// out of the CSPRNG - guessing is not merely slow, it does not finish - and the documented
/// failure there is a machine with a revoked token retrying for ever, usually from the same
/// address as every healthy phone behind the property NAT. An address limit fed by that loop
/// would turn one stale config into a site-wide lockout.</para>
/// </summary>
public sealed class AddressThrottle(Func<DateTimeOffset>? clock = null)
{
    /// <summary>
    /// Failed sign-ins one address may make per window before it is refused. Generous for
    /// people - a household would need this many typos in ten minutes - and a ceiling of a few
    /// thousand guesses a day for a scanner, against the hundreds of thousands it wants.
    /// </summary>
    public const int Grace = 20;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    /// <summary>
    /// The most addresses remembered at once, oldest-quiet evicted first - a scanner cycling
    /// source addresses must not be able to grow this dictionary without bound.
    /// </summary>
    internal const int MaxTracked = 4096;

    private readonly Func<DateTimeOffset> _now = clock ?? (() => DateTimeOffset.Now);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _state = new();
    private readonly Lock _gate = new();

    /// <summary>
    /// The bucket an address counts against, or null for one that is never limited. v4-mapped
    /// v6 is unmapped first, or the same caller would land in two buckets depending on how the
    /// socket spelt them.
    /// </summary>
    internal static string? KeyFor(System.Net.IPAddress? address)
    {
        if (address is null) return null;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (System.Net.IPAddress.IsLoopback(address)) return null;

        if (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
            return address.ToString();

        var bytes = address.GetAddressBytes();
        for (var i = 8; i < 16; i++) bytes[i] = 0;
        return new System.Net.IPAddress(bytes) + "/64";
    }

    /// <summary>How long this address must wait before another attempt, or null for try now.</summary>
    public TimeSpan? Blocked(System.Net.IPAddress? address)
    {
        if (KeyFor(address) is not { } key) return null;

        lock (_gate)
        {
            if (!_state.TryGetValue(key, out var failures)) return null;

            Prune(key, failures);
            if (failures.Count < Grace) return null;

            // Full window: the wait is until the oldest failure ages out of it.
            return failures.Peek() + Window - _now();
        }
    }

    public void Failed(System.Net.IPAddress? address)
    {
        if (KeyFor(address) is not { } key) return;

        lock (_gate)
        {
            if (!_state.TryGetValue(key, out var failures))
            {
                if (_state.Count >= MaxTracked) EvictQuietest();
                _state[key] = failures = new Queue<DateTimeOffset>();
            }

            Prune(key, failures);
            failures.Enqueue(_now());
            _state[key] = failures;
        }
    }

    /// <summary>Addresses currently refused, for a health view and the self-test.</summary>
    public int TrackedCount { get { lock (_gate) return _state.Count; } }

    private void Prune(string key, Queue<DateTimeOffset> failures)
    {
        var cutoff = _now() - Window;
        while (failures.Count > 0 && failures.Peek() < cutoff) failures.Dequeue();
        if (failures.Count == 0) _state.Remove(key);
    }

    private void EvictQuietest()
    {
        string? quietest = null;
        var oldest = DateTimeOffset.MaxValue;
        foreach (var (key, failures) in _state)
        {
            var newest = failures.Count > 0 ? failures.Last() : DateTimeOffset.MinValue;
            if (newest < oldest) { oldest = newest; quietest = key; }
        }
        if (quietest is not null) _state.Remove(quietest);
    }
}

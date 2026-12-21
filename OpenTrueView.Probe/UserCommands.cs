namespace OpenTrueView.Probe;

/// <summary>
/// The <c>users</c> verb.
///
/// <para><b>Why the command line can do all of this.</b> Every other shared implementation here
/// exists so the page and the CLI cannot drift. This one has a second reason: the web app is the
/// thing being protected, so it cannot be the only way to manage the protection. Locking out the
/// last administrator, or losing the password to it, must be recoverable by somebody standing at
/// the machine - and standing at the machine is already more power than any account grants.</para>
/// </summary>
public static class UserCommands
{
    public static void Usage()
    {
        Console.WriteLine("""
          users [--path]                       who can sign in to the web app, and as what
          users add <name> [viewer|operator|admin]   create an account  [--password-env VAR]
          users passwd <name>                  set a password  [--must-change] [--password-env VAR]
          users role <name> <viewer|operator|admin>  change what an account may do
          users disable <name> | users enable <name>   suspend an account without deleting it
          users remove <name>                  delete an account
          users token add <name> <label> [viewer|operator|admin]
                                               issue an API token for a caller that is not a
                                               browser - shown once, never stored
          users token revoke <name> <label>    refuse it from now on
          users tokens                         every token, and what each is capped at
          users 2fa <name> --reset             take an authenticator off an account - for a
                                               lost phone. They add a new one at their next
                                               sign-in if the site requires it
          users policy [off|optional|admins|everyone] [--exempt-this-machine on|off]
                                               who must give an authenticator code at sign-in
        """);
    }

    public static int Run(string[] args)
    {
        var verb = args.Length > 1 && !args[1].StartsWith('-') ? args[1].ToLowerInvariant() : "list";
        var name = args.Length > 2 && !args[2].StartsWith('-') ? args[2] : null;

        return verb switch
        {
            "list" => List(args),
            "add" => Add(name, args),
            "passwd" or "password" => Passwd(name, args),
            "role" => Role(name, args.Length > 3 ? args[3] : null),
            "disable" => SetDisabled(name, true),
            "enable" => SetDisabled(name, false),
            "remove" or "delete" or "rm" => Remove(name),
            "token" or "tokens" => Token(args),
            "2fa" or "authenticator" => TwoStep(name, args),
            "policy" => Policy(args),
            _ => Unknown(verb)
        };
    }

    private static int Unknown(string verb)
    {
        Console.Error.WriteLine($"Unknown users command '{verb}'.\n");
        Usage();
        return 2;
    }

    // ------------------------------------------------------------------ list

    private static int List(string[] args)
    {
        var path = Users.ResolvePath();

        if (args.Contains("--path"))
        {
            Console.WriteLine(path);
            return 0;
        }

        var users = Users.Load();

        Console.WriteLine($"{path}\n");

        if (users.Accounts.Count == 0)
        {
            Console.WriteLine("  No accounts.\n");
            Console.WriteLine("Until one exists the web app runs on loopback only, and offers to create");
            Console.WriteLine("the first administrator to whoever opens it - which is safe exactly because");
            Console.WriteLine("reaching loopback already means standing at this machine.\n");
            Console.WriteLine("  users add <name> admin");
            return 0;
        }

        var width = Math.Max(8, users.Accounts.Max(a => a.Name.Length));

        Console.WriteLine($"  {"name".PadRight(width)}  role      last signed in       note");
        Console.WriteLine($"  {new string('-', width)}  --------  -------------------  ----");

        foreach (var a in users.Accounts.OrderByDescending(a => a.Role).ThenBy(a => a.Name))
        {
            var note = a.Disabled ? "suspended"
                : a.MustChangePassword ? "must choose their own password"
                : a.LastSignIn is null ? "never used"
                : "";
            if (a.Authenticator is not null)
                note = (note.Length > 0 ? note + ", " : "") + $"authenticator ({a.Authenticator.Recovery.Count} recovery left)";

            Console.WriteLine($"  {a.Name.PadRight(width)}  {a.Role.ToString().ToLowerInvariant().PadRight(8)}  " +
                              $"{(a.LastSignIn?.LocalDateTime.ToString("yyyy-MM-dd HH:mm") ?? "-"),-19}  {note}");
        }

        var warnings = users.Warnings(path);
        if (warnings.Count > 0)
        {
            Console.WriteLine();
            foreach (var w in warnings) Console.WriteLine($"  !  {w}");
        }

        Console.WriteLine($"\n  authenticator codes at sign-in: {SecondStep.Describe(users.SignInPolicy.Level)}" +
                          (users.SignInPolicy.ExemptThisMachine ? "; never asked at this machine" : ""));

        Console.WriteLine("\n  viewer    the wall, the archive, the review timeline");
        Console.WriteLine("  operator  and legal holds, and the health checks that touch the fleet");
        Console.WriteLine("  admin     and storage, cameras, camera passwords, encoders, and these accounts");
        return 0;
    }

    // ------------------------------------------------------------------ add

    private static int Add(string? name, string[] args)
    {
        if (name is null) return Missing("users add <name> [viewer|operator|admin]");

        var users = Users.Load();

        if (users.Find(name) is not null)
        {
            Console.Error.WriteLine($"'{name}' already exists. Use 'users passwd {name}' or 'users role {name} ...'.");
            return 1;
        }

        foreach (var problem in Users.ValidateName(name)) Console.Error.WriteLine($"ERROR: {problem}");
        if (Users.ValidateName(name).Count > 0) return 1;

        if (ParseRole(args.Length > 3 ? args[3] : null) is not { } role)
        {
            // The first account has to be an admin or nobody can ever create one.
            role = users.Accounts.Any(a => a.Role == UserRole.Admin) ? UserRole.Viewer : UserRole.Admin;
        }

        if (role != UserRole.Admin && !users.Accounts.Any(a => a is { Role: UserRole.Admin, Disabled: false }))
        {
            Console.Error.WriteLine("The first account has to be an administrator, or nothing can ever be changed.");
            return 1;
        }

        if (ReadPassword(args, name, confirm: true) is not { } password) return 1;

        var mustChange = args.Contains("--must-change");
        users.With(Users.Create(name, password, role, mustChange)).Save();
        EventLog.Write(EventLog.AccountCreated, Actor.AtTheConsole(), name, $"as {role.ToString().ToLowerInvariant()}");

        Console.WriteLine($"Created '{name}' as {role.ToString().ToLowerInvariant()}.");
        if (mustChange) Console.WriteLine("They will be asked to choose their own password at first sign-in.");

        Console.WriteLine($"\n  {Users.ResolvePath()}");
        return 0;
    }

    // ------------------------------------------------------------------ passwd

    private static int Passwd(string? name, string[] args)
    {
        if (name is null) return Missing("users passwd <name>");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        if (ReadPassword(args, name, confirm: true) is not { } password) return 1;

        users.With(Users.WithPassword(account, password, args.Contains("--must-change"))).Save();
        EventLog.Write(EventLog.PasswordChanged, Actor.AtTheConsole(), name, "set at the console - every session it had open is now signed out");

        Console.WriteLine($"Password set for '{name}'.");
        Console.WriteLine("Every session that account had open is signed out.");
        return 0;
    }

    // ------------------------------------------------------------------ role, disable, remove

    private static int Role(string? name, string? roleArg)
    {
        if (name is null || roleArg is null) return Missing("users role <name> <viewer|operator|admin>");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        if (ParseRole(roleArg) is not { } role)
        {
            Console.Error.WriteLine($"'{roleArg}' is not a role. Use viewer, operator or admin.");
            return 1;
        }

        if (LastAdminRefusal(users, account, role != UserRole.Admin ? "demote" : null) is { } refusal)
            return refusal;

        users.With(Users.WithRole(account, role)).Save();

        if (account.Role != role)
            EventLog.Write(EventLog.AccountRoleChanged, Actor.AtTheConsole(), name,
                $"{account.Role.ToString().ToLowerInvariant()} -> {role.ToString().ToLowerInvariant()}");

        Console.WriteLine($"'{name}' is now {role.ToString().ToLowerInvariant()}.");
        if (account.Role != role) Console.WriteLine("It takes effect on their next click - they are not signed out.");
        return 0;
    }

    // ------------------------------------------------------------------ the second step

    /// <summary>
    /// The way back for a lost phone, from the console - which is the point of having it here:
    /// an administrator who lost theirs cannot reach the page that would reset it.
    /// </summary>
    private static int TwoStep(string? name, string[] args)
    {
        if (name is null || !args.Contains("--reset")) return Missing("users 2fa <name> --reset");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        if (account.Authenticator is null)
        {
            Console.WriteLine($"'{account.Name}' has no authenticator - nothing to reset.");
            return 0;
        }

        users.WithAuthenticator(account.Name, null).Save();
        EventLog.Write(EventLog.SecondStepRemoved, Actor.AtTheConsole(), account.Name,
            "reset at the console - the account adds a new one at its next sign-in if the site requires it");

        Console.WriteLine($"'{account.Name}' has no authenticator now. " +
            (SecondStep.Required(users.SignInPolicy, account with { Authenticator = null }, false)
                ? "This site requires one, so they will be shown a QR code to add a new one at their next sign-in."
                : "Their password alone signs them in until they add a new one from their name in the top bar."));
        return 0;
    }

    private static int Policy(string[] args)
    {
        var users = Users.Load();
        var before = users.SignInPolicy;
        var level = before.Level;
        var exempt = before.ExemptThisMachine;
        var changed = false;

        if (args.Length > 2 && !args[2].StartsWith('-'))
        {
            if (!Enum.TryParse(args[2], ignoreCase: true, out level))
            {
                Console.Error.WriteLine("ERROR: the level is off, optional, admins or everyone.");
                return 2;
            }
            changed = true;
        }

        var flag = Array.FindIndex(args, a => a.Equals("--exempt-this-machine", StringComparison.OrdinalIgnoreCase));
        if (flag >= 0)
        {
            if (flag + 1 >= args.Length || args[flag + 1].ToLowerInvariant() is not ("on" or "off"))
            {
                Console.Error.WriteLine("ERROR: --exempt-this-machine takes on or off.");
                return 2;
            }
            exempt = args[flag + 1].Equals("on", StringComparison.OrdinalIgnoreCase);
            changed = true;
        }

        if (changed)
        {
            var policy = new SecondStepPolicy { Level = level, ExemptThisMachine = exempt };
            users.WithSignInPolicy(policy).Save();
            EventLog.Write(EventLog.SignInPolicyChanged, Actor.AtTheConsole(), level.ToString().ToLowerInvariant(),
                $"{SecondStep.Describe(level)}; this machine {(exempt ? "exempt" : "not exempt")}" +
                $" - was {before.Level.ToString().ToLowerInvariant()}");
        }

        Console.WriteLine($"Authenticator codes at sign-in: {SecondStep.Describe(level)}" +
                          (exempt ? "; never asked at this machine." : "."));

        var missing = users.Accounts
            .Where(a => !a.Disabled && a.Authenticator is null &&
                        SecondStep.Required(new SecondStepPolicy { Level = level }, a, false))
            .Select(a => a.Name).ToList();
        if (missing.Count > 0)
            Console.WriteLine($"  {missing.Count} account(s) must add one and have not yet - they are shown a QR " +
                              $"code at their next sign-in: {string.Join(", ", missing)}");
        return 0;
    }

    private static int SetDisabled(string? name, bool disabled)
    {
        if (name is null) return Missing(disabled ? "users disable <name>" : "users enable <name>");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        if (disabled && LastAdminRefusal(users, account, "suspend") is { } refusal) return refusal;

        users.With(Users.WithDisabled(account, disabled)).Save();

        if (account.Disabled != disabled)
            EventLog.Write(disabled ? EventLog.AccountDisabled : EventLog.AccountEnabled,
                Actor.AtTheConsole(), name);

        Console.WriteLine(disabled
            ? $"'{name}' is suspended. Its record - including any legal holds it placed - is kept."
            : $"'{name}' can sign in again.");
        return 0;
    }

    private static int Remove(string? name)
    {
        if (name is null) return Missing("users remove <name>");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        if (LastAdminRefusal(users, account, "remove") is { } refusal) return refusal;

        users.Without(name).Save();

        EventLog.Write(EventLog.AccountRemoved, Actor.AtTheConsole(), account.Name,
            $"was {account.Role.ToString().ToLowerInvariant()}; holds it placed still name it");

        Console.WriteLine($"Removed '{name}'.");
        Console.WriteLine("Note that legal holds it placed still name it, and still protect their footage.");
        Console.WriteLine("'users disable' keeps the account's record if that matters.");
        return 0;
    }

    // ------------------------------------------------------------------ api tokens

    /// <summary>
    /// Standing credentials for callers that are not browsers - the phone app, Home Assistant, a
    /// script. See <see cref="ApiToken"/> for the model; what belongs here is only that the token
    /// is printed exactly once, to the console, which is the same trust boundary every camera
    /// password already crosses at a masked prompt.
    /// </summary>
    private static int Token(string[] args)
    {
        var sub = args.Length > 2 ? args[2].ToLowerInvariant() : "list";

        return sub switch
        {
            "list" => TokenList(),
            "add" or "issue" => TokenAdd(
                args.Length > 3 ? args[3] : null,
                args.Length > 4 ? args[4] : null,
                args.Length > 5 ? args[5] : null),
            "revoke" or "remove" or "rm" => TokenRevoke(
                args.Length > 3 ? args[3] : null,
                args.Length > 4 ? args[4] : null),
            _ => Unknown($"token {sub}")
        };
    }

    private static int TokenList()
    {
        var users = Users.Load();
        var rows = users.Accounts
            .SelectMany(a => a.Tokens.Select(t => (Account: a, Token: t)))
            .OrderBy(r => r.Account.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Token.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (rows.Count == 0)
        {
            Console.WriteLine("No API tokens. Issue one with:  users token add <name> <label> [role]");
            return 0;
        }

        Console.WriteLine("  account         label                 acts as   issued            by");
        Console.WriteLine("  --------------  --------------------  --------  ----------------  --");

        foreach (var (account, token) in rows)
        {
            // The effective role, not the cap - "what can this credential do right now" is the
            // question a listing answers, and the cap can exceed the account it belongs to.
            var effective = (UserRole)Math.Min((int)token.Role, (int)account.Role);
            var acts = effective.ToString().ToLowerInvariant()
                       + (effective != token.Role ? "*" : "")
                       + (account.Disabled ? " (suspended)" : "");

            Console.WriteLine($"  {account.Name,-14}  {token.Label,-20}  {acts,-8}  " +
                              $"{token.Created.LocalDateTime:yyyy-MM-dd HH:mm}  {token.CreatedBy}");
        }

        if (rows.Any(r => (UserRole)Math.Min((int)r.Token.Role, (int)r.Account.Role) != r.Token.Role))
            Console.WriteLine("\n  * capped higher than its account's role, so it acts as the account's");

        return 0;
    }

    private static int TokenAdd(string? name, string? label, string? roleArg)
    {
        if (name is null || label is null)
            return Missing("users token add <name> <label> [viewer|operator|admin]");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        var problems = Users.ValidateTokenLabel(label);
        foreach (var problem in problems) Console.Error.WriteLine($"ERROR: {problem}");
        if (problems.Count > 0) return 1;

        var role = UserRole.Viewer;
        if (roleArg is not null)
        {
            if (ParseRole(roleArg) is not { } parsed)
            {
                Console.Error.WriteLine($"'{roleArg}' is not a role. Use viewer, operator or admin.");
                return 1;
            }
            role = parsed;
        }

        // Refused rather than replaced: reissuing under an existing label would silently kill
        // the old credential, and whatever still presents it starts failing with nothing
        // anywhere to say why.
        if (account.Tokens.Any(t => string.Equals(t.Label, label, StringComparison.OrdinalIgnoreCase)))
        {
            Console.Error.WriteLine($"'{name}' already has a token labelled '{label}'. Revoke it first:");
            Console.Error.WriteLine($"  users token revoke {name} {label}");
            return 1;
        }

        var secret = Users.NewTokenSecret();
        var token = new ApiToken
        {
            Label = label,
            Hash = Users.TokenHash(secret),
            Role = role,
            Created = DateTimeOffset.Now,
            CreatedBy = "(console)"
        };

        users.With(Users.WithToken(account, token)).Save();
        SiteEvents.TokenIssued(Actor.AtTheConsole(), account.Name, token);

        Console.WriteLine($"Issued for '{account.Name}', capped at {role.ToString().ToLowerInvariant()}:\n");
        Console.WriteLine($"  {secret}\n");
        Console.WriteLine("Shown once - only its hash is stored. The caller sends it as:");
        Console.WriteLine($"  Authorization: Bearer {Users.TokenPrefix}...");

        if (role > account.Role)
            Console.WriteLine($"\n! '{account.Name}' is {account.Role.ToString().ToLowerInvariant()}, so this " +
                              $"token acts as {account.Role.ToString().ToLowerInvariant()} until the account " +
                              "is promoted - a token never outranks its account.");

        return 0;
    }

    private static int TokenRevoke(string? name, string? label)
    {
        if (name is null || label is null) return Missing("users token revoke <name> <label>");

        var users = Users.Load();
        if (users.Find(name) is not { } account) return NoSuch(name);

        // Read before revoking - what the revocation undid goes into the log, and the moment the
        // token leaves the store that answer is gone. Same rule as a hold release.
        if (account.Tokens.FirstOrDefault(t =>
                string.Equals(t.Label, label, StringComparison.OrdinalIgnoreCase)) is not { } token)
        {
            Console.Error.WriteLine($"'{name}' has no token labelled '{label}'. Try 'users tokens'.");
            return 1;
        }

        users.With(Users.WithoutToken(account, label)).Save();
        SiteEvents.TokenRevoked(Actor.AtTheConsole(), account.Name, token);

        Console.WriteLine($"Revoked '{label}' from '{account.Name}'.");
        Console.WriteLine("Anything still presenting it is refused from its next request.");
        return 0;
    }

    /// <summary>
    /// Refuses to leave the site with no way in. The CLI could recover from that - it is how this
    /// verb exists at all - but doing it by accident from a settings page, on a machine somebody
    /// may not have physical access to, is not a mistake worth allowing.
    /// </summary>
    private static int? LastAdminRefusal(Users users, UserAccount account, string? verb)
    {
        if (verb is null || account.Role != UserRole.Admin) return null;

        var others = users.Accounts.Count(a =>
            a is { Role: UserRole.Admin, Disabled: false } &&
            !string.Equals(a.Name, account.Name, StringComparison.OrdinalIgnoreCase));

        if (others > 0) return null;

        Console.Error.WriteLine($"'{account.Name}' is the only administrator left, so it cannot be {verb}d.");
        Console.Error.WriteLine("Create another administrator first.");
        return 1;
    }

    // ------------------------------------------------------------------ shared

    private static UserRole? ParseRole(string? value) => value?.ToLowerInvariant() switch
    {
        "viewer" or "view" or "read" => UserRole.Viewer,
        "operator" or "op" => UserRole.Operator,
        "admin" or "administrator" => UserRole.Admin,
        _ => null
    };

    /// <summary>
    /// From <c>--password-env VAR</c> or a masked prompt, and never from argv - the same rule the
    /// camera passwords already follow, for the same reason: the process list is world-readable.
    /// </summary>
    private static string? ReadPassword(string[] args, string name, bool confirm)
    {
        var index = Array.IndexOf(args, "--password-env");

        if (index >= 0 && args.Length > index + 1)
        {
            var variable = args[index + 1];
            var value = Environment.GetEnvironmentVariable(variable);

            if (string.IsNullOrEmpty(value))
            {
                Console.Error.WriteLine($"The environment variable '{variable}' is empty or unset.");
                return null;
            }

            return Check(value, name);
        }

        var password = Credentials.PromptMasked($"Password for {name}: ");

        if (confirm && Credentials.PromptMasked("Again: ") != password)
        {
            Console.Error.WriteLine("Those did not match.");
            return null;
        }

        return Check(password, name);
    }

    private static string? Check(string password, string name)
    {
        var problems = Users.ValidatePassword(password, name);
        if (problems.Count == 0) return password;

        foreach (var problem in problems) Console.Error.WriteLine($"ERROR: {problem}");
        return null;
    }

    private static int Missing(string usage)
    {
        Console.Error.WriteLine($"Usage: {usage}");
        return 2;
    }

    private static int NoSuch(string name)
    {
        Console.Error.WriteLine($"No account called '{name}'. Try 'users'.");
        return 1;
    }
}

using System.Security.Cryptography;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// The second sign-in step: a six-digit code from an authenticator app (RFC 6238, the same thing
/// Google Authenticator, Microsoft Authenticator, 1Password and Bitwarden all speak), and a set of
/// one-time recovery codes for the day the phone is lost.
///
/// <para><b>Why it exists.</b> Until this a password was the whole of a sign-in, which is fine on
/// loopback and over a VPN and is not fine once a router forwards the site to the internet: a
/// botnet brings as many addresses as the address throttle can count, and most break-ins do not
/// guess at all - they use a password leaked from somewhere else. A code from a phone means a
/// stolen password alone gets nobody in.</para>
///
/// <para><b>Each site picks its own level</b> (<see cref="SecondStepLevel"/>), and that is the
/// point rather than a concession: a site on loopback and Tailscale has nothing to gain from it,
/// and a site whose admin pages are port-forwarded has everything to gain. Nothing here phones out
/// - the codes are worked out from a shared secret and this machine's clock.</para>
/// </summary>
public static class SecondStep
{
    /// <summary>RFC 6238 defaults, and the only values every authenticator app accepts.</summary>
    public const int Digits = 6;
    public static readonly TimeSpan Period = TimeSpan.FromSeconds(30);

    /// <summary>One period either side of now: a phone a few seconds out, or a code typed as it
    /// rolled over, still works. Wider would hand a code-guesser more targets for nothing.</summary>
    public const int Window = 1;

    public const int RecoveryCount = 10;

    /// <summary>The name an authenticator app shows above the code.</summary>
    public const string Issuer = "Open True View";

    // ------------------------------------------------------------------ secrets

    /// <summary>160 random bits, the size RFC 4226 recommends, as base32 for the app.</summary>
    public static string NewSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    /// <summary>
    /// What a phone's camera scans. The account name goes in the label so an app holding several
    /// sites can tell them apart; the site name, when there is one, so two sites' "admin" differ.
    /// </summary>
    public static string OtpauthUri(string secret, string account, string? site = null)
    {
        var label = Uri.EscapeDataString(string.IsNullOrWhiteSpace(site) ? account : $"{site}:{account}");
        return $"otpauth://totp/{Uri.EscapeDataString(Issuer)}:{label}?secret={secret}" +
               $"&issuer={Uri.EscapeDataString(Issuer)}&algorithm=SHA1&digits={Digits}&period={(int)Period.TotalSeconds}";
    }

    // ------------------------------------------------------------------ codes

    public static long StepAt(DateTimeOffset when) =>
        when.ToUnixTimeSeconds() / (long)Period.TotalSeconds;

    /// <summary>The code for one 30-second step. RFC 4226's dynamic truncation, unchanged.</summary>
    public static string CodeAt(string secret, long step)
    {
        var key = FromBase32(secret);
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);

        var mac = HMACSHA1.HashData(key, counter);
        var offset = mac[^1] & 0x0F;
        var binary = ((mac[offset] & 0x7F) << 24) | (mac[offset + 1] << 16) |
                     (mac[offset + 2] << 8) | mac[offset + 3];

        return (binary % 1_000_000).ToString("D6");
    }

    /// <summary>
    /// The step a typed code belongs to, or null if it is not a code at all.
    ///
    /// <para><b>A step already used is refused</b>, which is what <paramref name="lastUsed"/> is
    /// for: a code read over somebody's shoulder, or lifted off the wire, is good for thirty
    /// seconds and must not be good twice. Compared in constant time, the same as a token.</para>
    /// </summary>
    public static long? Verify(string secret, string? typed, DateTimeOffset now, long? lastUsed)
    {
        var code = new string((typed ?? "").Where(char.IsDigit).ToArray());
        if (code.Length != Digits) return null;

        var here = StepAt(now);
        long? found = null;

        for (var step = here - Window; step <= here + Window; step++)
        {
            if (lastUsed is { } used && step <= used) continue;

            if (CryptographicOperations.FixedTimeEquals(
                    Encoding.ASCII.GetBytes(CodeAt(secret, step)), Encoding.ASCII.GetBytes(code)))
                found ??= step;
        }

        return found;
    }

    // ------------------------------------------------------------------ recovery

    /// <summary>
    /// Ten one-time codes, shown once and kept only as hashes. Two groups of five from an alphabet
    /// without 0/O, 1/I/L, so a code copied off paper is a code that works.
    /// </summary>
    public static List<string> NewRecoveryCodes()
    {
        const string alphabet = "23456789ABCDEFGHJKMNPQRSTUVWXYZ";
        var codes = new List<string>();
        for (var i = 0; i < RecoveryCount; i++)
        {
            var chars = RandomNumberGenerator.GetItems<char>(alphabet, 10);
            codes.Add($"{new string(chars, 0, 5)}-{new string(chars, 5, 5)}");
        }
        return codes;
    }

    /// <summary>The same hash a token gets, for the same reason: fifty random bits are not a
    /// password to stretch, and only the hash is kept.</summary>
    public static string HashRecovery(string code) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(NormaliseRecovery(code))));

    public static string NormaliseRecovery(string? code) =>
        new string((code ?? "").ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray());

    /// <summary>Whether something typed is shaped like a recovery code rather than a six-digit one.</summary>
    public static bool LooksLikeRecovery(string? typed) => NormaliseRecovery(typed).Length == 10;

    // ------------------------------------------------------------------ base32

    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = (buffer << 8) | b;
            bits += 8;
            while (bits >= 5)
            {
                sb.Append(Alphabet[(buffer >> (bits - 5)) & 31]);
                bits -= 5;
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var clean = text.ToUpperInvariant().Where(c => c != '=' && c != ' ' && c != '-').ToArray();
        var output = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in clean)
        {
            var value = Alphabet.IndexOf(c);
            if (value < 0) throw new FormatException($"'{c}' is not base32");
            buffer = (buffer << 5) | value;
            bits += 5;
            if (bits >= 8)
            {
                output.Add((byte)((buffer >> (bits - 8)) & 0xFF));
                bits -= 8;
            }
        }
        return output.ToArray();
    }

    // ------------------------------------------------------------------ who must

    /// <summary>
    /// Whether this account must give a code to sign in here. A site's level, then this machine's
    /// exemption if the site chose one - standing at this machine is already more than any account
    /// grants, and it is the way back in for an administrator who lost their phone.
    /// </summary>
    public static bool Required(SecondStepPolicy policy, UserAccount account, bool atThisMachine)
    {
        if (atThisMachine && policy.ExemptThisMachine) return false;

        // Anyone who turned it on for themselves is asked, whatever the site's level: switching it
        // on and then not being asked would be a promise this made and did not keep.
        if (account.Authenticator is not null) return true;

        return policy.Level switch
        {
            SecondStepLevel.Everyone => true,
            SecondStepLevel.Admins => account.Role == UserRole.Admin,
            _ => false
        };
    }

    public static string Describe(SecondStepLevel level) => level switch
    {
        SecondStepLevel.Off => "off - nobody is offered it",
        SecondStepLevel.Optional => "optional - each person may turn it on for their own account",
        SecondStepLevel.Admins => "required for administrators, optional for everyone else",
        SecondStepLevel.Everyone => "required for every account",
        _ => level.ToString()
    };
}

/// <summary>Who must give a code at sign-in. Each site picks; the default changes nothing.</summary>
public enum SecondStepLevel
{
    /// <summary>Not offered. An account that already has an authenticator is still asked for it.</summary>
    Off,

    /// <summary>The default: anybody may turn it on for themselves; nobody has to.</summary>
    Optional,

    /// <summary>Administrators must, because an administrator's password is the site.</summary>
    Admins,

    Everyone
}

/// <summary>The site's choice, kept in users.json beside the accounts it governs - not in
/// opentrueview.json, which is copied between machines and pasted into support tickets.</summary>
public sealed record SecondStepPolicy
{
    public SecondStepLevel Level { get; init; } = SecondStepLevel.Optional;

    /// <summary>Signing in at this machine itself (loopback) never asks for a code. Off by
    /// default; a site that turns it on keeps a way back in for somebody who lost their phone.</summary>
    public bool ExemptThisMachine { get; init; }
}

/// <summary>One account's authenticator: its secret, sealed the way a camera password is, the
/// last step used (so no code works twice), and the hashes of its unused recovery codes.</summary>
public sealed record Authenticator
{
    public Secret Secret { get; init; } = Secret.Plain("");
    public DateTimeOffset Since { get; init; }
    public long? LastStep { get; init; }
    public List<string> Recovery { get; init; } = [];
}

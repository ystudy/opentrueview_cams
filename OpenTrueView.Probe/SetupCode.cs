using System.Security.Cryptography;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// The one-time code that lets the first administrator be created from another computer.
///
/// <para><b>Why it exists.</b> The first account used to be creatable only from this machine's
/// own loopback, which is sound and is useless on the install this product most needs to suit:
/// a headless Linux box with no browser on it. The person installing it has a console, and
/// whatever the installer prints there; the property network has neither. So the code is made
/// here, printed to that console and the service log, and stored beside the accounts readable by
/// the service account only - which is the same set of people who could already run
/// <c>users add</c>. Having the code proves you are one of them, without standing at the
/// machine.</para>
///
/// <para><b>What it does not change.</b> It only works while there are no accounts at all, it
/// is deleted the moment the first administrator exists, failures count against the caller's
/// address like a failed sign-in, and the web app still refuses plain HTTP off loopback - so the
/// code and the password that follows it never cross the network in the clear.</para>
///
/// <para>Ten characters from a 31-symbol alphabet that drops the look-alikes (0/O, 1/I/L), about
/// 49 bits, against an address throttle measured in attempts per quarter hour.</para>
/// </summary>
public static class SetupCode
{
    private const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    private const int Length = 10;

    /// <summary>Beside the accounts it unlocks.</summary>
    public static string Path() =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Users.ResolvePath()) ?? ".", "setup-code");

    /// <summary>The code on disk, or null when there is none.</summary>
    public static string? Read(string? path = null)
    {
        try
        {
            var file = path ?? Path();
            return File.Exists(file) ? Normalise(File.ReadAllText(file)) is { Length: Length } code ? code : null : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The current code, made if there is none. Kept across restarts on purpose: an installer
    /// that printed it, then a service restart, must not leave the person holding a dead code.
    /// </summary>
    public static string Ensure(string? path = null)
    {
        var file = path ?? Path();
        if (Read(file) is { } existing) return existing;

        var code = new string(Enumerable.Range(0, Length)
            .Select(_ => Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]).ToArray());

        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(file)!);
        var options = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        using (var stream = new FileStream(file, options))
            stream.Write(Encoding.ASCII.GetBytes(Format(code) + "\n"));
        SecureFile.Harden(file);
        return code;
    }

    /// <summary>Whether <paramref name="typed"/> is the current code. Constant-time.</summary>
    public static bool Matches(string? typed, string? path = null)
    {
        if (Read(path) is not { } code || typed is null) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(Normalise(typed)), Encoding.ASCII.GetBytes(code));
    }

    /// <summary>Spent: called once the first administrator exists.</summary>
    public static void Clear(string? path = null)
    {
        try { File.Delete(path ?? Path()); } catch { }
    }

    /// <summary>Shown in two halves, because a ten-character run is hard to read back.</summary>
    public static string Format(string code) =>
        code.Length == Length ? $"{code[..5]}-{code[5..]}" : code;

    /// <summary>
    /// The addresses somebody on the property network would actually type. A wildcard binding
    /// (<c>0.0.0.0</c>, <c>*</c>, <c>+</c>, <c>[::]</c>) is not an address anyone can open, so it
    /// is expanded to this machine's own private IPv4 addresses; loopback bindings are left out,
    /// because the person reading this is usually not at this machine.
    /// </summary>
    public static List<string> OpenAt(IEnumerable<string> listenUrls)
    {
        // Best effort: a sandbox that forbids netlink makes listing addresses throw, and a banner
        // must never be the reason the web app fails to start. No addresses is still a banner.
        List<string> mine;
        try { mine = CameraFinder.LocalSubnets().Select(s => s.Address.ToString()).ToList(); }
        catch { mine = []; }
        var result = new List<string>();

        foreach (var url in listenUrls)
        {
            if (WebExposure.IsLoopback(url)) continue;

            var match = System.Text.RegularExpressions.Regex.Match(url, @"^(https?)://(\[[^\]]*\]|[^:/]+)(?::(\d+))?");
            if (!match.Success) continue;

            var (scheme, host, port) = (match.Groups[1].Value, match.Groups[2].Value, match.Groups[3].Value);
            var suffix = port.Length > 0 ? $":{port}" : "";

            if (host is "0.0.0.0" or "*" or "+" or "[::]")
                result.AddRange(mine.Select(ip => $"{scheme}://{ip}{suffix}"));
            else
                result.Add($"{scheme}://{host}{suffix}");
        }

        return result.Distinct().ToList();
    }

    /// <summary>What the web app prints on start, and what the installer repeats.</summary>
    public static string Banner(IEnumerable<string> listenUrls, string code)
    {
        var urls = OpenAt(listenUrls);
        var lines = new List<string>
        {
            "",
            "  ============================================================",
            "   Open True View is ready to set up.",
            "",
            urls.Count > 0
                ? "   From any computer on this network, open:"
                : "   Open this machine's address in a browser.",
        };
        lines.AddRange(urls.Select(u => $"       {u}"));
        lines.Add("");
        lines.Add($"   Setup code:  {Format(code)}");
        lines.Add("");
        lines.Add("   The browser will warn about the certificate the first time -");
        lines.Add("   that is expected; this machine made its own.");
        lines.Add("  ============================================================");
        lines.Add("");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// <c>setup-code [--url https://0.0.0.0:5443]</c> - what the Linux installer prints at the end,
    /// and what somebody runs when they have lost it: where to go, the code, and the certificate
    /// fingerprint to compare with the browser's warning. Reads the code; never makes one - the
    /// web app does that, and only while there are no accounts.
    /// </summary>
    public static int Command(string[] args)
    {
        var url = "https://0.0.0.0:5443";
        var at = Array.FindIndex(args, a => a == "--url");
        if (at >= 0 && at + 1 < args.Length) url = args[at + 1];

        if (Users.Load(Users.ResolvePath()).Configured)
        {
            Console.WriteLine("Setup is already done - an administrator account exists. Sign in at:");
            foreach (var u in OpenAt([url])) Console.WriteLine($"    {u}");
            return 0;
        }

        if (Read() is not { } code)
        {
            Console.Error.WriteLine(
                "No setup code yet. The web service makes one when it starts with no accounts - is it running?\n" +
                "  systemctl status opentrueview-web");
            return 1;
        }

        Console.WriteLine(Banner([url], code));

        if (WebCertificate.Load(WebCertificate.ResolvePath()) is { } cert)
            Console.WriteLine($"   Certificate fingerprint (compare with the browser's):\n   {WebCertificate.Fingerprint(cert)}\n");

        return 0;
    }

    /// <summary>Forgiving about what people type: case, spaces and dashes are ignored.</summary>
    public static string Normalise(string typed) =>
        new(typed.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());
}

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// How a camera password is held in <c>opentrueview.json</c>.
///
/// Passwords cannot simply be omitted and prompted for: the recorder is meant to run
/// unattended as a service, and there are fourteen cameras with at least two distinct
/// logins. So they have to live somewhere, and "somewhere" must not be a plaintext field
/// in a config file that gets copied around and pasted into support tickets.
///
/// Three representations, because no single one covers every install:
///
/// <list type="bullet">
/// <item><c>dpapi-user</c> / <c>dpapi-machine</c> - Windows DPAPI. The usual case.</item>
/// <item><c>sealed</c> - AES-GCM under a key file beside the config. DPAPI's machine scope for
///       hosts that have no DPAPI; see <see cref="SealedBox"/>.</item>
/// <item><c>env</c> - the value names an environment variable. For installs that keep
///       secrets in a vault and inject them, and for CI.</item>
/// <item><c>plain</c> - last resort, and the only way to express the four Reolinks'
///       genuinely *empty* password, which is not the same thing as "unset".</item>
/// </list>
///
/// DPAPI is reached by P/Invoke rather than the
/// <c>System.Security.Cryptography.ProtectedData</c> package, to hold the line in CLAUDE.md
/// about <c>OpenTrueView.Probe</c> carrying no NuGet dependencies. It is about forty lines.
/// </summary>
public sealed record Secret
{
    /// <summary>
    /// <b>This says CamWatch and must keep saying CamWatch. It is not a name, it is key material.</b>
    /// See <see cref="Dpapi"/> for what changing it costs; the self-test pins it as a literal
    /// precisely because a round-trip check cannot notice, and did not.
    /// </summary>
    internal const string DpapiEntropy = "CamWatch/camera-credential/v1";

    public string Enc { get; init; } = "plain";
    public string Value { get; init; } = "";

    public static Secret Plain(string value) => new() { Enc = "plain", Value = value };
    public static Secret FromEnv(string variable) => new() { Enc = "env", Value = variable };

    /// <summary>
    /// Encrypts for storage, and <b>refuses</b> rather than quietly writing a password in the
    /// clear. Returns null when it had to refuse; the reason goes to <paramref name="warn"/>.
    ///
    /// This used to fall back to plaintext with a warning, which was right on Windows where
    /// the fallback is a rare DPAPI failure and wrong off it where the fallback is *every
    /// install*: DPAPI is Windows-only, so a Linux site would write an opentrueview.json full of
    /// plaintext camera passwords - which is the exact thing this class exists to prevent -
    /// while both callers suppressed the warning into a notes list nobody reads.
    ///
    /// A refusal rather than a warning for the same reason the web app refuses plain HTTP off
    /// loopback, and the export refuses to splice a gap: the remedy is cheap, and a password
    /// that has been written in the clear cannot be un-written. It is already in a file that
    /// gets copied between machines and pasted into support tickets.
    ///
    /// Two ways past it, and the first is the one to reach for:
    /// <list type="bullet">
    /// <item><c>env</c> - <c>config passwd &lt;cam&gt; --env VAR</c>, with the variable supplied
    ///       by systemd's <c>EnvironmentFile</c> or a secrets manager. Already supported, and
    ///       the documented answer off Windows.</item>
    /// <item><paramref name="allowPlaintext"/> - somebody saying they mean it.</item>
    /// </list>
    /// </summary>
    public static Secret? Protect(
        string value, bool machineScope = false, Action<string>? warn = null, bool allowPlaintext = false)
    {
        // An empty password is a real value on this fleet and not a missing one - the four
        // Reolinks genuinely have none - and there is nothing in it to protect. It is stored in
        // the clear on every platform, without a refusal and without a warning, because "" leaks
        // nothing. That distinction lives here rather than in each caller.
        if (value.Length == 0) return Plain("");

        if (!OperatingSystem.IsWindows())
        {
            // Off Windows there is no DPAPI, and until 2026-12-20 that meant a refusal here: the
            // only ways to store a camera password were an environment file written by hand as
            // root, or plaintext. Which made the browser's add-camera form fail for every camera
            // with a password on every Linux install - see "Setting up from the browser" in
            // CLAUDE.md. A key file beside the config is the same promise DPAPI's machine scope
            // makes: the config can be copied, pasted and mailed without carrying a password,
            // and anything that can read the key on this host can open them.
            try
            {
                return Sealed(value, SealedBox.KeyPath());
            }
            catch (Exception ex)
            {
                if (allowPlaintext)
                {
                    warn?.Invoke($"could not encrypt ({ex.Message}); stored in the clear, as asked.");
                    return Plain(value);
                }

                warn?.Invoke(
                    $"could not encrypt this password ({ex.Message}), so it could only be stored in " +
                    "the clear. Point it at an environment variable instead - 'config passwd <camera> " +
                    "--env CAM_PASS_FRONT' - or pass --plaintext to mean it.");
                return null;
            }
        }

        try
        {
            var cipher = Dpapi.Protect(Encoding.UTF8.GetBytes(value), machineScope);
            return new Secret
            {
                Enc = machineScope ? "dpapi-machine" : "dpapi-user",
                Value = Convert.ToBase64String(cipher)
            };
        }
        catch (Exception ex)
        {
            // Rare here, and treated the same way: one rule, which is that plaintext is never
            // chosen on somebody's behalf.
            if (allowPlaintext)
            {
                warn?.Invoke($"DPAPI encryption failed ({ex.Message}); stored in the clear, as asked.");
                return Plain(value);
            }

            warn?.Invoke($"DPAPI encryption failed ({ex.Message}), so this password could only be " +
                         "stored in the clear. Use --env to name an environment variable instead, " +
                         "or --plaintext to mean it.");
            return null;
        }
    }

    /// <summary>Encrypts with the key file at <paramref name="keyPath"/>, making it if absent.</summary>
    internal static Secret Sealed(string value, string keyPath) => new()
    {
        Enc = "sealed",
        Value = Convert.ToBase64String(SealedBox.Seal(Encoding.UTF8.GetBytes(value), SealedBox.LoadOrCreateKey(keyPath)))
    };

    /// <summary>
    /// Recovers the password. Returns null when it cannot be recovered *on this machine or
    /// under this account*, which is a normal and recoverable state - a user-scoped secret
    /// read back by a service account looks exactly like this - so callers should report it
    /// as "re-enter the password", never as corruption.
    /// </summary>
    public string? Reveal(Action<string>? warn = null)
    {
        switch (Enc)
        {
            case "plain":
                return Value;

            case "env":
                var fromEnv = Environment.GetEnvironmentVariable(Value);
                if (fromEnv is null)
                    warn?.Invoke($"environment variable {Value} is not set");
                return fromEnv;

            case "dpapi-user":
            case "dpapi-machine":
                if (!OperatingSystem.IsWindows())
                {
                    warn?.Invoke("this password was encrypted with Windows DPAPI and cannot be read here");
                    return null;
                }

                try
                {
                    return Encoding.UTF8.GetString(
                        Dpapi.Unprotect(Convert.FromBase64String(Value), Enc == "dpapi-machine"));
                }
                catch (Exception ex)
                {
                    warn?.Invoke(Enc == "dpapi-user"
                        ? $"could not decrypt ({ex.Message}). User-scoped secrets only open for the " +
                          "account that wrote them - re-run 'config passwd' as the account the recorder runs under, " +
                          "or re-save with --machine."
                        : $"could not decrypt ({ex.Message}). Machine-scoped secrets do not survive being copied " +
                          "to another host - re-run 'config passwd' here.");
                    return null;
                }

            case "sealed":
                return RevealSealed(SealedBox.KeyPath(), warn);

            default:
                warn?.Invoke($"unknown password encoding '{Enc}'");
                return null;
        }
    }

    internal string? RevealSealed(string keyPath, Action<string>? warn = null)
    {
        if (SealedBox.LoadKey(keyPath) is not { } key)
        {
            warn?.Invoke($"the key that opens this password is not at {keyPath} (or this account cannot read it). " +
                         "Run as the account the recorder uses, or re-enter the password with 'config passwd'.");
            return null;
        }

        try
        {
            return Encoding.UTF8.GetString(SealedBox.Open(Convert.FromBase64String(Value), key));
        }
        catch (Exception)
        {
            warn?.Invoke($"could not decrypt with the key at {keyPath}. A config copied from another " +
                         "machine needs its passwords re-entered here with 'config passwd'.");
            return null;
        }
    }

    /// <summary>What to show a human. Never the password.</summary>
    public string Describe() => Enc switch
    {
        "plain" => Value.Length == 0 ? "(empty, stored in the clear)" : "(PLAINTEXT in config)",
        "env"   => $"(from ${Value})",
        "dpapi-user" => "(DPAPI, this user)",
        "dpapi-machine" => "(DPAPI, this machine)",
        "sealed" => "(encrypted, this machine)",
        _ => $"({Enc})"
    };
}

/// <summary>
/// The two DPAPI entry points, P/Invoked directly so the project keeps its zero-NuGet rule.
///
/// The entropy string is not a secret - it is in this source file - and is not pretending to
/// be. It only stops a *different* application's DPAPI blob from being interchangeable with
/// ours, which is what the parameter is actually for.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class Dpapi
{
    private const int CryptprotectLocalMachine = 0x4;

    /// <summary>
    /// <b>This string says CamWatch and must keep saying CamWatch. It is not a name, it is key
    /// material.</b>
    ///
    /// <para>DPAPI's optional entropy is mixed into the encryption, so a blob written with one
    /// value cannot be read back with another. Every camera password already stored on every
    /// installed site was sealed with this exact string, and changing it does not rename
    /// anything - it destroys the ability to open all of them, permanently and with no way back
    /// short of somebody retyping every credential.</para>
    ///
    /// <para>It was changed once, by the sweep that renamed CamWatch to Open True View, and the
    /// consequence is worth writing down because it is this project's own favourite shape: the
    /// recorder would have started, skipped all fourteen cameras for "password unreadable",
    /// written no heartbeat, and left a scheduled task reporting success. An install
    /// indistinguishable from no install. It was caught by <c>config check</c> reporting
    /// <c>could not decrypt</c> against a copy of the live config, before the migration ran.</para>
    ///
    /// <para>The description passed to <c>CryptProtectData</c> below is the opposite: purely
    /// informational, stored alongside the blob and never mixed into the key, so it was free to
    /// move with the name. The two literals sit four lines apart and only one of them may ever
    /// change. If this value ever genuinely has to move, it needs a migration that decrypts under
    /// the old entropy and re-encrypts under the new one - the shape
    /// <c>config passwd --rescope</c> already has - and not an edit.</para>
    /// </summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes(Secret.DpapiEntropy);

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob input, string? description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob input, IntPtr description, ref DataBlob entropy,
        IntPtr reserved, IntPtr prompt, int flags, out DataBlob output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr handle);

    public static byte[] Protect(byte[] data, bool machineScope) =>
        Call(data, machineScope, encrypt: true);

    public static byte[] Unprotect(byte[] data, bool machineScope) =>
        Call(data, machineScope, encrypt: false);

    private static byte[] Call(byte[] data, bool machineScope, bool encrypt)
    {
        var flags = machineScope ? CryptprotectLocalMachine : 0;

        var inPtr = Marshal.AllocHGlobal(Math.Max(data.Length, 1));
        var entPtr = Marshal.AllocHGlobal(Entropy.Length);
        var output = default(DataBlob);

        try
        {
            Marshal.Copy(data, 0, inPtr, data.Length);
            Marshal.Copy(Entropy, 0, entPtr, Entropy.Length);

            var input = new DataBlob { cbData = data.Length, pbData = inPtr };
            var entropy = new DataBlob { cbData = Entropy.Length, pbData = entPtr };

            var ok = encrypt
                ? CryptProtectData(ref input, "OpenTrueView camera credential", ref entropy,
                    IntPtr.Zero, IntPtr.Zero, flags, out output)
                : CryptUnprotectData(ref input, IntPtr.Zero, ref entropy,
                    IntPtr.Zero, IntPtr.Zero, flags, out output);

            if (!ok) throw new InvalidOperationException(
                new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error()).Message);

            var result = new byte[output.cbData];
            Marshal.Copy(output.pbData, result, 0, output.cbData);
            return result;
        }
        finally
        {
            // Zero the plaintext copy before releasing it. Cheap, and the alternative is
            // leaving a password in a heap block for whatever allocates it next.
            if (encrypt) NativeMemoryClear(inPtr, data.Length);

            Marshal.FreeHGlobal(inPtr);
            Marshal.FreeHGlobal(entPtr);
            if (output.pbData != IntPtr.Zero) LocalFree(output.pbData);
        }
    }

    private static void NativeMemoryClear(IntPtr ptr, int length)
    {
        for (var i = 0; i < length; i++) Marshal.WriteByte(ptr, i, 0);
    }
}

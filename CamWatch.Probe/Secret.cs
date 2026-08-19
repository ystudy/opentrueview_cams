using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace CamWatch.Probe;

/// <summary>
/// How a camera password is held in <c>camwatch.json</c>.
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
/// <item><c>env</c> - the value names an environment variable. For installs that keep
///       secrets in a vault and inject them, and for CI.</item>
/// <item><c>plain</c> - last resort, and the only way to express the four Reolinks'
///       genuinely *empty* password, which is not the same thing as "unset".</item>
/// </list>
///
/// DPAPI is reached by P/Invoke rather than the
/// <c>System.Security.Cryptography.ProtectedData</c> package, to hold the line in CLAUDE.md
/// about <c>CamWatch.Probe</c> carrying no NuGet dependencies. It is about forty lines.
/// </summary>
public sealed record Secret
{
    public string Enc { get; init; } = "plain";
    public string Value { get; init; } = "";

    public static Secret Plain(string value) => new() { Enc = "plain", Value = value };
    public static Secret FromEnv(string variable) => new() { Enc = "env", Value = variable };

    /// <summary>
    /// Encrypts for storage, falling back to plaintext when DPAPI is unavailable.
    ///
    /// The fallback is deliberately loud rather than silent: a password that quietly stopped
    /// being encrypted is worse than one that was never claimed to be.
    /// </summary>
    public static Secret Protect(string value, bool machineScope = false, Action<string>? warn = null)
    {
        if (!OperatingSystem.IsWindows())
        {
            warn?.Invoke("DPAPI is Windows-only, so this password is stored in the clear. " +
                         "Use an environment variable reference instead if that matters here.");
            return Plain(value);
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
            warn?.Invoke($"DPAPI encryption failed ({ex.Message}); storing in the clear.");
            return Plain(value);
        }
    }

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

            default:
                warn?.Invoke($"unknown password encoding '{Enc}'");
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
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("CamWatch/camera-credential/v1");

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
                ? CryptProtectData(ref input, "CamWatch camera credential", ref entropy,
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

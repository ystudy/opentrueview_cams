using System.Security.Cryptography;
using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// Camera passwords off Windows: AES-256-GCM under a key file that lives beside the config.
///
/// <para><b>The same promise as DPAPI's machine scope, and no more.</b> The config is the file
/// that gets copied between machines, attached to support tickets and pasted into chat; what it
/// carries is ciphertext. The key never leaves this host and is readable by its owner only
/// (0600) - on a packaged install that is the <c>opentrueview</c> service account, which is the
/// account that has to open them to record. Anybody who can read the key can open every
/// password, exactly as anybody running as SYSTEM can open a machine-scoped DPAPI blob.</para>
///
/// <para>Built-in <see cref="AesGcm"/>, so the zero-NuGet rule holds. The stored value is
/// <c>nonce(12) | tag(16) | ciphertext</c>, base64, with a fixed associated-data string so a
/// blob sealed for some other purpose under the same key cannot be passed off as a camera
/// password. Like <see cref="Secret.DpapiEntropy"/>, <see cref="Purpose"/> is key material:
/// changing it makes every stored password unreadable.</para>
/// </summary>
public static class SealedBox
{
    /// <summary>Mixed into every seal. Never rename it - see the class summary.</summary>
    internal const string Purpose = "OpenTrueView/camera-credential/sealed/v1";

    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;

    /// <summary>Beside the config, like users.json and the web certificate.</summary>
    public static string KeyPath() => KeyPathForTests ??
        Path.Combine(Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath())!, "secret.key");

    /// <summary>
    /// Set by the self-test only, so a check that seals a password can never create the real key -
    /// which, run as root on a packaged install, would leave a key the service account cannot read.
    /// </summary>
    internal static string? KeyPathForTests;

    public static byte[]? LoadKey(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var key = File.ReadAllBytes(path);
            return key.Length == KeySize ? key : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// The key at <paramref name="path"/>, made on first use. Created with owner-only access from
    /// the first byte rather than written and then hardened, so there is no moment when another
    /// account could read it.
    /// </summary>
    public static byte[] LoadOrCreateKey(string path)
    {
        if (LoadKey(path) is { } existing) return existing;

        if (File.Exists(path))
            throw new InvalidOperationException($"{path} exists but is not a key this can use (or cannot be read)");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var key = RandomNumberGenerator.GetBytes(KeySize);

        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

        using (var stream = new FileStream(path, options)) stream.Write(key);
        SecureFile.Harden(path);
        return key;
    }

    public static byte[] Seal(byte[] plaintext, byte[] key)
    {
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var tag = new byte[TagSize];
        var cipher = new byte[plaintext.Length];

        using (var aes = new AesGcm(key, TagSize))
            aes.Encrypt(nonce, plaintext, cipher, tag, Encoding.UTF8.GetBytes(Purpose));

        return [.. nonce, .. tag, .. cipher];
    }

    /// <summary>Throws on a wrong key or a tampered blob - GCM says which it is not, never which it is.</summary>
    public static byte[] Open(byte[] sealedValue, byte[] key)
    {
        if (sealedValue.Length < NonceSize + TagSize) throw new CryptographicException("too short to be a sealed value");

        var nonce = sealedValue.AsSpan(0, NonceSize);
        var tag = sealedValue.AsSpan(NonceSize, TagSize);
        var cipher = sealedValue.AsSpan(NonceSize + TagSize);
        var plain = new byte[cipher.Length];

        using (var aes = new AesGcm(key, TagSize))
            aes.Decrypt(nonce, cipher, tag, plain, Encoding.UTF8.GetBytes(Purpose));

        return plain;
    }
}

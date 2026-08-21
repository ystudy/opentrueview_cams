using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CamWatch.Probe;

/// <summary>
/// Files that hold something worth stealing: the account store's password verifiers, and the web
/// certificate's private key.
///
/// <para>Extracted when the certificate arrived, because the second caller is where a copied
/// helper starts to drift - and the thing that would drift here is which identities keep access
/// to a private key. One implementation, or the two files end up protected differently and
/// nobody notices which one is the weaker.</para>
/// </summary>
public static class SecureFile
{
    /// <summary>
    /// Take a file down to the account that owns it - plus Administrators on Windows, and nobody
    /// at all on anything else.
    ///
    /// <para>Inherited permissions on a folder under ProgramData are wider than that by default -
    /// on most installs Users can read anything there - so a secret written with the inherited
    /// ACL is readable by every account on the machine. The Unix equivalent is the umask, which
    /// on a typical distribution leaves a new file <b>world readable</b>.</para>
    ///
    /// <para><b>This returned false on anything but Windows until 2026-08-21, and both callers
    /// suppressed the warning there</b> - so on Linux the account store and the certificate's
    /// private key were written with whatever the umask gave them and nothing said a word. That
    /// is the exact fault this project names elsewhere: a secret that quietly stopped being
    /// protected is worse than one that was never claimed to be. It also compounds, because DPAPI
    /// is Windows-only too: on Windows the key is wrapped <i>and</i> restricted, and on Linux the
    /// file mode is the only thing protecting an unwrapped private key.</para>
    ///
    /// <para>Best-effort. A failure here is worth neither an exception nor silence, so callers
    /// report it rather than throwing: the file still exists and the app still works, it is just
    /// less private than it should be, and stopping the recorder over that would be worse.</para>
    /// </summary>
    public static bool Harden(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows()) HardenWindows(path);
            else HardenUnix(path);

            return true;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// 0600 - the owner reads and writes it, nobody else has any access.
    ///
    /// <para><c>File.SetUnixFileMode</c> is in the framework, so this holds the zero-NuGet line
    /// the same way <see cref="Secret"/> reaching DPAPI by P/Invoke does. Deliberately not 0640
    /// with a group: there is no equivalent here of the Administrators rule, because a service
    /// account that needs to read this should <i>own</i> it rather than be let in through a group
    /// somebody else can also be added to.</para>
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    private static void HardenUnix(string path) =>
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);

    /// <summary>
    /// Whether this file is readable by anyone but its owner. Null when the question cannot be
    /// answered on this platform - which is not the same as "no", and is why the Windows check
    /// that used to live in <see cref="Users"/> now sits beside the thing that sets the mode.
    /// </summary>
    public static bool? ReadableByOthers(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            if (!OperatingSystem.IsWindows())
                return (File.GetUnixFileMode(path) & (UnixFileMode.GroupRead | UnixFileMode.OtherRead)) != 0;

            // Owner, Administrators, and SYSTEM is normal; more than that means inheritance is
            // still in force or somebody has been added.
            return new FileInfo(path).GetAccessControl()
                .GetAccessRules(true, true, typeof(SecurityIdentifier)).Count > 3;
        }
        catch
        {
            return null;
        }
    }

    [SupportedOSPlatform("windows")]
    private static void HardenWindows(string path)
    {
        var info = new FileInfo(path);
        var security = info.GetAccessControl();
        security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);

        foreach (var identity in new[]
                 {
                     WindowsIdentity.GetCurrent().User?.Value,
                     "S-1-5-32-544" // BUILTIN\Administrators
                 })
        {
            if (identity is null) continue;

            security.AddAccessRule(new FileSystemAccessRule(
                new SecurityIdentifier(identity),
                FileSystemRights.FullControl,
                AccessControlType.Allow));
        }

        info.SetAccessControl(security);
    }
}

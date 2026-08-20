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
    /// Take a file down to the account that owns it plus Administrators.
    ///
    /// <para>Inherited permissions on a folder under ProgramData are wider than that by default -
    /// on most installs Users can read anything there - so a secret written with the inherited
    /// ACL is readable by every account on the machine.</para>
    ///
    /// <para>Best-effort. A failure here is worth neither an exception nor silence, so callers
    /// report it rather than throwing: the file still exists and the app still works, it is just
    /// less private than it should be, and stopping the recorder over that would be worse.</para>
    /// </summary>
    public static bool Harden(string path)
    {
        if (!OperatingSystem.IsWindows()) return false;

        try
        {
            HardenWindows(path);
            return true;
        }
        catch
        {
            return false;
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

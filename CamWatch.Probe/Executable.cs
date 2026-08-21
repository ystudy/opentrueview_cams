namespace CamWatch.Probe;

/// <summary>
/// How to spell a CamWatch command in advice printed to a person.
///
/// <para>Five messages hard-coded <c>CamWatch.Probe.exe</c>, and every one of them is the kind of
/// message somebody follows literally: how to create the first administrator, how to check the
/// certificate fingerprint against what a browser is showing. On Linux there is no <c>.exe</c>,
/// so the instruction was one that cannot work, printed at the exact moment somebody is stuck.
/// That is the same fault as the NTP advice handing out <c>w32tm</c> on a host that has never
/// heard of it - wrong advice is worse than none.</para>
///
/// <para>The bare name rather than a full path, deliberately. Where CamWatch is installed is the
/// site's decision - <c>/opt/camwatch</c> in the systemd units here, anywhere at all in a
/// development tree - and printing this process's own path would put a bin/Debug directory into
/// advice meant to outlive it. The install guide is where paths belong.</para>
/// </summary>
public static class Executable
{
    /// <summary>The recorder and its CLI, as it is spelled here.</summary>
    public static string Probe => Named("CamWatch.Probe");

    /// <summary>The web app, as it is spelled here.</summary>
    public static string Web => Named("CamWatch.Web");

    private static string Named(string stem) => OperatingSystem.IsWindows() ? $"{stem}.exe" : stem;
}

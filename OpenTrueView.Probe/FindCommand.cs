namespace OpenTrueView.Probe;

/// <summary>
/// <c>find</c>: every camera on this machine's subnets, and which of them are already added.
/// The same <see cref="CameraFinder"/> the settings page's picker runs.
/// </summary>
public static class FindCommand
{
    public static async Task<int> RunAsync(string[] args, CancellationToken ct)
    {
        var secs = args.Length > 1 && int.TryParse(args[1], out var s) ? Math.Clamp(s, 2, 30) : 5;
        var config = OpenTrueViewConfig.Exists() ? OpenTrueViewConfig.Load() : null;

        var subnets = CameraFinder.LocalSubnets().Select(l => l.Base + ".0/24").ToList();
        Console.WriteLine($"Asking {string.Join(", ", subnets)} - ONVIF, Hikvision SADP, Dahua, Reolink and SSDP,");
        Console.WriteLine($"listening {secs}s, with a port sweep alongside. Nothing here needs a password.\n");

        var found = await CameraFinder.FindAsync(config, TimeSpan.FromSeconds(secs), ct);

        if (found.Count == 0)
        {
            Console.WriteLine("Nothing answered. If the cameras are on another subnet, this machine needs an address on it.");
            return 0;
        }

        Console.WriteLine($"  {"address",-15} {"added as",-9} {"vendor",-18} {"model",-22} {"mac",-17} found by");
        Console.WriteLine($"  {new string('-', 15)} {new string('-', 9)} {new string('-', 18)} {new string('-', 22)} {new string('-', 17)} --------");

        foreach (var f in found)
        {
            var vendor = f.Vendor ?? (f.FoundBy is [CameraFinder.BySweep] ? "unknown" : "-");
            Console.WriteLine($"  {f.Address,-15} {f.ConfiguredAs ?? "-",-9} {Cut(vendor, 18),-18} {Cut(f.Model ?? "-", 22),-22} {f.Mac ?? "-",-17} {string.Join(", ", f.FoundBy)}");

            if (f.Activated == false)
                Console.WriteLine($"  {"",-15} ! NOT ACTIVATED - it has no password yet, and anybody on this network can set one.");
        }

        var added = found.Count(f => f.ConfiguredAs is not null);
        Console.WriteLine($"\n{found.Count} found, {added} already added, {found.Count - added} not.");

        var sweepOnly = found.Where(f => f.FoundBy is [CameraFinder.BySweep]).Select(f => f.Address).ToList();
        if (sweepOnly.Count > 0)
            Console.WriteLine($"Found only by the port sweep, so the vendor is not known until it is added: {string.Join(", ", sweepOnly)}.");

        if (found.Any(f => f.ConfiguredAs is null))
            Console.WriteLine("\nAdd one with:  config add <address> [user] [pass]");

        return 0;
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..(n - 1)] + "~";
}

namespace OpenTrueView.Probe;

/// <summary>
/// The <c>cert</c> verb: what the web app will serve HTTPS with, and the one number a person has
/// to compare by eye for any of it to mean anything.
///
/// <para>In the recorder rather than the web app for the same two reasons <c>users</c> is: the
/// self-test can drive it, and the thing being protected must not be the only way to inspect the
/// protection. Somebody working out why a browser is complaining should not have to start the
/// server that is complaining.</para>
/// </summary>
public static class CertCommand
{
    public static void Usage()
    {
        Console.WriteLine("""
          cert [--path]                        the web app's HTTPS certificate, and its fingerprint
          cert --new [name...]                 replace it, optionally naming more hosts it answers to
          setup-code [--url <listen url>]      where to open the setup page, and the one-time code for it
        """);
    }

    public static int Run(string[] args)
    {
        var path = WebCertificate.ResolvePath();

        if (args.Contains("--path"))
        {
            Console.WriteLine(path);
            return 0;
        }

        return args.Contains("--new") || args.Contains("--renew")
            ? Renew(args, path)
            : Show(path);
    }

    // ------------------------------------------------------------------ show

    private static int Show(string path)
    {
        Console.WriteLine($"\n{path}\n");

        var cert = WebCertificate.Load(path);

        if (cert is null)
        {
            if (File.Exists(path))
            {
                Console.WriteLine("  There is a file there and this machine cannot read it. That is what a");
                Console.WriteLine("  certificate made on a different machine looks like, because the private key");
                Console.WriteLine("  is wrapped to this one. Nothing is recoverable from it and nothing needs to");
                Console.WriteLine("  be - make a new one:\n");
            }
            else
            {
                Console.WriteLine("  No certificate yet. One is made on demand the first time the web app is");
                Console.WriteLine("  asked to serve HTTPS, so there is usually no need to run this at all:\n");
                Console.WriteLine($"      {Executable.Web} --urls https://0.0.0.0:5443\n");
                Console.WriteLine("  Or make it now, to have the fingerprint before anybody connects:\n");
            }

            Console.WriteLine("      cert --new\n");
            return 0;
        }

        using (cert)
        {
            var described = WebCertificate.Describe(cert, path);
            var days = (int)described.Remaining.TotalDays;

            Console.WriteLine($"  subject   {described.Subject}");
            Console.WriteLine($"  names     {string.Join(", ", described.Names)}");
            Console.WriteLine($"  valid     {described.NotBefore:yyyy-MM-dd} to {described.NotAfter:yyyy-MM-dd}" +
                              $"  ({(described.Expired ? "EXPIRED" : $"{days} days left")})");
            Console.WriteLine($"  SHA-256   {described.Fingerprint}\n");

            Explain();

            var missing = WebCertificate.NamesForThisMachine()
                .Where(n => !described.Names.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToList();

            if (missing.Count > 0)
            {
                Console.WriteLine($"  .  {WebCertificate.MissingNamesNote(missing)}\n");
            }

            if (described.Expired)
            {
                Console.WriteLine("  !  expired, so no browser will open it. Serving HTTPS replaces it automatically.\n");
                return 1;
            }

            if (described.DueForRenewal)
                Console.WriteLine($"  .  expires in {days} days and will be replaced automatically before it does.\n");

            return 0;
        }
    }

    /// <summary>
    /// The point of the whole feature, in the place somebody will actually be standing when they
    /// need it: in front of a browser warning, deciding whether to click through.
    /// </summary>
    private static void Explain()
    {
        Console.WriteLine($"""
          The browser will warn about this certificate, because nothing vouches for it but this
          machine. That warning is worth exactly one action: open the certificate the browser was
          served, find its SHA-256, and compare it to the line above.

            they match      the warning meant "nobody vouched for this", and you just have
            they differ     something is between you and this machine - do not sign in

          Encryption is what this buys: the password and the session cookie stop crossing the
          property network in the clear. Identity is what the comparison buys, and only that.

          Serve with it:   {Executable.Web} --urls https://0.0.0.0:5443
        """);
        Console.WriteLine();
    }

    // ------------------------------------------------------------------ new

    private static int Renew(string[] args, string path)
    {
        var extra = args
            .Skip(1)
            .Where(a => !a.StartsWith('-'))
            .ToList();

        var existed = WebCertificate.Load(path);
        var old = existed is null ? null : WebCertificate.Describe(existed, path);
        existed?.Dispose();

        var names = WebCertificate.NamesForThisMachine(extra);

        Console.WriteLine($"\n{path}\n");

        if (old is not null)
        {
            Console.WriteLine("  Replacing the certificate this machine already has.\n");
            Console.WriteLine($"    was   {old.Fingerprint}\n");
            Console.WriteLine("  Anyone who checked that fingerprint, or installed it as trusted, has to do it");
            Console.WriteLine("  again for the new one - and every phone paired from the Pairing tab has to pair");
            Console.WriteLine("  again, because the app pins it. That is the whole cost of this command, and it is");
            Console.WriteLine("  invisible from here - it lands on whoever opens the wall next.\n");
        }

        using var made = WebCertificate.Create(names, say: m => Console.WriteLine($"  {m}"), path);

        var described = WebCertificate.Describe(made, path);

        Console.WriteLine($"\n  names     {string.Join(", ", described.Names)}");
        Console.WriteLine($"  valid     {described.NotBefore:yyyy-MM-dd} to {described.NotAfter:yyyy-MM-dd}");
        Console.WriteLine($"  SHA-256   {described.Fingerprint}\n");

        Explain();
        return 0;
    }
}

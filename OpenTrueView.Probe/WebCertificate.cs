using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace OpenTrueView.Probe;

/// <summary>
/// The certificate the web app serves HTTPS with, made by OpenTrueView and kept beside the config.
///
/// <para><b>Why this exists at all.</b> Authentication landed on 2026-08-20 and closed the
/// question of who may use the web app; it did not close the question of who can read the
/// password on the way in. Off loopback, plain HTTP puts the sign-in password and the session
/// cookie on the property network in the clear, and CLAUDE.md has called that "the honest next
/// gap" ever since. Those notes also called a certificate "a site decision, not a build" - which
/// is true of a certificate that proves a name to the public internet, and false of what a
/// fourteen-camera property on 192.168.20.0/24 will actually use. Nobody is getting a public CA
/// to vouch for an address on an isolated VLAN. So OpenTrueView makes its own, and the decision left
/// to the site is the honest one: whether to trust this machine's key.
/// </para>
///
/// <para><b>What a self-signed certificate is and is not worth.</b> It encrypts, which stops
/// anyone with a port on that switch reading the password out of the traffic - the failure that
/// is actually likely here. It does <i>not</i> prove identity on its own: a browser has no reason
/// to believe this key belongs to this host, which is why it warns, and an active
/// man-in-the-middle could present one of its own. The remedy is the fingerprint. <c>cert</c>
/// prints the SHA-256 this machine holds; the browser shows the SHA-256 it was handed. If they
/// match, the warning was only the browser saying "nobody vouched for this", and somebody just
/// did. If they do not match, that is the attack, and it has been made visible. The whole value
/// of the feature is in that one comparison, so the tool says so in those words rather than
/// printing the fingerprint as a diagnostic detail.
/// </para>
///
/// <para>Zero NuGet, like everything else here: <c>CertificateRequest</c> and DPAPI are both in
/// the framework, the latter reached the same way <see cref="Secret"/> reaches it.</para>
/// </summary>
public static class WebCertificate
{
    /// <summary>
    /// Two years. Long enough that re-trusting it is not an annual chore, and bounded because a
    /// key with no end date is a key nobody ever replaces.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(730);

    /// <summary>
    /// How close to the end is close enough to make a new one. Renewal changes the fingerprint,
    /// so it is not free - but an expired certificate means nobody can open the wall at all,
    /// which is worse than a trust prompt coming back.
    /// </summary>
    public static readonly TimeSpan RenewWithin = TimeSpan.FromDays(30);

    /// <summary>Beside <c>opentrueview.json</c> and <c>users.json</c>, for the same reason they are.</summary>
    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_WEBCERT") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath());
        return Path.Combine(beside ?? ".", "web-cert.pfx");
    }

    public static bool Exists(string? path = null) => File.Exists(path ?? ResolvePath());

    /// <summary>What the tool knows about a certificate, for printing rather than for deciding.</summary>
    public sealed record Description(
        string Path,
        string Subject,
        IReadOnlyList<string> Names,
        DateTimeOffset NotBefore,
        DateTimeOffset NotAfter,
        string Fingerprint)
    {
        public TimeSpan Remaining => NotAfter - DateTimeOffset.Now;
        public bool Expired => Remaining <= TimeSpan.Zero;
        public bool DueForRenewal => Remaining <= RenewWithin;
    }

    public static Description Describe(X509Certificate2 cert, string? path = null) => new(
        path ?? ResolvePath(),
        cert.Subject,
        NamesIn(cert),
        cert.NotBefore,
        cert.NotAfter,
        Fingerprint(cert));

    /// <summary>
    /// Colon-separated hex, upper case - the shape every browser's certificate viewer shows it
    /// in, so the comparison this whole feature rests on is character-for-character rather than a
    /// transcription exercise.
    /// </summary>
    public static string Fingerprint(X509Certificate2 cert) =>
        string.Join(':', Convert.FromHexString(cert.GetCertHashString(HashAlgorithmName.SHA256))
            .Select(b => b.ToString("X2")));

    /// <summary>
    /// The certificate to serve with, making one only if there is none, it cannot be read, or it
    /// has expired or is about to.
    ///
    /// <para><b>A name this machine has gained is reported, never acted on.</b> It used to be a
    /// third reason to remake it, on the argument that a browser opening the site by an address
    /// the certificate does not carry shows a name error. On 2026-12-18 that rule replaced this
    /// site's certificate at the first restart after Tailscale was installed - and the client that
    /// matters now is a paired phone, which checks the pinned fingerprint and never the name. It
    /// had been connecting over a Tailscale address the old certificate did not name all
    /// afternoon. So the remake bought nothing and broke every paired phone at once.</para>
    ///
    /// <para>The trade is now the other way round: a browser visiting by an unnamed address sees a
    /// name warning beside the self-signing warning it already sees, and <c>cert --new</c> is how
    /// somebody chooses to name it - knowing, because that command says so, that every paired
    /// phone then pairs again. A change to the fingerprint is a decision, not a side effect of a
    /// restart.</para>
    /// </summary>
    public static X509Certificate2 Ensure(
        IEnumerable<string>? extraNames = null, Action<string>? say = null, string? path = null)
    {
        path ??= ResolvePath();
        var wanted = NamesForThisMachine(extraNames);

        if (Load(path) is { } existing)
        {
            var description = Describe(existing, path);
            var missing = wanted
                .Where(n => !description.Names.Contains(n, StringComparer.OrdinalIgnoreCase))
                .ToList();

            if (description.Expired)
                say?.Invoke($"the web certificate expired on {description.NotAfter:yyyy-MM-dd}; making a new one");
            else if (description.DueForRenewal)
                say?.Invoke($"the web certificate expires on {description.NotAfter:yyyy-MM-dd}; making a new one " +
                            "now rather than on the day nobody can sign in");
            else
            {
                if (missing.Count > 0)
                    say?.Invoke(MissingNamesNote(missing));
                return existing;
            }

            existing.Dispose();
        }

        return Create(wanted, say, path);
    }

    /// <summary>
    /// What to say about names this machine has that the certificate does not carry. One wording,
    /// used by the web app at start-up and by <c>cert</c>, so they cannot come to disagree about
    /// what happens next.
    /// </summary>
    public static string MissingNamesNote(IReadOnlyCollection<string> missing) =>
        $"this machine also answers to {string.Join(", ", missing)}, which the certificate does not name. " +
        "Kept as it is: a paired phone checks the fingerprint, not the name, and a new certificate would " +
        "make every paired phone pair again. A browser opening the site by one of those names will add a " +
        $"name warning to the usual one. To name them deliberately:  {Executable.Probe} cert --new";

    /// <summary>
    /// Makes one and stores it, replacing whatever was there.
    ///
    /// <para><b>Anyone who trusted the old one has to trust this one</b>, because the fingerprint
    /// is the thing they trusted and it is a hash of the key. Callers say so out loud; it is the
    /// only cost of regenerating, and it is entirely invisible from the machine doing it.</para>
    /// </summary>
    public static X509Certificate2 Create(
        IEnumerable<string>? names = null, Action<string>? say = null, string? path = null)
    {
        path ??= ResolvePath();
        var wanted = names?.ToList() is { Count: > 0 } given ? given : NamesForThisMachine().ToList();

        // RSA-2048 rather than an elliptic curve. Nothing here needs the speed, and the machines
        // this has to work on include whatever is already on the leasing-office desk.
        using var key = RSA.Create(2048);

        var request = new CertificateRequest(
            new X500DistinguishedName($"CN={Subject()}, O=OpenTrueView"),
            key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, critical: true));

        request.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, critical: true));

        // serverAuth, and it is not decoration: a certificate without this extended key usage is
        // refused by Chrome outright, with no click-through and an error naming none of this.
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            new OidCollection { new("1.3.6.1.5.5.7.3.1") }, critical: false));

        request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));

        var alternatives = new SubjectAlternativeNameBuilder();
        foreach (var name in wanted)
        {
            if (IPAddress.TryParse(name, out var ip)) alternatives.AddIpAddress(ip);
            else alternatives.AddDnsName(name);
        }
        request.CertificateExtensions.Add(alternatives.Build());

        // A day of slack at the front. Cameras on this fleet have been years out and this host's
        // own clock was unsynchronised until 2026-08-18; a certificate that is not valid *yet*
        // fails exactly like an expired one, and would be a miserable thing to work back from.
        using var made = request.CreateSelfSigned(
            DateTimeOffset.Now - TimeSpan.FromDays(1), DateTimeOffset.Now + Lifetime);

        Store(made, path, say);

        // A new fingerprint invalidates every check anybody has made against the old one, which is
        // indistinguishable from an attack to whoever looks next. So it is logged with the number
        // itself: somebody presented with an unexpected fingerprint can find out here whether this
        // machine made it, and when, and that is the whole question.
        //
        // Only for the site's own certificate. Writing one somewhere else is what the self-test
        // does forty times a run, and the first version of this put all forty into the live
        // event log at C:\ProgramData - a test writing into the production audit trail, which is
        // a worse fault than the one it was testing for. A certificate written to another path is
        // not this site's certificate and does not belong in this site's history.
        if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(ResolvePath()),
                StringComparison.OrdinalIgnoreCase))
            EventLog.Write(EventLog.CertificateReplaced, Actor.System, Fingerprint(made),
                $"names {string.Join(", ", wanted)}; good until {made.NotAfter:yyyy-MM-dd}");

        say?.Invoke($"made a web certificate naming {wanted.Count} name(s), good until {made.NotAfter:yyyy-MM-dd}");

        // Round-tripped through the file so the private key is associated the way a loaded one
        // is. A certificate straight out of CreateSelfSigned works here and not everywhere, and
        // the difference only shows up inside TLS - so hand back the same object shape the next
        // start-up will use, rather than a nearly-identical one that has never been through disk.
        return Load(path) ?? throw new InvalidOperationException($"wrote {path} and could not read it back");
    }

    // ------------------------------------------------------------------ storage

    /// <summary>
    /// The PKCS#12 is wrapped in machine-scope DPAPI and the file is taken down to the owner plus
    /// Administrators.
    ///
    /// <para><b>Machine scope, not user scope</b>, and unlike a camera password that is not a
    /// trade-off. A camera password is recoverable - the worst case is somebody re-typing it - so
    /// <see cref="Secret"/> defaults to the user scope and reports a failed decrypt as "re-enter
    /// the password". A private key cannot be re-entered, and this has to stay readable by
    /// whatever account ends up running the web app as a service. The cost is that the file is
    /// useless if copied to another machine, which is right: it names <i>this</i> host.</para>
    /// </summary>
    private static void Store(X509Certificate2 cert, string path, Action<string>? say)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);

        var pkcs12 = cert.Export(X509ContentType.Pkcs12);
        var bytes = pkcs12;

        if (OperatingSystem.IsWindows())
        {
            try
            {
                bytes = Wrap(pkcs12);
            }
            catch (Exception ex)
            {
                say?.Invoke($"DPAPI would not wrap the private key ({ex.Message}), so it is stored unwrapped " +
                            "and protected only by the file's permissions");
            }
        }
        else
        {
            say?.Invoke("DPAPI is Windows-only, so the private key is stored unwrapped and is protected only " +
                        "by the file's permissions");
        }

        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, bytes);

        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);

        // On every platform, not only Windows. This used to be suppressed elsewhere, which meant
        // that on Linux - where the key is also stored unwrapped, because DPAPI is Windows-only -
        // the file's permissions were the only protection it had and a failure to set them said
        // nothing at all.
        if (!SecureFile.Harden(path))
            say?.Invoke($"could not restrict permissions on {path}, and it holds a private key - check who can read it");
    }

    /// <summary>Null when there is nothing readable there, which is a normal first-run state.</summary>
    public static X509Certificate2? Load(string? path = null)
    {
        path ??= ResolvePath();
        if (!File.Exists(path)) return null;

        try
        {
            return LoadFrom(File.ReadAllBytes(path));
        }
        catch
        {
            // A key this machine cannot unwrap was made under a different DPAPI scope or on a
            // different machine, and there is nothing to recover: the remedy is a new
            // certificate, which Ensure will make. Never throw - refusing to serve HTTPS over a
            // stale file would let the file decide the site cannot have encryption.
            return null;
        }
    }

    private static X509Certificate2? LoadFrom(byte[] bytes)
    {
        var pkcs12 = bytes;

        if (OperatingSystem.IsWindows() && !LooksLikePkcs12(bytes))
        {
            try { pkcs12 = Unwrap(bytes); }
            catch { return null; }
        }

        // Exportable so the key can be written out again on renewal, and so a loaded certificate
        // behaves the same as a freshly made one.
        return X509CertificateLoader.LoadPkcs12(pkcs12, null, X509KeyStorageFlags.Exportable);
    }

    /// <summary>
    /// PKCS#12 is a DER SEQUENCE, so it opens with <c>0x30</c>; a DPAPI blob does not. Sniffed
    /// rather than recorded in a sidecar, so a certificate written before the wrapping existed -
    /// or on a machine where DPAPI refused - still loads.
    /// </summary>
    private static bool LooksLikePkcs12(byte[] bytes) => bytes.Length > 0 && bytes[0] == 0x30;

    [SupportedOSPlatform("windows")]
    private static byte[] Wrap(byte[] plain) => Dpapi.Protect(plain, machineScope: true);

    [SupportedOSPlatform("windows")]
    private static byte[] Unwrap(byte[] wrapped) => Dpapi.Unprotect(wrapped, machineScope: true);

    // ------------------------------------------------------------------ names

    /// <summary>
    /// Every name this machine can be reached by: loopback both ways, its host name, and every
    /// address on every interface that is up.
    ///
    /// <para>A certificate has to name the host the way it was <i>typed</i>, and on a property
    /// network that is nearly always a bare IP address - which needs an IP entry in the subject
    /// alternative names and not a DNS one. Getting that wrong produces a name-mismatch error
    /// that looks exactly like the self-signed warning and is a different fault.</para>
    /// </summary>
    public static IReadOnlyList<string> NamesForThisMachine(IEnumerable<string>? extra = null)
    {
        var names = new List<string> { "localhost" };

        try { names.Add(Dns.GetHostName()); } catch { /* a machine with no name still gets loopback */ }

        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;

                foreach (var address in nic.GetIPProperties().UnicastAddresses)
                {
                    if (address.Address.AddressFamily is not (AddressFamily.InterNetwork or AddressFamily.InterNetworkV6))
                        continue;

                    // Link-local v6 carries a scope id no browser will ever be pointed at.
                    if (address.Address.IsIPv6LinkLocal) continue;

                    names.Add(address.Address.ToString());
                }
            }
        }
        catch
        {
            // Enumerating interfaces is best-effort; loopback alone still yields a usable
            // certificate for somebody standing at the machine.
        }

        names.Add("127.0.0.1");
        names.Add("::1");

        foreach (var name in extra ?? []) names.Add(name.Trim());

        return names
            .Where(n => n.Length > 0)
            .Select(Canonical)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /// <summary>
    /// One spelling per address, so the two lists can be compared as text.
    ///
    /// <para><b>Found before it shipped, and it would have been quiet.</b> Windows renders an IPv6
    /// entry in a subject alternative name fully expanded: <c>::1</c> comes back out of the
    /// certificate as <c>0000:0000:0000:0000:0000:0000:0000:0001</c>. Compared as strings against
    /// the <c>::1</c> this machine reports, that is a name the certificate does not have - so
    /// <see cref="Ensure"/> would have made a new certificate on <i>every</i> start-up, and the
    /// fingerprint somebody had checked would be wrong by the time they next looked. The whole
    /// feature rests on that number being stable.</para>
    /// </summary>
    public static string Canonical(string name) =>
        (name.Contains(':') || name.Contains('.')) && IPAddress.TryParse(name, out var ip)
            ? ip.ToString()
            : name;

    /// <summary>
    /// The names a certificate actually carries, read back out of it.
    ///
    /// <para><b>Parsed out of the DER, never off <see cref="X509Extension.Format"/>.</b> That
    /// method delegates to whatever the platform provides and the two do not agree: Windows
    /// returns one <c>DNS Name=localhost</c> per line, and Linux returns a single OpenSSL-style
    /// line - <c>DNS:localhost, DNS:MPMS-CAM, IP Address:127.0.0.1, ...</c> - with no newlines
    /// and no <c>=</c> at all. The old parser split on both, so on Linux every name in the
    /// certificate collapsed into one entry that matched nothing.</para>
    ///
    /// <para>That is not a display bug, and the comment that used to sit here saying nothing
    /// security-critical turned on it was wrong. <see cref="Ensure"/> compares this list against
    /// the names this machine answers to and remakes the certificate when one is missing - so a
    /// list that matches nothing means <b>a fresh certificate, and a fresh fingerprint, on every
    /// single start-up</b>. This file already records that exact failure being fixed once on
    /// Windows, for a different reason, and why it is the one that must not happen: a fingerprint
    /// that changes between the moment somebody checks it and the moment they look again is
    /// indistinguishable from somebody sitting in the middle.</para>
    ///
    /// <para>Found by running the self-test on Linux for the first time. Eight of its nine
    /// failures were this one defect.</para>
    /// </summary>
    public static IReadOnlyList<string> NamesIn(X509Certificate2 cert)
    {
        var names = new List<string>();

        foreach (var extension in cert.Extensions)
        {
            if (extension.Oid?.Value != "2.5.29.17") continue;

            try
            {
                var san = extension as X509SubjectAlternativeNameExtension
                          ?? new X509SubjectAlternativeNameExtension(extension.RawData, extension.Critical);

                names.AddRange(san.EnumerateDnsNames());

                // IPAddress.ToString gives the canonical short form, so ::1 comes back as ::1
                // rather than as the expanded spelling a text formatter would produce. Canonical
                // is still applied below, because the names this machine offers go through it too
                // and the two lists are compared to each other.
                names.AddRange(san.EnumerateIPAddresses().Select(ip => ip.ToString()));
            }
            catch
            {
                // A malformed extension is not worth throwing over: an empty list means "does not
                // name this machine", which makes Ensure replace the certificate. That is the
                // safe direction for something nobody can read.
            }
        }

        return names.Select(Canonical).ToList();
    }

    private static string Subject()
    {
        try { return Dns.GetHostName(); } catch { return "opentrueview"; }
    }
}

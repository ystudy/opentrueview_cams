using System.Diagnostics;
using System.Text.Json.Serialization;
using System.Reflection;

namespace OpenTrueView.Probe;

/// <summary>
/// Which build this is: the commit it was compiled from, and whether that commit is the whole
/// truth about it.
///
/// <para><b>The information was already there and nothing read it.</b> The .NET SDK has been
/// stamping the source commit into every publish since the first one, as the metadata part of
/// <c>AssemblyInformationalVersion</c> - so the installed binaries on this host have carried
/// <c>1d5acb6</c> since 15:45 on 2026-08-23, which is exactly what CLAUDE.md says the install is.
/// Nobody had ever asked them. Every session instead copied a commit hash into prose by hand, and
/// that file records the count being <b>wrong three times and going stale once in the act of being
/// written down</b>. A fact re-derived by a person on every reading is a fact that drifts; this is
/// the argument that put every built-in default in <see cref="RecordingDefaults"/> and every
/// live-setting verdict in <see cref="LiveTunable"/>, applied to the one fact the product knows
/// about itself and had never been asked.</para>
///
/// <para><b>Why the heartbeat carries it rather than a process query.</b> The obvious way to ask
/// what build a running recorder is would be to find its process and read the version off its
/// executable. That does not work here and the reason is already written down: both live
/// processes run as SYSTEM, and CLAUDE.md records <c>Get-Process().Path</c> failing for exactly
/// that reason - "a check that is usually right is worse than no check when the question is which
/// account something runs as". So the recorder states its own build in
/// <see cref="Heartbeat.Build"/>, the way it states <see cref="HeartbeatCamera.Detecting"/>: the
/// process that knows is the one that says, and no reader needs a privilege to hear it.</para>
///
/// <para><b>Unstamped is a real answer and never an alarm.</b> A build from a source copy with no
/// git history carries no commit, and <see cref="BuildStamp.Stamped"/> is false rather than the
/// version being invented or a check failing. Same rule as <c>FfmpegProbe.ForAService</c> being
/// null off Windows: unsure is reported, not treated as a fault, because a check that fails on
/// every developer machine is a check people learn to skip.</para>
/// </summary>
/// <param name="Commit">
/// The full commit this was compiled from, or null when it was not stamped.
/// </param>
/// <param name="Dirty">
/// The working tree had uncommitted changes when this was built, so <paramref name="Commit"/>
/// names the commit it was <i>closest to</i> rather than what it contains.
///
/// <para>This is the half that had to be added rather than read, and it is the difference between
/// a version and a claim. SourceLink stamps whatever <c>HEAD</c> points at and says nothing about
/// the tree, so a build made over uncommitted edits reports a clean commit it does not contain -
/// a number that is correct about what it measured and silent about the question it is read for,
/// which is this file's oldest shape. <c>Directory.Build.props</c> asks git and appends
/// <c>.dirty</c>; where git is absent nothing is appended, so the answer degrades to the stamp
/// alone rather than to a false negative.</para>
/// </param>
public sealed record BuildStamp(string? Commit, bool Dirty)
{
    /// <summary>Whether this build knows which commit it came from at all.</summary>
    [JsonIgnore]
    public bool Stamped => Commit is not null;

    /// <summary>
    /// The commit as a person writes it - seven characters, matching <c>git log --oneline</c> and
    /// matching how CLAUDE.md has always spelled it. Null when unstamped.
    /// </summary>
    [JsonIgnore]
    public string? Short => Commit is null ? null
        : Commit.Length <= 7 ? Commit : Commit[..7];

    /// <summary>
    /// One line for a person, and never blank. An unstamped build says so rather than rendering as
    /// an empty column, because a version that is quietly absent reads as a version that agrees.
    /// </summary>
    public string Describe() => Commit is null
        ? "not stamped (built without git history)"
        : Dirty ? $"{Short} plus uncommitted changes" : Short!;

    /// <summary>
    /// Whether two builds are certainly the same code. Unstamped or dirty never matches anything,
    /// including itself: the question is only ever asked to decide whether a deploy would change
    /// something, and answering "no change" about a build that cannot prove what it contains is
    /// the reassuring direction, which is the one that must not be guessed.
    /// </summary>
    public bool SameCodeAs(BuildStamp other) =>
        Stamped && other.Stamped && !Dirty && !other.Dirty && Commit == other.Commit;
}

/// <summary>How a running recorder's build stands against the one asking.</summary>
public enum BuildAgreement
{
    /// <summary>Nothing is running, so there is nothing to compare and nothing to say.</summary>
    NotRunning,

    /// <summary>Certainly the same code.</summary>
    Same,

    /// <summary>Certainly different code, and both commits are known.</summary>
    Differs,

    /// <summary>
    /// The recorder reported no build at all, which is proof it predates this field - so it is
    /// certainly different code, and there is no way to say which.
    /// </summary>
    OlderUnnamed,

    /// <summary>
    /// One side or both cannot prove what they contain - unstamped, or built over uncommitted
    /// changes - so the question genuinely has no answer rather than a reassuring one.
    /// </summary>
    Unprovable
}

/// <summary>What a comparison found, and the one sentence a surface should print about it.</summary>
public sealed record BuildComparison(BuildAgreement Agreement, string Note)
{
    /// <summary>
    /// Whether this is worth interrupting somebody with. Deliberately false for
    /// <see cref="BuildAgreement.Same"/> and <see cref="BuildAgreement.NotRunning"/> and true for
    /// everything else, including the two uncertain answers - because the whole value of the
    /// field is catching a deploy whose restart did not happen, and an uncertain answer to that is
    /// the one somebody needs to go and resolve.
    /// </summary>
    public bool WorthSaying => Agreement is not (BuildAgreement.Same or BuildAgreement.NotRunning);
}

/// <summary>Reading a <see cref="BuildStamp"/>, off this process or off a file.</summary>
public static class Build
{
    /// <summary>Appended by <c>Directory.Build.props</c> when the tree had uncommitted changes.</summary>
    private const string DirtySuffix = ".dirty";

    private static BuildStamp? _current;

    /// <summary>
    /// What this running program is. Read off the entry assembly rather than off this one, so the
    /// web app reports the web app - a partial deploy that replaced one and not the other is a
    /// state worth being able to see rather than one to average over.
    /// </summary>
    public static BuildStamp Current => _current ??= FromAssembly(Assembly.GetEntryAssembly());

    /// <summary>
    /// What the build at <paramref name="path"/> is, without running it or loading it.
    ///
    /// <para>Via <c>FileVersionInfo</c> deliberately: loading the assembly to read an attribute
    /// would mean running a module resolver against a file whose whole reason for being asked
    /// about is that nobody is sure what it is yet. It is also what lets an installed build be
    /// asked about while it is running and owned by SYSTEM - a file read needs no privilege that a
    /// process query does.</para>
    /// </summary>
    public static BuildStamp Of(string path)
    {
        try
        {
            if (!File.Exists(path)) return new BuildStamp(null, false);
            return Parse(FileVersionInfo.GetVersionInfo(path).ProductVersion);
        }
        catch
        {
            // Unreadable is unstamped. A build nobody can ask about must not become an exception
            // on a path somebody is walking to find out what is installed.
            return new BuildStamp(null, false);
        }
    }

    /// <summary>
    /// What the recorder that is running is, against what is asking - the deploy question, stated
    /// so a surface can print it.
    ///
    /// <para><b>The state it exists to catch.</b> A deploy is two steps: replace the files, then
    /// restart the recorder. If the second silently fails, or somebody copies a build in by hand
    /// and means to restart it later, the install holds the new code and the property goes on
    /// being recorded by the old one. Every surface reports a healthy site, because it is one -
    /// it is just not the site anybody believes they are looking at. That is the same shape as the
    /// six blind cameras and the boot entry armed over nothing, and like both of those it was
    /// invisible rather than hard to see.</para>
    ///
    /// <para><b>A missing stamp is evidence here, unlike everywhere else.</b> The rule this file
    /// follows for <see cref="HeartbeatCamera.Detecting"/> and <see cref="Heartbeat.LiveTunables"/>
    /// is that what an older recorder did not say is not evidence of anything - because for those,
    /// silence meant "possibly doing the right thing and unable to mention it". This field is
    /// written unconditionally by every recorder that has it, so its absence is not silence: it is
    /// proof the running process predates it, and therefore proof the code differs. The one thing
    /// it cannot say is <i>which</i> build, hence <see cref="BuildAgreement.OlderUnnamed"/> rather
    /// than a guess.</para>
    ///
    /// <para><b>Uncertain is reported rather than rounded to agreement.</b> A dirty or unstamped
    /// build on either side gives <see cref="BuildAgreement.Unprovable"/> and is still worth
    /// saying, because "these might be the same" is exactly the answer somebody needs to go and
    /// settle before trusting a deploy - and rounding it to "same" would be the reassuring
    /// direction on the one question this exists to answer.</para>
    /// </summary>
    public static BuildComparison Compare(BuildStamp current, BuildStamp? recorder)
    {
        if (recorder is null)
            return new BuildComparison(BuildAgreement.OlderUnnamed,
                "The recorder that is running was built before it could say which build it is, so " +
                "it is certainly not this one. Restart it to pick this build up.");

        if (current.SameCodeAs(recorder))
            return new BuildComparison(BuildAgreement.Same,
                $"The running recorder is this build ({current.Describe()}).");

        if (!current.Stamped || !recorder.Stamped || current.Dirty || recorder.Dirty)
            return new BuildComparison(BuildAgreement.Unprovable,
                $"Cannot tell whether the running recorder is this build: it reports " +
                $"{recorder.Describe()} and this is {current.Describe()}. A build that cannot say " +
                "what it contains is not evidence that it matches.");

        return new BuildComparison(BuildAgreement.Differs,
            $"The running recorder is {recorder.Describe()} and this is {current.Describe()}, so " +
            "it has not been restarted since this build was put here.");
    }

    /// <summary>
    /// The same question asked of a heartbeat, with "nothing is running" as its own answer rather
    /// than folded into one of the disagreements.
    /// </summary>
    public static BuildComparison CompareTo(Heartbeat? beat) =>
        beat is null
            ? new BuildComparison(BuildAgreement.NotRunning, "No recorder is running.")
            : Compare(Current, beat.Build);

    private static BuildStamp FromAssembly(Assembly? assembly) =>
        Parse(assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion);

    /// <summary>
    /// Pull the commit out of an informational version. Pure, so the self-test can drive every
    /// shape without a build - which matters, because the shapes come from a toolchain rather than
    /// from anything written here, and the one that must not be misread is the plain <c>1.0.0</c>
    /// that a build with no git history produces.
    /// </summary>
    internal static BuildStamp Parse(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion)) return new BuildStamp(null, false);

        // "1.0.0+<sha>" - before the first '+' is the version nobody here sets, after it is the
        // build metadata SourceLink writes.
        var plus = informationalVersion.IndexOf('+');
        if (plus < 0 || plus == informationalVersion.Length - 1) return new BuildStamp(null, false);

        var metadata = informationalVersion[(plus + 1)..].Trim();

        var dirty = metadata.EndsWith(DirtySuffix, StringComparison.OrdinalIgnoreCase);
        if (dirty) metadata = metadata[..^DirtySuffix.Length];

        // Anything that is not a hex sha is not something to report as one. A toolchain that
        // starts putting a branch name or a date here should read as unstamped rather than have
        // this print it beside the word "commit".
        if (metadata.Length is < 7 or > 40) return new BuildStamp(null, dirty);
        foreach (var c in metadata)
            if (!Uri.IsHexDigit(c)) return new BuildStamp(null, dirty);

        return new BuildStamp(metadata.ToLowerInvariant(), dirty);
    }
}

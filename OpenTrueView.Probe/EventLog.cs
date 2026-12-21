using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>Who did something. Not a login - a login is one of the two things this can be.</summary>
/// <param name="Name">An account name, or the Windows user when somebody is at the console.</param>
/// <param name="Role">Their role at the time, which is not necessarily their role now.</param>
/// <param name="From">The address the request came from, or null for the command line.</param>
/// <param name="Console">
/// True when this came from the command line rather than the web app. Worth its own field rather
/// than being inferred from a null address: standing at this machine is strictly more power than
/// any account grants, so "the console did it" is a different fact from "an admin did it", and a
/// year from now nobody should have to work that out from an absent column.
/// </param>
public sealed record Actor(string Name, string? Role = null, string? From = null, bool Console = false)
{
    /// <summary>The command line, named by whoever is signed into Windows.</summary>
    public static Actor AtTheConsole()
    {
        var who = Environment.UserName is { Length: > 0 } name ? name : "?";
        return new Actor(who, Role: null, From: null, Console: true);
    }

    /// <summary>Something OpenTrueView did by itself - a sweep, a renewal, a start-up.</summary>
    public static readonly Actor System = new("opentrueview", Role: null, From: null);

    public string Describe => Console ? $"{Name} (console)" : Name;
}

/// <summary>One thing that happened, as it is written down.</summary>
public sealed record LoggedEvent
{
    public DateTimeOffset At { get; init; }

    /// <summary>A stable kebab slug from <see cref="EventLog"/>, never a sentence.</summary>
    public string Did { get; init; } = "";

    public string Who { get; init; } = "";
    public string? Role { get; init; }
    public string? From { get; init; }
    public bool Console { get; init; }

    /// <summary>What it was done to: a clip id, a camera id, an account name, a path.</summary>
    public string? What { get; init; }

    /// <summary>A sentence for a person. Never a value that could be a secret.</summary>
    public string? Note { get; init; }

    [JsonIgnore]
    public string Actor => Console ? $"{Who} (console)" : Who;
}

/// <summary>
/// What was done to this site, and by whom.
///
/// <para><b>Why now.</b> This was the last item on the backlog blocked on something else: until
/// 2026-08-20 there were no accounts, so the "who" half had nowhere to come from. There are now,
/// and the point of having them is that a year from now the question about protected evidence is
/// who decided to protect it - and until this commit the only answer anywhere was whatever
/// somebody typed into a hold's own marker.</para>
///
/// <para><b>What goes in it, and what deliberately does not.</b> The soak settled the shape of
/// this: twelve hours of healthy operation produced 45 error lines and all of them were in the
/// first second, so a log of everything is a log nobody opens. What belongs here is the small set
/// of things that are <i>hard to reconstruct afterwards</i> - a hold released, the storage root
/// moved, a camera removed, a password changed, a run of failed sign-ins, an export handed over,
/// and the moment this app first listened on an address that was not loopback. Clips, segments,
/// retention sweeps and camera reconnects are not events; they are the job, and the footage tree
/// already records them.</para>
///
/// <para><b>It never throws and it never blocks anything.</b> Releasing a hold must not fail
/// because a log file is locked, and an audit trail that can refuse the action it is auditing is
/// worse than none. Every write returns whether it landed and callers carry on regardless.</para>
///
/// <para>Beside <c>opentrueview.json</c> like the accounts and the certificate, and specifically
/// <b>not</b> under the footage root - one of the events it records is the footage root moving,
/// and a log that relocates itself when the thing it is logging changes is a log with a hole in
/// it exactly where the interesting entry should be.</para>
/// </summary>
public static class EventLog
{
    // The vocabulary. Slugs rather than sentences, because the sentence is a rendering and this is
    // the thing filtered on - the same distinction the trigger topics had to learn, where a string
    // assembled for a person to read got matched on by a machine and matched nothing.
    /// <summary>
    /// The recorder being started or stopped from the web app.
    ///
    /// <para>Worth an entry for the same reason a legal hold is: a stopped recorder means the
    /// property was not being recorded, and a year later "why is there no footage of that
    /// afternoon" has exactly one honest answer, which is this line.</para>
    /// </summary>
    public const string RecorderStarted = "recorder-started";
    public const string RecorderStopped = "recorder-stopped";

    /// <summary>
    /// Whether the recorder comes back by itself after a restart, being turned on or off.
    ///
    /// <para>A different question from the two above and worth its own line, because it is a
    /// standing decision rather than an action: a stop says the property was not recorded that
    /// afternoon, and this says whether anybody would have noticed. It is also the change most
    /// likely to be made once and forgotten - somebody removes the entry to test something and
    /// the next power cut is the thing that finds out.</para>
    /// </summary>
    public const string AutostartChanged = "autostart-changed";

    public const string SignedIn = "signed-in";
    public const string SignInRefused = "sign-in-refused";
    public const string SignedOut = "signed-out";

    public const string AccountCreated = "account-created";
    public const string AccountRemoved = "account-removed";
    public const string AccountRoleChanged = "account-role-changed";
    public const string AccountDisabled = "account-disabled";
    public const string AccountEnabled = "account-enabled";
    public const string PasswordChanged = "password-changed";

    /// <summary>
    /// An API token issued or revoked. Squarely inside this log's criterion: a token is a
    /// standing credential that works at three in the morning with nobody signed in, so "what
    /// could reach this site, and since when" is unanswerable anywhere else - the token itself is
    /// never stored, only its hash. A failed token presentation is deliberately NOT an entry: a
    /// misconfigured client retries forever, and a bounded log full of one machine's retry loop
    /// is how the entry that matters gets rolled away.
    /// </summary>
    public const string TokenIssued = "token-issued";
    public const string TokenRevoked = "token-revoked";

    public const string HoldPlaced = "hold-placed";
    public const string HoldReleased = "hold-released";
    public const string Exported = "exported";

    public const string StorageRootMoved = "storage-root-moved";
    public const string RetentionChanged = "retention-changed";
    public const string CameraAdded = "camera-added";
    public const string CameraRemoved = "camera-removed";
    public const string CameraPasswordSet = "camera-password-set";
    public const string CameraTuned = "camera-tuned";
    public const string CamerasReordered = "cameras-reordered";

    /// <summary>
    /// A rescan moved a stored profile. The config pins what each camera <i>is</i> - codec,
    /// picture size, frame rate, GOP - and a rescan is the one verb that rewrites that from the
    /// camera itself. The day this entry matters is the day footage on either side of a date
    /// decodes differently, and it is the only thing that would connect the two: the config
    /// holds the current answer alone. Silent until 2026-08-24, when a rescan carried this
    /// site's first encoder change (OFFICE 1, H265 to H264) into the live config with nothing
    /// anywhere saying so - a sixth silent console verb the slug sweep could not find, because
    /// no slug existed to count.
    /// </summary>
    public const string CameraRescanned = "camera-rescanned";

    /// <summary>
    /// A camera taken out of service, or put back.
    ///
    /// <para><b>This is the entry that outlives its own evidence</b>, which is why it belongs in
    /// a log that deliberately records almost nothing. A <i>removed</i> camera keeps its footage
    /// for ever - retention only sweeps a directory whose camera is still configured - so the
    /// tree is itself a record that the camera existed. A <b>disabled</b> one is still
    /// configured, so retention goes on expiring it on the ordinary clock while nothing new is
    /// ever written. One retention period later there is no footage, no folder worth opening, and
    /// nothing anywhere on this site to say the camera was ever recording. This line is the only
    /// thing left, and on a 14-day policy it is the only thing left within a fortnight.</para>
    ///
    /// <para>It is squarely inside this log's own criterion - the handful of things that are hard
    /// to reconstruct afterwards - and it was <b>silent on both surfaces</b> until 2026-08-24.
    /// That makes it different in kind from the five swept the day before, which were drift
    /// between the console and the settings page: this one nobody wrote at all, so counting slugs
    /// against the files that write them could not have found it. Symmetric silence is invisible
    /// to a sweep aimed at asymmetry, and the only thing that finds it is asking what else meets
    /// the criterion.</para>
    ///
    /// <para>Two slugs rather than one carrying a direction, unlike <see cref="AiChanged"/>: the
    /// slug is the thing filtered on, and <i>"when did this camera stop being recorded"</i> is the
    /// question somebody actually arrives with. It is the same split the accounts already make
    /// between <see cref="AccountDisabled"/> and <see cref="AccountEnabled"/>, for the same
    /// reason.</para>
    /// </summary>
    public const string CameraDisabled = "camera-disabled";
    public const string CameraEnabled = "camera-enabled";

    /// <summary>
    /// The object detector was pointed somewhere else, or switched off.
    ///
    /// <para>Worth a line for the same reason the storage root is: it changes what the site does
    /// with what it sees, and on <c>gate</c> it changes what gets recorded at all. A year from
    /// now, "why is there no footage of the fourteenth" and "somebody changed the classifier on
    /// the twelfth" are the same question, and nothing else on the site would connect them.</para>
    /// </summary>
    public const string AiChanged = "ai-changed";

    /// <summary>The dynamic-DNS arrangement changed - which name follows this site's address, or
    /// that none does any more. Inside the log's criterion the same way ai-changed is: a standing
    /// arrangement with something outside the site, hard to reconstruct afterwards.</summary>
    public const string DdnsChanged = "ddns-changed";

    /// <summary>
    /// Somebody talked through a camera's speaker.
    ///
    /// <para>This one meets the log's criterion harder than anything else it carries. A hold
    /// leaves a marker on disk, an export leaves a file, a config change leaves the config - but
    /// talkback deliberately records nothing, so <b>this entry is the only evidence anywhere that
    /// a voice went into the property at all</b>. Without it the act is unreconstructable by
    /// construction rather than by accident.</para>
    /// </summary>
    public const string Talked = "talked";

    /// <summary>
    /// A camera that was pointed somewhere else.
    ///
    /// <para>Its own entry rather than a note on something else, because it is the only act here
    /// that leaves <b>physical state behind</b>. Talkback is over when it ends and the log entry
    /// is the only record it happened at all; a move ends with the camera still pointing where it
    /// was left, indefinitely, and nothing on the camera says who left it there. So the question
    /// this answers - "why is this camera looking at the wrong thing" - is one somebody arrives
    /// with days later, and the footage that would have shown the change is footage of somewhere
    /// else.</para>
    /// </summary>
    public const string CameraMoved = "camera-moved";

    /// <summary>
    /// A camera sent back to one of its own saved positions. Its own slug rather than a note on
    /// camera-moved, because the question somebody arrives with is different: a nudge asks who
    /// changed the view, and this asks who put it back - and on this fleet the second is the only
    /// one that lands the camera anywhere definite.
    /// </summary>
    public const string CameraSentToPreset = "camera-preset-recalled";

    /// <summary>
    /// A camera's own web interface opened through OpenTrueView's camera-page port.
    ///
    /// <para>What is changed there is the camera's own business and nothing here can see it -
    /// the page is passed through, not read - so this line is the only record that somebody had
    /// that camera's admin page open, and when, and from where.</para>
    /// </summary>
    public const string CameraPageOpened = "camera-page-opened";

    /// <summary>An authenticator app added to an account, or taken off it - by its owner, or by
    /// an administrator for somebody who lost their phone. Either changes what a stolen password
    /// is worth, which is the whole of why it is recorded.</summary>
    public const string SecondStepAdded = "second-step-added";
    public const string SecondStepRemoved = "second-step-removed";

    /// <summary>Who must give a code at sign-in, changed. A standing decision about the site.</summary>
    public const string SignInPolicyChanged = "sign-in-policy-changed";

    /// <summary>A firewall rule added from the Remote access tab - a port opened on this machine,
    /// which is exactly the kind of change somebody needs to find the author of later.</summary>
    public const string FirewallChanged = "firewall-changed";

    public const string WebStarted = "web-started";
    public const string CertificateReplaced = "certificate-replaced";

    /// <summary>
    /// Where it stops growing. Two files, so the oldest half is still there when somebody asks
    /// what happened last month - and bounded, because a file that grows for ever is a file
    /// nobody opens and eventually a disk nobody expected to fill.
    /// </summary>
    public const long RollAtBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private static readonly Lock Gate = new();

    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_EVENTLOG") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var beside = Path.GetDirectoryName(OpenTrueViewConfig.ResolvePath());
        return Path.Combine(beside ?? ".", "events.jsonl");
    }

    private static string RolledPath(string path) => path + ".1";

    /// <summary>
    /// Write one down. Returns false if it could not be written, which callers ignore on purpose:
    /// see the class note.
    /// </summary>
    public static bool Write(
        string did, Actor actor, string? what = null, string? note = null, string? path = null)
    {
        var entry = new LoggedEvent
        {
            At = DateTimeOffset.Now,
            Did = did,
            Who = actor.Name,
            Role = actor.Role,
            From = actor.From,
            Console = actor.Console,
            What = what,
            Note = note
        };

        return Append(entry, path);
    }

    public static bool Append(LoggedEvent entry, string? path = null)
    {
        path ??= ResolvePath();

        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
                Roll(path);

                var line = JsonSerializer.Serialize(entry, Json) + "\n";

                // FileShare.ReadWrite, and this is the lesson the soak taught about the recorder
                // rather than a detail: a file opened exclusively while it is being written is a
                // file nothing else on the machine can read, and the whole point of an audit trail
                // is that somebody else can read it while the thing being audited is still running.
                // The other writer is the web app - the recorder's CLI and the server both append.
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        using var file = new FileStream(
                            path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                        using var writer = new StreamWriter(file);
                        writer.Write(line);
                        return true;
                    }
                    catch (IOException) when (attempt < 4)
                    {
                        // Two processes appending at once. Rare, short, and worth waiting out
                        // rather than dropping the entry.
                        Thread.Sleep(20 * (attempt + 1));
                    }
                }
            }
        }
        catch
        {
            return false;
        }
    }

    private static void Roll(string path)
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length < RollAtBytes) return;

            var rolled = RolledPath(path);
            if (File.Exists(rolled)) File.Delete(rolled);
            File.Move(path, rolled);
        }
        catch
        {
            // A log that cannot roll is a log that grows, which is much the better failure of
            // the two available here.
        }
    }

    /// <summary>
    /// Newest first. Reads the rolled half too, so a question about last month is not silently
    /// answered with this month.
    /// </summary>
    public static List<LoggedEvent> Read(
        int? days = null, string? who = null, string? did = null, int limit = 500, string? path = null)
    {
        path ??= ResolvePath();

        var since = days is { } d ? DateTimeOffset.Now.Date.AddDays(-(d - 1)) : (DateTimeOffset?)null;
        var found = new List<LoggedEvent>();

        // Newest file first, and each file read backwards, so `limit` cuts the oldest rather than
        // the newest - a listing that truncates the entries somebody is looking for is worse than
        // one that says there are more.
        foreach (var file in new[] { path, RolledPath(path) })
        {
            if (found.Count >= limit) break;
            if (!File.Exists(file)) continue;

            foreach (var line in ReadLines(file).AsEnumerable().Reverse())
            {
                if (found.Count >= limit) break;
                if (line.Length == 0) continue;

                LoggedEvent? entry;
                try { entry = JsonSerializer.Deserialize<LoggedEvent>(line, Json); }
                catch (JsonException) { continue; }

                if (entry is null) continue;
                if (since is { } start && entry.At < start) continue;
                if (who is { Length: > 0 } && !string.Equals(entry.Who, who, StringComparison.OrdinalIgnoreCase)) continue;
                if (did is { Length: > 0 } && !entry.Did.Contains(did, StringComparison.OrdinalIgnoreCase)) continue;

                found.Add(entry);
            }
        }

        return found;
    }

    /// <summary>Shared with the writer's file sharing, so reading never trips over a live append.</summary>
    private static List<string> ReadLines(string file)
    {
        var lines = new List<string>();

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = new StreamReader(stream);

        while (reader.ReadLine() is { } line) lines.Add(line);

        return lines;
    }
}

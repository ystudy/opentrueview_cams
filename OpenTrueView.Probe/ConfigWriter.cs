using System.Security.AccessControl;
using System.Security.Cryptography;

namespace OpenTrueView.Probe;

/// <summary>
/// What <c>opentrueview.json</c> said when it was read, so a save can tell whether anything else
/// has written it since.
///
/// <para>Content rather than a modification time, and that is not fussiness. The whole class of
/// failure this exists to catch is two writes inside a few milliseconds of each other, and
/// filesystem timestamp granularity is coarser than that on several of the filesystems this
/// product runs on - so an mtime stamp would agree with itself in exactly the case it is being
/// asked about. A hash answers the question actually being asked, which is <i>is this file still
/// byte-for-byte what I read</i>, and hashing ten kilobytes costs microseconds.</para>
///
/// <para>The path is part of it because a config read from one file and saved to another is a
/// deliberate thing that several commands do - <c>config init</c>, the self-test's fixtures, a
/// scratch site under <c>OPENTRUEVIEW_CONFIG</c> - and a stamp taken somewhere else says nothing
/// at all about the file being written.</para>
/// </summary>
public sealed record ConfigStamp(string Path, string Hash)
{
    /// <summary>
    /// The stamp of what is on disk now, or null where there is no file - which is itself an
    /// answer, and a different one from a file that could not be read.
    /// </summary>
    public static ConfigStamp? Of(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;

            // Shared for reading and for deletion, so taking a stamp can never be the reason a
            // File.Replace fails underneath somebody else.
            using var file = new FileStream(
                path, FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            return new ConfigStamp(Full(path), Convert.ToHexString(SHA256.HashData(file)));
        }
        catch (IOException)
        {
            return null;
        }
    }

    /// <summary>Whether this stamp is about the file at <paramref name="path"/> at all.</summary>
    public bool IsAbout(string path) =>
        string.Equals(Path, Full(path), StringComparison.OrdinalIgnoreCase);

    private static string Full(string path) => System.IO.Path.GetFullPath(path);
}

/// <summary>
/// Raised when the config on disk is not the one that was read, so the save was refused rather
/// than allowed to overwrite somebody else's change.
///
/// <para>This is the loud half of the fix, and it is the thing a retry on the sharing violation
/// would have hidden: two requests that each load, modify and save can interleave so that the
/// second write lands whole and the first change is simply gone, with both callers reporting
/// success. A refusal costs somebody a click. A lost update costs a camera that quietly went
/// back to where it was, and nothing anywhere says so.</para>
/// </summary>
public sealed class ConfigChangedException(string path) : IOException(
    $"{path} was changed by something else while this change was being made, so nothing was " +
    "written - saving would have thrown that other change away. Nothing here is broken: read it " +
    "again and repeat the change.")
{
    public string Path { get; } = path;
}

/// <summary>
/// Raised when the lock could not be taken in time. Deliberately distinct from a conflict: a
/// conflict means somebody else's change landed, and this means nobody's did.
/// </summary>
public sealed class ConfigBusyException(string path, TimeSpan waited) : IOException(
    $"{path} is being written by something else and did not come free within " +
    $"{waited.TotalSeconds:0.#}s, so nothing was written. If nothing else is running then a " +
    "process holding it has hung; nothing here needs repairing, and the change can be repeated.")
{
    public string Path { get; } = path;
}

/// <summary>
/// Serialises load-modify-save on the config, across processes.
///
/// <para><b>The fault.</b> Every surface that changes a setting does <c>Load()</c>, modifies,
/// then <c>Save()</c> - the settings page, the wall's reorder control, <c>config set</c>, the
/// object detector panel. Two of those at once break in two ways, and only the first is visible.
/// The visible one is a sharing violation: two <c>File.Replace</c> calls on one target, and the
/// loser gets <i>the process cannot access the file because it is being used by another
/// process</i>. The invisible one is worse. Two load-modify-saves that interleave both succeed,
/// the second write wins whole, and the first change is gone while its response cheerfully
/// reports the order or the setting it computed.</para>
///
/// <para><b>Why not a retry.</b> The obvious repair is to retry the replace on the sharing
/// violation, the way <see cref="EventLog"/> already retries an append. It is the wrong answer
/// here and it is worth writing down why, because it looks right: a retry converts the loud
/// failure into the silent one. Both writes succeed, one of them means nothing, and nothing
/// anywhere says which. An append has no such problem - two appends both belong in the file -
/// which is why the same technique is correct in another class and wrong in this one.</para>
///
/// <para><b>Two mechanisms, because they answer different questions.</b></para>
///
/// <list type="bullet">
///   <item><b>A lock file beside the config</b> makes the whole load-modify-save atomic, so the
///   interleave cannot happen at all and neither can the collision. It is cross-process, which
///   an in-process lock is not - <c>config set</c> writes this file from another process
///   entirely, so an in-process lock would close the case between two browser tabs and leave the
///   case between a browser and a console wide open.</item>
///
///   <item><b>A stamp taken at <c>Load</c> and checked at <c>Save</c></b> catches the paths that
///   genuinely cannot hold a lock for their whole span. Adding a camera probes it over the
///   network first, and writing an encoder setting can take twenty seconds against the camera;
///   holding a cross-process lock across that would stall every other writer on the site,
///   including a console somebody is typing at. Those do their slow work optimistically and are
///   refused at the end if the ground moved, which is the compare-and-swap half.</item>
/// </list>
///
/// <para>The lock prevents; the stamp detects. Anything that goes through <see cref="Update"/>
/// never sees a conflict, because its read is inside the lock. Anything that does not is at
/// worst refused, and never silently discarded.</para>
///
/// <para><b>The lock is a file of its own and is never read, written or deleted.</b> Locking the
/// config itself would be wrong twice over: <c>File.Replace</c> needs the target free, and an
/// exclusively-held config is a config nothing else on the machine can read - which is the
/// lesson the soak taught about the recorder holding its own footage open. Deleting the lock
/// file would be wrong too, and quietly: on Unix the lock belongs to the inode, so a process
/// that removed it and created another would be holding a lock nobody else is contending for.
/// It is made once and left there.</para>
///
/// <para><b>Nothing is ever left stale.</b> The lock is an ordinary exclusive file handle, so
/// the operating system releases it when the handle closes - including when the process holding
/// it dies. There is no owner recorded in it and no expiry to get wrong, because there is
/// nothing to clean up.</para>
///
/// <para><b>It is per config, not per machine.</b> The lock sits beside the file it guards, so
/// two processes pointed at different sites through <c>OPENTRUEVIEW_CONFIG</c> do not queue
/// behind each other and two pointed at the same one do. That is the same invariant every other
/// file here follows by resolving beside the config, and it is what keeps a scratch site from
/// serialising against the live one.</para>
/// </summary>
public static class ConfigWriter
{
    /// <summary>
    /// How long to wait for the lock before giving up.
    ///
    /// <para>Generous, because the honest hold is milliseconds - read ten kilobytes, run a pure
    /// change, write and replace - so anything approaching this is a hung process rather than
    /// contention, and waiting longer would not help. Bounded rather than infinite for the same
    /// reason: a settings page that hangs for ever is worse than one that says the file is
    /// busy.</para>
    /// </summary>
    public static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>The lock beside a given config.</summary>
    public static string LockPathFor(string configPath) => configPath + ".lock";

    /// <summary>
    /// The config this thread is currently holding the lock for, so a <c>Save</c> reached from
    /// inside a change writes rather than deadlocking against a handle this very thread holds.
    /// </summary>
    [ThreadStatic] private static string? _held;

    /// <summary>Whether this thread already holds the lock for <paramref name="path"/>.</summary>
    internal static bool Holds(string path) =>
        _held is not null &&
        string.Equals(_held, Path.GetFullPath(path), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Loads the config, applies <paramref name="change"/> and saves the result, with the whole
    /// of that inside the lock - so nothing else can read the same starting point and write over
    /// the answer.
    ///
    /// <para>Returning null from <paramref name="change"/> means do not write, which is how a
    /// refusal is expressed: the validation that decides it has to see the same config that
    /// would have been stored, so it belongs inside rather than in front.</para>
    ///
    /// <para><paramref name="stored"/> runs after the write has landed and outside the lock, and
    /// exists so an audit entry cannot be written for a save that did not happen. This project
    /// has already paid once for entries describing something that never took place, and that
    /// ordering is not a thing to leave every caller to remember.</para>
    /// </summary>
    /// <returns>Whatever <paramref name="change"/> computed alongside the config it stored.</returns>
    /// <param name="orCreate">
    /// Start from an empty config where there is no file yet, rather than refusing. Opt-in and
    /// never the default: for every settings endpoint a missing config is a fault worth reporting,
    /// and only the add-a-camera path is legitimately the thing that brings a site into existence.
    /// </param>
    /// <summary>
    /// Run immediately after a write lands, before <paramref name="stored"/> and while the lock is
    /// still held.
    ///
    /// <para>It exists for one caller. The web app memoises the config for reads, and that memo has
    /// to be told the moment a write commits, or the very next request serves the copy this write
    /// just replaced - a page that saves a setting and then reads back the value it overwrote.
    /// Before the lock, every endpoint called <c>ConfigDirectory.Changed()</c> by hand beside its
    /// own <c>Save()</c>; converting them to <see cref="Update"/> would have meant carrying that
    /// call into nine separate closures, and the tenth endpoint written next year would silently
    /// not have it. That is the "remember to add it to the list" shape this codebase inverts
    /// everywhere else, so it is inverted here too: the invalidation belongs to the act of
    /// writing, not to each caller's memory.</para>
    ///
    /// <para>A hook rather than a direct call, because the memo lives in the web app and this does
    /// not - the recorder is referenced BY the web app and never the other way round. Null in the
    /// recorder and in the self-test, neither of which has a memo to invalidate.</para>
    /// </summary>
    public static Action? Committed;

    public static T Update<T>(
        Func<OpenTrueViewConfig, (OpenTrueViewConfig? Store, T Result)> change,
        Action? stored = null,
        string? path = null,
        bool orCreate = false)
    {
        path = Path.GetFullPath(path ?? OpenTrueViewConfig.ResolvePath());

        using (Acquire(path))
        {
            // Asked inside the lock, so "there is no config" and "I am creating one" cannot be
            // separated by another process doing the same thing.
            var starting = orCreate && !File.Exists(path)
                ? new OpenTrueViewConfig()
                : OpenTrueViewConfig.Load(path);

            var (store, result) = change(starting);

            if (store is null) return result;

            // Written unconditionally rather than through the stamp check: the read happened
            // inside this lock, so there is nothing a stamp could add that the lock has not
            // already guaranteed - and a change is free to build a whole new record with `with`,
            // which may carry no stamp at all.
            store.Write(path);

            // Before `stored`, and before the result leaves this method: everything downstream -
            // an audit entry, the response the caller is about to send - must see the config that
            // was just written rather than the one it replaced.
            Committed?.Invoke();

            stored?.Invoke();
            return result;
        }
    }

    /// <summary>
    /// Holds the lock for the whole of a command that loads, prints and saves as it goes.
    ///
    /// <para>This is <see cref="Update"/>'s guarantee in the shape the console verbs are actually
    /// written in. They interleave printing with the change - explaining what they are about to
    /// do, warning about a running recorder, listing what an override costs - so folding them into
    /// a lambda that returns a config would be a large restructure of code that works, for no gain
    /// over one line at the top.</para>
    ///
    /// <para>Without it a console command racing the settings page is <i>refused</i> rather than
    /// losing anything, which is safe and is not the same as right: measured on 2026-08-24, eight
    /// concurrent <c>config set</c> processes produced one write and seven refusals. With it they
    /// queue, and all eight land.</para>
    ///
    /// <para>Deliberately not used by <c>config tune</c>, which spends up to twenty seconds
    /// measuring a camera's real keyframe spacing. Holding a cross-process lock for that long
    /// would stall the settings page and every other console on the site, so it stays on the
    /// stamp - optimistic, and refused at the end if the ground moved.</para>
    /// </summary>
    public static IDisposable Hold(string? path = null) =>
        Acquire(path ?? OpenTrueViewConfig.ResolvePath());

    /// <summary>
    /// Takes the lock, waiting for it. Dispose the handle to release it; so does the process
    /// ending, which is why there is nothing to clean up after a crash.
    /// </summary>
    internal static IDisposable Acquire(string path)
    {
        path = Path.GetFullPath(path);

        // Reentrant within a thread, so a Save reached from inside an Update writes rather than
        // deadlocking against a handle this very thread is holding.
        if (Holds(path)) return new Nothing();

        var lockPath = LockPathFor(path);

        if (Path.GetDirectoryName(lockPath) is { Length: > 0 } dir) Directory.CreateDirectory(dir);

        var deadline = DateTime.UtcNow + Wait;

        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var fresh = !File.Exists(lockPath);

                var file = new FileStream(
                    lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                    bufferSize: 1, FileOptions.None);

                // A lock nobody else can take is not a lock, it is an outage. Whoever creates
                // this file first decides who may ever write the config again, and on Windows a
                // file created under ProgramData inherits Users:ReadAndExecute - so a service
                // running as SYSTEM getting here first locks every ordinary console out of
                // 'config set' permanently, with nothing on the machine looking wrong.
                //
                // That is not hypothetical: it happened on this site, and the console reported it
                // as a busy file for ten seconds at a time. So the lock is given the same access
                // as the thing it guards, which makes "anyone who may write the config may take
                // the lock" true by construction rather than by whoever ran first.
                if (fresh) MatchConfigAccess(lockPath, path);

                _held = path;
                return new Release(file, path);
            }
            catch (Exception ex) when (Contended(ex))
            {
                // The honest hold is milliseconds, so short waits that grow a little: long
                // enough not to spin a core, short enough that the ordinary case is
                // indistinguishable from no lock at all.
                if (DateTime.UtcNow >= deadline)
                {
                    // WHICH failure it was decides what to say, and getting this wrong cost a
                    // live site an afternoon. A sharing violation is an IOException and clears
                    // by itself; an UnauthorizedAccessException is the ACL refusing, and no
                    // amount of waiting will change it. Reporting the second as the first sends
                    // somebody hunting a hung process that does not exist, on a site where the
                    // real answer is that this account cannot open the lock file at all.
                    if (ex is UnauthorizedAccessException) throw new ConfigLockDeniedException(path, lockPath);

                    throw new ConfigBusyException(path, Wait);
                }

                Thread.Sleep(Math.Min(5 * (attempt + 1), 50));
            }
        }

        // Both are retried, because a transient can wear either coat and waiting costs nothing.
        // What they are NOT is the same answer - see the deadline above, which is where the two
        // part company and where the message is chosen.
        static bool Contended(Exception ex) => ex is IOException or UnauthorizedAccessException;
    }

    /// <summary>
    /// Gives a newly created lock file the same access as the config it guards.
    ///
    /// <para>Best-effort and deliberately silent on failure: a lock that could be taken is worth
    /// more than a lock with tidy permissions, and an exception here would fail a write that had
    /// otherwise succeeded. Windows only - elsewhere the mode comes from the umask and the
    /// question does not arise in this form.</para>
    /// </summary>
    private static void MatchConfigAccess(string lockPath, string configPath)
    {
        if (!OperatingSystem.IsWindows()) return;

        try
        {
            if (!File.Exists(configPath)) return;

            // The config's DACL, not its owner: copying an owner needs a privilege this process
            // may not have, and what matters is who can open the file.
            var from = new FileInfo(configPath).GetAccessControl(AccessControlSections.Access);
            var to = new FileInfo(lockPath).GetAccessControl(AccessControlSections.Access);

            to.SetSecurityDescriptorSddlForm(
                from.GetSecurityDescriptorSddlForm(AccessControlSections.Access),
                AccessControlSections.Access);

            new FileInfo(lockPath).SetAccessControl(to);
        }
        catch
        {
            // Nothing to do about it here, and nothing worth failing the write for.
        }
    }

    private sealed class Release(FileStream file, string path) : IDisposable
    {
        public void Dispose()
        {
            if (string.Equals(_held, path, StringComparison.OrdinalIgnoreCase)) _held = null;
            file.Dispose();
        }
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose() { }
    }
}

/// <summary>
/// Raised when the lock file cannot be opened because the ACL forbids it - as distinct from
/// <see cref="ConfigBusyException"/>, which means somebody else is mid-write and will finish.
///
/// <para>Its own type because the remedies share nothing. A busy config is waited out; a denied
/// one never clears, and the fix is a permission on a file rather than finding a process. Told
/// apart only at the deadline, because a transient can present either way and waiting is cheap.</para>
/// </summary>
public sealed class ConfigLockDeniedException(string path, string lockPath) : Exception(
    $"{path} could not be locked: this account is not allowed to open {System.IO.Path.GetFileName(lockPath)}, " +
    "so nothing was written. Nothing is holding it and waiting will not help - the lock file was " +
    "created by another account (a service running as SYSTEM, most likely) and does not grant this " +
    "one write access. Grant it, or delete the lock file from an elevated console and let the next " +
    "write recreate it.")
{
    public string Path { get; } = path;
    public string LockPath { get; } = lockPath;
}

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>
/// One camera as the installer configured it.
///
/// Both stream choices are stored explicitly rather than re-derived at run time. The fleet
/// survey settled that: the usable second stream differs per unit (1280x720 on .21, but only
/// 320x240 on .27 and .45), and on several cameras the *third* profile beats the second. A
/// rule that picked "profile index 1" would quietly record the wrong stream on half the fleet,
/// and nobody would notice until they needed the footage.
/// </summary>
public sealed record CameraConfig
{
    /// <summary>Stable handle used on the command line and, later, as the DB key.</summary>
    public string Id { get; init; } = "";

    /// <summary>What a human calls it. "Front gate", not "192.168.20.17".</summary>
    public string Name { get; init; } = "";

    public string Host { get; init; } = "";
    public bool Enabled { get; init; } = true;

    /// <summary>
    /// Cached from discovery so start-up does not re-probe ports 80 and 8000 on every camera.
    /// Reolink answers on 8000, which cost a day of believing ONVIF was switched off.
    /// </summary>
    public string? DeviceServiceUrl { get; init; }

    public string? EventsUrl { get; init; }

    /// <summary>
    /// The camera's MAC address, when it would say. Which camera this is, as opposed to where it
    /// is: on DHCP a unit that returns on a different address is otherwise indistinguishable from
    /// a different unit, and four cameras on this fleet share a model string. Null is normal -
    /// nothing depends on it.
    /// </summary>
    public string? Mac { get; init; }

    /// <summary>
    /// What audio this camera offered on its record stream, as the SDP described it - e.g.
    /// <c>PCMA 8000 Hz</c>. Null means it offered none, or has not been probed since this was
    /// added.
    ///
    /// <para>Recorded so the settings page can say "this would record silence" before somebody
    /// ticks the box. Three of the fourteen here offer no audio track at all and a fourth offers
    /// one only on its main stream, and none of that is visible from the ONVIF
    /// AudioEncoderConfiguration - which several of them populate fully while sending nothing.
    /// The standing rule again: ONVIF is a statement of intent, the SDP is what arrives.</para>
    /// </summary>
    public string? Audio { get; init; }

    public string Username { get; init; } = "";
    public Secret Password { get; init; } = Secret.Plain("");

    /// <summary>Main stream: what evidence is recorded from.</summary>
    public ProfileRef? Record { get; init; }

    /// <summary>Substream: the live wall, and later our own motion detection.</summary>
    public ProfileRef? View { get; init; }

    /// <summary>Per-camera departures from the site defaults. Null members inherit.</summary>
    public RecordingOverrides? Tuning { get; init; }

    /// <summary>
    /// Whether to trust the camera's own person/vehicle labels as a trigger filter.
    /// Only one camera in the surveyed fleet advertises real classification, so this is a
    /// per-camera optimisation and never a fleet-wide assumption.
    /// </summary>
    public string[]? ObjectClasses { get; init; }

    /// <summary>
    /// Which ONVIF topics count as a trigger on this camera. Null uses the built-in
    /// classification, which is right almost everywhere; this is the escape hatch for a
    /// camera whose detector topic nothing recognises. 'config check' names the topics a
    /// camera actually sent, which is where the value for this comes from.
    /// </summary>
    public string[]? TriggerTopics { get; init; }

    /// <summary>
    /// Set when this camera's own NTP client has been observed to set its clock wrong, so
    /// 'config time' keeps it in Manual and re-seeds it instead of handing it back to NTP.
    ///
    /// Discovered rather than configured, and then pinned - the same rule the record profile
    /// follows. Recomputing it every run would mean switching three cameras to NTP, watching
    /// them jump seven hours, and switching them back, every single time.
    /// </summary>
    public bool? ClockManual { get; init; }

    /// <summary>
    /// Set when this camera has been observed to discard clock writes entirely - not the mode,
    /// not the zone, not even the time itself. 'config time' then reads it and reports its
    /// drift, and does not pretend it can do anything about it.
    ///
    /// The four Reolinks are all like this, which makes the clock the fourth thing they accept
    /// and ignore after the encoder configuration, the motion topics and the time source. Their
    /// clocks have to be set in Reolink's own app.
    ///
    /// Pinned rather than rediscovered for a reason a scheduled task makes obvious: without it
    /// four cameras report a failed write on every single run, and a task that always exits
    /// non-zero is a failure signal nobody reads.
    /// </summary>
    public bool? ClockReadOnly { get; init; }

    [JsonIgnore]
    public string Display => string.IsNullOrWhiteSpace(Name) ? Id : $"{Name} ({Id})";
}

/// <summary>A stream profile pinned at config time, with enough detail to explain itself.</summary>
public sealed record ProfileRef
{
    public string Token { get; init; } = "";
    public string Name { get; init; } = "";
    public string Uri { get; init; } = "";
    public string? Codec { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public double Fps { get; init; }
    public int GovLength { get; init; }

    /// <summary>kbps as the camera reports it. 0 when it did not say.</summary>
    public int Bitrate { get; init; }

    /// <summary>
    /// The Media2 *encoder configuration* token, which is not the profile token and is what
    /// 'config tune' has to address to change frame rate, GOP or bitrate.
    /// </summary>
    public string? EncoderToken { get; init; }

    [JsonIgnore]
    public double GopSeconds => Fps > 0 ? GovLength / Fps : 0;

    [JsonIgnore]
    public string Summary =>
        $"{Width}x{Height} {Codec ?? "?"} @ {Fps:0.#} fps" +
        (GopSeconds > 0 ? $", GOP {GopSeconds:0.0}s" : "");
}

/// <summary>
/// Recording knobs. Every member is nullable so the same type can express both the site
/// defaults and a per-camera override, and so "not set" stays distinguishable from "set to
/// the value that happens to equal the default".
/// </summary>
public sealed record RecordingOverrides
{
    public int? PreRollSeconds { get; init; }
    public int? PostRollSeconds { get; init; }
    public int? MergeWindowSeconds { get; init; }
    public int? MaxClipMinutes { get; init; }

    /// <summary>
    /// Whether to keep the substream continuously as well as cutting motion clips off the
    /// main stream. <b>Off by default since the recording model was settled on 2026-08-21</b> -
    /// the substream is 352x240 on six of these cameras, insurance rather than evidence - and
    /// it is a per-camera switch rather than a deletion, because motion-only recording can lose
    /// the one incident no detector fired on. Detection is unaffected either way: the substream
    /// is pulled and watched regardless, and only the writing is in question.
    /// </summary>
    public bool? Continuous { get; init; }

    /// <summary>
    /// Record the camera's audio alongside its video. <b>Off unless explicitly set.</b>
    ///
    /// <para>Per camera and never site-wide-by-default, because this is a legal exposure rather
    /// than a preference. Several states are two-party consent: recording a conversation nobody
    /// consented to is a different kind of wrong from recording a picture of a car park, and it
    /// is not something a site should acquire by upgrading. A camera over a lobby desk and a
    /// camera over a car park are different decisions and the setting is per camera so they can
    /// be made differently.</para>
    ///
    /// <para>Nullable like every other override so that "not set" stays distinct from "set to
    /// false" - but unlike the others, the fallback is false rather than a site default.</para>
    /// </summary>
    public bool? RecordAudio { get; init; }

    /// <summary>
    /// Let somebody <b>listen</b> to this camera live. <b>Off unless explicitly set</b>, per
    /// camera, and with no site default - the same rules as <see cref="RecordAudio"/> and for the
    /// same reason.
    ///
    /// <para><b>Why this is not the same switch as RecordAudio.</b> They are different exposures,
    /// and the difference runs the way that matters: recording <i>keeps</i> what the microphone
    /// heard, on a fourteen-day clock, in a file somebody can be made to hand over. Listening
    /// plays it once and keeps nothing. In a two-party-consent state those are not the same act,
    /// and a site may be permitted the second and not the first - so gating listening on recording
    /// would force a site that wants to listen into the <i>worse</i> legal position in order to do
    /// it. One switch would have been simpler and would have been simpler in the wrong
    /// direction.</para>
    ///
    /// <para>The recorder never reads this. Live audio is served by the web app from the camera's
    /// stream while somebody is listening, and nothing about a clip changes either way.</para>
    /// </summary>
    public bool? ListenAudio { get; init; }

    /// <summary>
    /// Let somebody <b>talk through</b> this camera's speaker. <b>Off unless explicitly set</b>,
    /// per camera, no site default - and the most consequential of the three audio switches.
    ///
    /// <para>Recording and listening both take sound <i>out</i> of a space. This one puts sound
    /// <b>into</b> it: it is the only setting in Open True View that does anything a person
    /// standing in the property can hear, and the only one whose misuse is a voice in an empty car
    /// park at three in the morning. A site default would be a way to arm that on fourteen cameras
    /// with one edit, which is exactly the shape this project refuses for the other two.</para>
    ///
    /// <para>It also needs hardware. Nine of the fourteen cameras here cannot do it at all - no
    /// speaker, no backchannel, or neither - so <c>audio</c> is what says which five can, and
    /// switching it on for a camera that cannot is refused at the moment somebody tries rather
    /// than silently accepted.</para>
    /// </summary>
    public bool? TalkAudio { get; init; }

    /// <summary>
    /// Let somebody <b>move</b> this camera - pan, tilt, zoom. <b>Off unless explicitly set</b>,
    /// per camera, no site default.
    ///
    /// <para>The same rule as <see cref="TalkAudio"/> and for the same reason: this is the second
    /// thing in Open True View that acts on the property rather than observing it. Talkback puts a
    /// sound into a room and it is over; a move leaves the camera pointing somewhere else, and it
    /// stays there. On a security camera that is the whole of what the camera is for, changed - so
    /// a site default would be a way to arm fourteen motors with one edit, and there is not
    /// one.</para>
    ///
    /// <para>It also needs hardware, and hardware is the part ONVIF will lie about. A camera can
    /// list a PTZ service, answer GetNodes with a full set of axes and have no motor behind any of
    /// it; <c>ptz</c> is what asks, and switching this on for a camera that cannot move buys
    /// nothing but a control that faults. The recorder never reads this.</para>
    /// </summary>
    public bool? PtzControl { get; init; }

    /// <summary>
    /// How hard a nudge pushes this camera: <b>1 to 10</b>, null meaning the built-in
    /// <see cref="RecordingDefaults.PtzPower"/> of 5.
    ///
    /// <para><b>Per camera, like <see cref="PtzControl"/> beside it, and for a different
    /// reason.</b> That one has no site default because a site default there is a way to arm
    /// fourteen motors with one edit. This one has none because how far a press should move a
    /// camera is a fact about that camera's lens, its mount and what it is watching - a dome over a
    /// car park and one over a doorway want different answers, and a fleet-wide number would be
    /// wrong for both. What every camera falls back to is the built-in
    /// <see cref="RecordingDefaults.PtzPower"/>, which is what movement already did.</para>
    ///
    /// <para>How much movement a given power buys is the camera's business rather than ours, and
    /// the answer is not linear on this fleet - see <see cref="PtzPower"/>, which owns the whole
    /// conversion and the one measured floor in it.</para>
    /// </summary>
    public int? PtzPower { get; init; }

    /// <summary>Length of each continuous file. Shorter costs more files; longer loses more to a power cut.</summary>
    public int? SegmentMinutes { get; init; }

    /// <summary>
    /// Where motion triggers come from: <c>auto</c>, <c>onvif</c>, <c>pixel</c>, <c>both</c> or
    /// <c>off</c>.
    ///
    /// <c>auto</c> is the sane default and means "the camera's own events if it has any,
    /// otherwise watch the substream ourselves". It is what makes the four Reolinks record at
    /// all. <c>both</c> exists for a camera whose detector is real but too conservative.
    /// </summary>
    public string? MotionMode { get; init; }

    /// <summary>
    /// Fraction of the frame that must change for pixel detection to call it motion. Null uses
    /// the built-in 0.25%. Tune it per camera with <c>motion &lt;camera&gt;</c>, which shows the
    /// live score, or against recorded footage with <c>motion --file</c>.
    /// </summary>
    public double? MotionThreshold { get; init; }

    /// <summary>
    /// Parts of this camera's picture that pixel detection leaves alone, as fractions of the
    /// frame. Null or empty watches all of it.
    ///
    /// <para>Deliberately per camera and with <b>no site default</b>, unlike almost everything
    /// else here. A zone is a statement about one view - where the palm is, where the fence
    /// runs - and there is no such thing as a fleet-wide answer to that. A site default would
    /// be a way to blind fourteen cameras with one edit.</para>
    ///
    /// <para>Aim it with <c>motion &lt;camera&gt; --map</c>, which says where the change
    /// actually is rather than how much of it there was.</para>
    /// </summary>
    public MotionRegion[]? MotionIgnore { get; init; }

    /// <summary>
    /// What the outside classifier does on this camera: <c>off</c>, <c>observe</c> or <c>gate</c>.
    /// Null is off.
    ///
    /// <para><b>Per camera and with no site default</b>, like the detection zone and like audio,
    /// and for a reason of its own: <c>gate</c> is the only setting anywhere in OpenTrueView that can
    /// cause a clip <i>not</i> to be recorded. A site-wide default would be a way to stop fourteen
    /// cameras recording with one edit, on the strength of a classifier that had been watched on
    /// none of them.</para>
    ///
    /// <para><c>observe</c> is where a camera starts: the detector runs, what it saw is written
    /// into the clip's sidecar, and no decision changes. That is <see cref="TriggerAudit"/>'s rule
    /// one layer up - a detector this fleet has not watched is a detector this fleet has no reason
    /// to believe - with the difference that nothing is ever promoted automatically. The audit
    /// promotes because the failure it corrects is recording nothing; a gate fails the other way.</para>
    /// </summary>
    public string? AiMode { get; init; }

    [JsonIgnore]
    public bool IsEmpty =>
        PreRollSeconds is null && PostRollSeconds is null &&
        MergeWindowSeconds is null && MaxClipMinutes is null &&
        Continuous is null && SegmentMinutes is null && RecordAudio is null &&
        ListenAudio is null && TalkAudio is null && PtzControl is null && PtzPower is null &&
        MotionMode is null && MotionThreshold is null && AiMode is null &&
        (MotionIgnore is null || MotionIgnore.Length == 0);
}

/// <summary>
/// The built-in recording settings: what OpenTrueView does when nobody has said otherwise, and the
/// only place those numbers are written down.
///
/// <para><b>They used to be written twice and one pair disagreed.</b> A new config was seeded
/// with a 30 second post-roll while the fallback used when the field was absent said 10 - so the
/// same setting had two answers depending on how it came to be unset, and the difference is 20
/// seconds of main stream on the end of every clip on the site. Nothing could see it, because
/// each table was right where it was read.</para>
///
/// <para>It surfaced when the site asked for a "back to defaults" button, which is a question
/// only a single table can answer. That is the general shape: <b>a default duplicated is a
/// default that will eventually disagree with itself</b>, and the disagreement is invisible
/// until something asks both copies at once. The self-test now asks both.</para>
///
/// <para>The value kept is 10. It is what this site measured and runs, it is what
/// <c>ClipOptionsFor</c> has always fallen back to, and a 30 second tail on a one-second event
/// is a 60 second floor under every clip - which the twelve-hour soak priced at about a seventh
/// of the clip tier.</para>
/// </summary>
public static class RecordingDefaults
{
    public const int PreRollSeconds = 10;
    public const int PostRollSeconds = 10;
    public const int MergeWindowSeconds = 20;
    public const int MaxClipMinutes = 10;
    public const int SegmentMinutes = 5;

    /// <summary>The safety net, off - the substream is watched for motion and not written.</summary>
    public const bool Continuous = false;

    /// <summary>Never inherited from the site, unlike the rest. See RecordingOverrides.RecordAudio.</summary>
    public const bool RecordAudio = false;

    /// <summary>Never inherited from the site either. See RecordingOverrides.ListenAudio.</summary>
    public const bool ListenAudio = false;

    /// <summary>Nor this. The one setting that puts sound into the property rather than taking it out.</summary>
    public const bool TalkAudio = false;

    /// <summary>Nor this. The one setting that changes where a camera is pointing.</summary>
    public const bool PtzControl = false;

    /// <summary>
    /// Half power. It maps to the 0.5 every move used before the setting existed, so a fleet
    /// nobody has re-tuned behaves exactly as it did - the same rule the audio switches follow,
    /// where a deploy of a feature changes no behaviour by arriving.
    /// </summary>
    public const int PtzPower = OpenTrueView.Probe.PtzPower.Default;

    public const string MotionMode = "auto";

    /// <summary>0.25% of the frame. A person at moderate distance is about 0.33%.</summary>
    public const double MotionThreshold = 0.0025;

    /// <summary>
    /// The same values as a settable block, which is what a new config is seeded with and what
    /// "put the built-in settings back" writes.
    ///
    /// <para><c>MotionIgnore</c> is deliberately absent rather than empty: a detection zone has
    /// no site-wide answer, so it is not a thing the site defaults can hold at all.</para>
    /// </summary>
    public static RecordingOverrides Block => new()
    {
        PreRollSeconds = PreRollSeconds,
        PostRollSeconds = PostRollSeconds,
        MergeWindowSeconds = MergeWindowSeconds,
        MaxClipMinutes = MaxClipMinutes,
        Continuous = Continuous,
        SegmentMinutes = SegmentMinutes
    };
}

public sealed record StorageOptions
{
    /// <summary>
    /// Clips land in <c>{Root}/{camera id}/{yyyy-MM-dd}/</c>.
    ///
    /// The default off Windows is absolute on purpose. It was <c>./clips</c>, which is fine for
    /// somebody standing in a source tree and wrong for a systemd unit - that runs with
    /// whatever working directory the manager hands it, so a relative root writes footage
    /// wherever the service happened to start, and retention then sweeps a tree nobody meant to
    /// create. It is deliberately not under the config directory either: <c>/etc</c> is for
    /// configuration, and this is several terabytes of video.
    /// </summary>
    public string Root { get; init; } = OperatingSystem.IsWindows()
        ? @"C:\OpenTrueView\clips"
        : "/var/lib/opentrueview/footage";

    /// <summary>
    /// How long motion clips are kept. Deliberate, not generous: holding 90 days when the
    /// written policy says 30 is a discovery problem if there is ever litigation.
    /// </summary>
    public int RetentionDays { get; init; } = DefaultRetentionDays;

    /// <summary>
    /// How long the continuous substream footage is kept - separately, and shorter by default.
    ///
    /// These are two different things and giving them one number gets the trade-off wrong in
    /// both directions. Continuous footage is roughly ten times the volume of the clips and
    /// its value decays fast: it exists to answer "the detector missed something on Tuesday",
    /// a question asked within days. Motion clips are the evidence and are worth keeping for
    /// the full policy period. Fourteen days of substream plus thirty days of clips costs far
    /// less than thirty days of both and loses almost nothing.
    /// </summary>
    public int ContinuousRetentionDays { get; init; } = DefaultContinuousRetentionDays;

    /// <summary>Stop recording rather than fill the volume to zero and take the OS with it.</summary>
    public int MinFreeGb { get; init; } = DefaultMinFreeGb;

    /// <summary>
    /// The built-in policy, named so that "put it back" has something to put back.
    ///
    /// <para>The root is not among them, and that is the point of it being a separate question:
    /// there is no built-in answer to where a site's footage lives. The default this type carries
    /// is a first-run placeholder on <c>C:</c>, and this file has said since the fleet was
    /// surveyed that footage must not stay there - so offering to "reset" a root that has been
    /// moved to the right volume would be offering to undo the most important storage decision
    /// the site has made.</para>
    /// </summary>
    public const int DefaultRetentionDays = 30;
    public const int DefaultContinuousRetentionDays = 14;
    public const int DefaultMinFreeGb = 20;
}

public sealed record OpenTrueViewConfig
{
    public int Version { get; init; } = 1;
    public StorageOptions Storage { get; init; } = new();

    /// <summary>
    /// Site-wide recording settings. Each camera may override any of them.
    ///
    /// <para>Seeded from <see cref="RecordingDefaults"/> rather than from numbers written here,
    /// because these were written here once and drifted from the fallbacks in
    /// <see cref="ClipOptionsFor"/> - post-roll 30 against 10, on the setting the soak found to
    /// be the biggest lever on this site's storage.</para>
    /// </summary>
    public RecordingOverrides Defaults { get; init; } = RecordingDefaults.Block;

    /// <summary>
    /// The outside classifier, if this site has one. <b>Null on every fresh install</b>, and
    /// nothing about the recorder changes while it stays null.
    ///
    /// <para>Site-wide rather than per camera because it is a fact about the machine - which
    /// program to run and what its input size is - and not about a view. What each camera does
    /// with it is <see cref="RecordingOverrides.AiMode"/>, which <i>is</i> per camera and has no
    /// site default at all.</para>
    /// </summary>
    public AiOptions? Ai { get; init; }

    /// <summary>
    /// The dynamic-DNS arrangement, if the site has one - a hostname the recorder keeps pointed
    /// at this site's public address, so the address a phone paired with survives the ISP
    /// changing the IP underneath it. Site-wide for the same reason <see cref="Ai"/> is: it is a
    /// fact about the site, not about a camera. See <see cref="DynamicDns"/>.
    /// </summary>
    public DdnsOptions? Ddns { get; init; }

    /// <summary>
    /// The fleet, <b>in the order it should be shown in</b>.
    ///
    /// <para>There is deliberately no separate position field. The list already had an order -
    /// the order cameras were added - and every surface already rendered them that way; the only
    /// thing missing was a way to change it, so <see cref="Reorder"/> moves entries rather than
    /// numbering them. A position field would be a second source of truth about the same thing,
    /// and the two would eventually disagree after a remove.</para>
    ///
    /// <para>The corollary is that <b>nothing may re-sort this</b>. A sort that lives in one
    /// page's JavaScript is a sort order that disagrees with the other five surfaces, which is the
    /// failure this was asked to fix. <c>config list</c> was doing exactly that - ordering by id -
    /// and stopped on 2026-08-20.</para>
    /// </summary>
    public List<CameraConfig> Cameras { get; init; } = [];

    /// <summary>
    /// Puts the named cameras at the front, in the order given, and keeps everything else in the
    /// order it already had.
    ///
    /// <para>Takes a partial list on purpose. The settings page sends every id, but a command
    /// line moving one camera sends one, and a caller that had to enumerate the whole fleet
    /// correctly in order to move a single entry would be a caller that eventually drops one.
    /// Ids not configured are ignored rather than refused, for the same reason: a stale page
    /// posting a camera somebody has just removed should reorder the rest, not fail.</para>
    /// </summary>
    public OpenTrueViewConfig Reorder(IEnumerable<string> ids)
    {
        var wanted = new List<CameraConfig>();

        foreach (var id in ids)
        {
            var camera = Find(id);

            // Distinct on identity: an id repeated in the request must not duplicate a camera,
            // which would then be saved twice and recorded from twice.
            if (camera is not null && !wanted.Contains(camera)) wanted.Add(camera);
        }

        wanted.AddRange(Cameras.Where(c => !wanted.Contains(c)));

        return this with { Cameras = wanted };
    }

    /// <summary>Moves one camera to a 1-based position, leaving the relative order of the rest alone.</summary>
    public OpenTrueViewConfig MoveCamera(CameraConfig camera, int position)
    {
        var rest = Cameras.Where(c => c != camera).ToList();
        var at = Math.Clamp(position - 1, 0, rest.Count);

        rest.Insert(at, camera);
        return this with { Cameras = rest };
    }

    // ------------------------------------------------------------------ resolution

    /// <summary>
    /// Folds the site defaults, the per-camera overrides and the hard-coded fallbacks into
    /// the options the recorder actually takes. One place, so the precedence cannot drift.
    /// </summary>
    public ClipOptions ClipOptionsFor(CameraConfig cam, string outputDirectory)
    {
        var d = Defaults;
        var o = cam.Tuning;

        int Pick(int? camera, int? site, int fallback) => camera ?? site ?? fallback;

        return new ClipOptions
        {
            PreRoll = TimeSpan.FromSeconds(Pick(o?.PreRollSeconds, d.PreRollSeconds, RecordingDefaults.PreRollSeconds)),
            PostRoll = TimeSpan.FromSeconds(Pick(o?.PostRollSeconds, d.PostRollSeconds, RecordingDefaults.PostRollSeconds)),
            MergeWindow = TimeSpan.FromSeconds(Pick(o?.MergeWindowSeconds, d.MergeWindowSeconds, RecordingDefaults.MergeWindowSeconds)),
            MaxClipLength = TimeSpan.FromMinutes(Pick(o?.MaxClipMinutes, d.MaxClipMinutes, RecordingDefaults.MaxClipMinutes)),

            // Deliberately not through Pick: audio takes no site default, so that opting one
            // camera in cannot opt the rest in by inheritance.
            RecordAudio = AudioEnabledFor(cam),
            ObjectClasses = cam.ObjectClasses,
            TriggerTopics = cam.TriggerTopics,
            OutputDirectory = outputDirectory
        };
    }

    /// <summary>
    /// Builds the continuous substream recorder's options for one camera.
    ///
    /// The free-space floor is passed in here and deliberately *not* to the clip recorder.
    /// When the disk runs low the safety net stops and the evidence does not.
    /// </summary>
    public ContinuousOptions ContinuousOptionsFor(CameraConfig cam, string outputDirectory) => new()
    {
        SegmentLength = TimeSpan.FromMinutes(
            cam.Tuning?.SegmentMinutes ?? Defaults.SegmentMinutes ?? RecordingDefaults.SegmentMinutes),
        OutputDirectory = outputDirectory,
        MinFreeBytes = Storage.MinFreeGb * 1024L * 1024 * 1024,
        Keep = ContinuousEnabledFor(cam)
    };

    /// <summary>
    /// Whether this camera's audio is recorded. Defaults to <b>false</b> and takes no site-wide
    /// default at all: a per-camera decision with a legal consequence should have to be made per
    /// camera, and a site default is exactly how one gets made once and inherited fourteen times.
    /// </summary>
    public bool AudioEnabledFor(CameraConfig cam) => cam.Tuning?.RecordAudio ?? RecordingDefaults.RecordAudio;

    /// <summary>
    /// Whether somebody may listen to this camera live. Defaults to <b>false</b>, takes no
    /// site-wide default, and is deliberately independent of whether the audio is recorded - see
    /// <see cref="RecordingOverrides.ListenAudio"/> for why those are two decisions.
    /// </summary>
    public bool ListenEnabledFor(CameraConfig cam) => cam.Tuning?.ListenAudio ?? RecordingDefaults.ListenAudio;

    /// <summary>
    /// Whether somebody may talk through this camera. Defaults to <b>false</b> and takes no
    /// site-wide default - see <see cref="RecordingOverrides.TalkAudio"/>. Whether the camera can
    /// physically do it is a separate question and is answered by the camera, not by this.
    /// </summary>
    public bool TalkEnabledFor(CameraConfig cam) => cam.Tuning?.TalkAudio ?? RecordingDefaults.TalkAudio;

    /// <summary>
    /// Whether somebody may move this camera. Defaults to <b>false</b> and takes no site-wide
    /// default - see <see cref="RecordingOverrides.PtzControl"/>. Whether the camera has a motor
    /// is a separate question, and only the camera can answer it.
    /// </summary>
    public bool PtzEnabledFor(CameraConfig cam) => cam.Tuning?.PtzControl ?? RecordingDefaults.PtzControl;

    /// <summary>
    /// How hard a nudge pushes this camera, 1 to 10. Always answers - a camera with nothing pinned
    /// gets <see cref="RecordingDefaults.PtzPower"/>, and a stored value outside the range is
    /// clamped rather than refused, because a config that will not load is worse than a fleet
    /// moving at 10.
    /// </summary>
    public int PtzPowerFor(CameraConfig cam) =>
        PtzPower.Clamp(cam.Tuning?.PtzPower ?? RecordingDefaults.PtzPower);

    /// <summary>
    /// Whether this camera <b>keeps</b> its substream, as opposed to only watching it for motion.
    ///
    /// <para><b>Off by default since the recording model was settled.</b> The substream is 352x240
    /// on six of these cameras, which is not footage anybody can identify a person from - so it is
    /// insurance rather than evidence, and a site that has decided evidence is the point should not
    /// have to switch it off fourteen times. Detection is unaffected either way: the substream is
    /// pulled and watched regardless, and only the writing is in question.</para>
    /// </summary>
    public bool ContinuousEnabledFor(CameraConfig cam) =>
        cam.Tuning?.Continuous ?? Defaults.Continuous ?? RecordingDefaults.Continuous;

    public string MotionModeFor(CameraConfig cam) =>
        (cam.Tuning?.MotionMode ?? Defaults.MotionMode ?? RecordingDefaults.MotionMode).ToLowerInvariant();

    /// <summary>The three modes the object tier can be in on one camera. See <see cref="AiMode"/>.</summary>
    public static class AiMode
    {
        public const string Off = "off";
        public const string Observe = "observe";
        public const string Gate = "gate";

        public static readonly string[] All = [Off, Observe, Gate];

        public static bool Known(string mode) => All.Contains(mode, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// What the object tier does on this camera, resolved.
    ///
    /// <para>Answers <c>off</c> when there is no detector configured, whatever the camera says.
    /// That is not tidying: a camera left on <c>gate</c> after somebody removed the detector would
    /// otherwise be a camera whose mode field says its clips are being filtered when nothing is
    /// filtering them - and the reverse mistake, treating a missing detector as a closed gate,
    /// would stop it recording. Both readings are wrong in a way nobody would see; not being on
    /// at all is the honest third answer.</para>
    ///
    /// <para>Deliberately no site default, unlike every other recording setting - see
    /// <see cref="RecordingOverrides.AiMode"/>.</para>
    /// </summary>
    public string AiModeFor(CameraConfig cam)
    {
        if (Ai is not { Configured: true }) return AiMode.Off;

        var mode = (cam.Tuning?.AiMode ?? AiMode.Off).ToLowerInvariant();
        return AiMode.Known(mode) ? mode : AiMode.Off;
    }

    /// <summary>Cameras this tier is switched on for, in the running order.</summary>
    public IEnumerable<CameraConfig> AiCameras() =>
        Cameras.Where(c => AiModeFor(c) != AiMode.Off);

    /// <summary>
    /// What is wrong with the object tier's configuration - reported, and deliberately
    /// <b>separate from <see cref="Validate"/></b>.
    ///
    /// <para>Validate is a refusal: <c>run</c> exits 2 on anything it returns. Nothing about an
    /// optional classifier may stop this site recording, so none of these live there. A camera
    /// left on <c>gate</c> after somebody removed the detector must not be the reason the property
    /// goes unrecorded overnight - that is the exact failure this tier is shaped to avoid, and
    /// putting its own misconfiguration on the refusal path would be building it into the front
    /// door.</para>
    ///
    /// <para>So they are said by <c>config ai</c>, by <c>config check</c> and by the settings
    /// panel, at the moment somebody is looking at the thing they refer to.</para>
    /// </summary>
    public List<string> AiProblems()
    {
        var problems = new List<string>();

        problems.AddRange(Ai?.Problems() ?? []);

        foreach (var cam in Cameras)
        {
            if (cam.Tuning?.AiMode is not { Length: > 0 } mode) continue;

            // A mode nothing recognises resolves to off, which is the safe direction and also a
            // silent one: 'gate' spelled 'gated' reads on the page as filtering and does nothing.
            if (!AiMode.Known(mode))
                problems.Add($"camera '{cam.Id}' has aiMode '{mode}', which is not one of " +
                             $"{string.Join(", ", AiMode.All)} - it is being treated as off");

            else if (Ai is not { Configured: true } &&
                     !string.Equals(mode, AiMode.Off, StringComparison.OrdinalIgnoreCase))
                problems.Add($"camera '{cam.Id}' is set to '{mode}' but no detector is configured, so the " +
                             "object tier is off. Point one at it with 'config ai --detector <command>'");
        }

        return problems;
    }

    /// <summary>
    /// Resolves where this camera's motion triggers come from. <c>auto</c> is answered from
    /// what the camera actually offers, which is the whole point: the fleet is not uniform and
    /// the config should not have to be edited camera by camera to say so.
    /// </summary>
    /// <remarks>
    /// Under <c>auto</c> the pixel detector runs even when the camera has an event service, but
    /// as an <b>observer</b> - see <see cref="TriggerAudit"/>. "Has an event service" was never
    /// evidence that a camera reports motion, and on this fleet it is wrong for four of fourteen.
    /// So <c>auto</c> now checks rather than assumes, and this pair says which sources <i>run</i>;
    /// whether the observer's findings reach the recorder is the audit's call.
    /// </remarks>
    public (bool Onvif, bool Pixel) MotionSourcesFor(CameraConfig cam)
    {
        var hasEvents = cam.EventsUrl is not null;

        return MotionModeFor(cam) switch
        {
            "off" => (false, false),
            "onvif" => (hasEvents, false),
            "pixel" => (false, true),
            "both" => (hasEvents, true),
            _ => (hasEvents, true)   // auto: watch, and check the watcher
        };
    }

    public PixelMotionOptions PixelMotionFor(CameraConfig cam)
    {
        var threshold = cam.Tuning?.MotionThreshold ?? Defaults.MotionThreshold;

        // The zone is read from the camera and never from the defaults - see
        // RecordingOverrides.MotionIgnore for why there is deliberately no site-wide one.
        var ignore = cam.Tuning?.MotionIgnore ?? [];

        var options = new PixelMotionOptions { IgnoreRegions = ignore };
        return threshold is { } t ? options with { AreaThreshold = t } : options;
    }

    /// <summary>
    /// Clips are filed per camera per day. The date folder is what makes retention a
    /// directory listing rather than a scan of every file's timestamp.
    /// </summary>
    public string OutputDirectoryFor(CameraConfig cam, DateTime localDate) =>
        Path.Combine(Storage.Root, cam.Id, localDate.ToString("yyyy-MM-dd"));

    /// <summary>
    /// Continuous footage sits in a subfolder of the same day folder, which is what lets
    /// retention expire the two tiers on different schedules by deleting different directories.
    /// </summary>
    public string ContinuousDirectoryFor(CameraConfig cam, DateTime localDate) =>
        Path.Combine(OutputDirectoryFor(cam, localDate), ContinuousFolder);

    public const string ContinuousFolder = "continuous";

    public CameraConfig? Find(string idOrHost) =>
        Cameras.FirstOrDefault(c => string.Equals(c.Id, idOrHost, StringComparison.OrdinalIgnoreCase))
        ?? Cameras.FirstOrDefault(c => string.Equals(c.Host, idOrHost, StringComparison.OrdinalIgnoreCase))
        ?? Cameras.FirstOrDefault(c => string.Equals(c.Name, idOrHost, StringComparison.OrdinalIgnoreCase));

    // ------------------------------------------------------------------ persistence

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    /// <summary>
    /// Where the config lives, in the order the answers are trusted:
    /// an explicit <c>OPENTRUEVIEW_CONFIG</c>, then a <c>opentrueview.json</c> beside the working
    /// directory (how development works), then <see cref="InstalledPath"/> - ProgramData on
    /// Windows, <c>/etc/opentrueview</c> elsewhere (how a deployed NVR works).
    /// </summary>
    public static string ResolvePath()
    {
        if (Environment.GetEnvironmentVariable("OPENTRUEVIEW_CONFIG") is { Length: > 0 } explicitPath)
            return Path.GetFullPath(explicitPath);

        var local = Path.GetFullPath("opentrueview.json");
        if (File.Exists(local)) return local;

        return InstalledPath;
    }

    /// <summary>
    /// Where a deployed install keeps its config, per platform.
    ///
    /// Not <see cref="Environment.SpecialFolder.CommonApplicationData"/> off Windows: that
    /// resolves to <c>/usr/share</c>, which is root-only, so the installed path would be one a
    /// service user cannot write - and the first thing it could not write is its own camera
    /// list. <c>/etc/opentrueview</c> is the conventional answer and is what a systemd unit's
    /// <c>ReadWritePaths</c> would name.
    ///
    /// Everything that follows the config - accounts, the web certificate, the event log, the
    /// clock history, the decode verdict - resolves *beside* this file rather than carrying a
    /// platform rule of its own. That invariant is what makes <c>OPENTRUEVIEW_CONFIG</c> aim a
    /// whole scratch site rather than only the camera list, and it is worth keeping.
    /// </summary>
    public static string InstalledPath => OperatingSystem.IsWindows()
        ? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "OpenTrueView", "opentrueview.json")
        : "/etc/opentrueview/opentrueview.json";

    public static bool Exists() => File.Exists(ResolvePath());

    /// <summary>
    /// What the file said when this instance was read out of it, so <see cref="Save"/> can tell
    /// whether anything else has written it since. Null for a config that was never loaded from
    /// a file - <c>config init</c>, a test fixture, the empty one the add-a-camera path starts
    /// from - which is exactly the case where there is nothing to conflict with.
    ///
    /// <para>Carried on the config rather than handed around separately because <c>with</c>
    /// copies it, and every write path here reshapes the record that way. A stamp a caller had
    /// to remember to thread through is a stamp somebody eventually does not.</para>
    /// </summary>
    [JsonIgnore]
    public ConfigStamp? Stamp { get; private set; }

    public static OpenTrueViewConfig Load(string? path = null)
    {
        path = Path.GetFullPath(path ?? ResolvePath());

        byte[] bytes;

        try
        {
            // Shared for reading and for deletion, so reading the config is never the reason
            // somebody else's File.Replace fails. That is the same rule the recorder learned
            // about its own footage during the soak: a file held exclusively while it is being
            // written is a file nothing else on the machine can touch, and here it would turn an
            // ordinary read into a sharing violation for whoever is saving.
            using var file = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            using var buffer = new MemoryStream();
            file.CopyTo(buffer);
            bytes = buffer.ToArray();
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            throw new FileNotFoundException(
                $"No config at {path}. Run 'config init' to create one, then 'config add <host>'.", path);
        }

        // Hashed from the very bytes that are about to be parsed rather than by re-reading the
        // file, or a save landing between the two would leave this instance carrying a stamp
        // describing content it does not hold - which is the one way a compare-and-swap can be
        // wrong in the reassuring direction.
        var stamp = new ConfigStamp(path, Convert.ToHexString(SHA256.HashData(bytes)));

        try
        {
            var config = JsonSerializer.Deserialize<OpenTrueViewConfig>(bytes, Json)
                         ?? throw new InvalidDataException("config file is empty");

            config.Stamp = stamp;
            return config;
        }
        catch (JsonException ex)
        {
            // A hand-edited config with a stray comma is a normal thing to happen, and the
            // raw System.Text.Json message alone does not say which file it read.
            throw new InvalidDataException($"{path} is not valid JSON: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Writes via a temp file and a replace, so a crash mid-save cannot leave the site with
    /// a half-written camera list and no way to start.
    ///
    /// <para><b>Refuses rather than overwrites</b> when the file has changed since this instance
    /// was loaded. Every surface that changes a setting does load, modify, save; two of those
    /// interleaving both succeed, the second write wins whole, and the first change is gone
    /// while its caller reports the setting it computed. That is a lost update, it is silent,
    /// and it is worse than the sharing violation beside it - so this throws
    /// <see cref="ConfigChangedException"/> and writes nothing.</para>
    ///
    /// <para>The check and the write are inside the cross-process lock together, because a
    /// compare-and-swap whose compare and swap are not atomic is only a narrower race. Callers
    /// that want no conflict at all rather than a refusal should read and modify inside
    /// <see cref="ConfigWriter.Update"/>, which puts the load inside that same lock.</para>
    /// </summary>
    public void Save(string? path = null)
    {
        path = Path.GetFullPath(path ?? ResolvePath());

        using (ConfigWriter.Acquire(path))
        {
            // Only against the file this instance was actually read from. Saving a config
            // somewhere else is a deliberate thing several commands do, and a stamp taken
            // elsewhere says nothing about the file being written.
            if (Stamp is { } stamp && stamp.IsAbout(path) && ConfigStamp.Of(path)?.Hash != stamp.Hash)
                throw new ConfigChangedException(path);

            Write(path);
        }
    }

    /// <summary>
    /// The write itself, with no conflict check: for callers that already hold the lock and have
    /// already established that what they read is still what is there - which is what
    /// <see cref="ConfigWriter.Update"/> guarantees by construction.
    /// </summary>
    internal void Write(string path)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);

        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));

        if (File.Exists(path)) File.Replace(tmp, path, null);
        else File.Move(tmp, path);

        // Re-stamped from what actually landed, so saving one instance twice is measured against
        // its own last write rather than against what it first read - otherwise a second save
        // would be refused as a conflict with itself. `config tune` does exactly that.
        Stamp = ConfigStamp.Of(path);
    }

    /// <summary>
    /// Problems worth refusing to start over, separated from problems worth a warning.
    /// Returned rather than thrown so 'config check' can print all of them at once instead
    /// of making the installer fix them one restart at a time.
    /// </summary>
    public List<string> Validate()
    {
        var problems = new List<string>();

        foreach (var dup in Cameras.GroupBy(c => c.Id, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            problems.Add($"duplicate camera id '{dup.Key}' ({dup.Count()} entries)");

        foreach (var cam in Cameras)
        {
            if (string.IsNullOrWhiteSpace(cam.Id)) problems.Add($"a camera at {cam.Host} has no id");
            if (string.IsNullOrWhiteSpace(cam.Host)) problems.Add($"camera '{cam.Id}' has no host");
            if (cam.Enabled && cam.Record?.Uri is null or "")
                problems.Add($"camera '{cam.Id}' is enabled but has no record stream URL - re-run 'config add {cam.Host}'");

            // A zone is invisible in the footage - what it suppresses simply never happens - so
            // an unusable one has to be caught here or it is never caught at all.
            if (cam.Tuning?.MotionIgnore is { Length: > 0 } ignore)
            {
                var mask = Mask.Build(ignore, 160, 90);

                if (mask.WatchedPixels == 0)
                    problems.Add($"camera '{cam.Id}' has a motion zone covering the whole picture, so pixel " +
                                 "detection can never fire. Clear it with 'config set " +
                                 $"{cam.Id} motionIgnore -', or say 'motionMode off' if that is the intent");

                foreach (var r in ignore.Where(r => r.Width <= 0 || r.Height <= 0))
                    problems.Add($"camera '{cam.Id}' has a motion zone region with no area ({r.Format()})");
            }

        }

        if (Storage.RetentionDays <= 0) problems.Add("storage.retentionDays must be at least 1");
        if (Storage.ContinuousRetentionDays < 0) problems.Add("storage.continuousRetentionDays cannot be negative");
        if (Storage.MinFreeGb < 0) problems.Add("storage.minFreeGb cannot be negative");

        if (Storage.ContinuousRetentionDays > Storage.RetentionDays)
            problems.Add($"storage.continuousRetentionDays ({Storage.ContinuousRetentionDays}) is longer than " +
                         $"storage.retentionDays ({Storage.RetentionDays}), so the bulky substream footage " +
                         "outlives the evidence it was insuring. That is almost certainly backwards.");

        var pre = Defaults.PreRollSeconds ?? 10;
        if (pre is < 0 or > 120) problems.Add("defaults.preRollSeconds should be 0-120");

        var segment = Defaults.SegmentMinutes ?? 5;
        if (segment is < 1 or > 60) problems.Add("defaults.segmentMinutes should be 1-60");

        return problems;
    }
}

namespace OpenTrueView.Probe;

/// <summary>
/// How hard a nudge pushes: <b>1 to 10</b>, per camera, and the vocabulary every surface speaks.
///
/// <para>Movement had one lever and it was <c>speed</c>, a fraction of full velocity in ONVIF's
/// units - right for the transports and wrong for a person, who wants to say "gentler" and not
/// "0.3". So <c>ptzPower</c> is the setting a site chooses, and this is the one place it is turned
/// into something a camera understands. Two vocabularies on one control is how somebody eventually
/// sends 0.5 to a camera that reads it as stopped - the trap <see cref="ReolinkPtz.Speed"/>
/// already carries a comment about - and the answer is not to avoid the second vocabulary but to
/// convert it in exactly one place.</para>
///
/// <para><b>Power 5 is what this product did before the setting existed.</b> It maps to 0.5, which
/// is <see cref="CameraPtz.DefaultSpeed"/> - so a deploy of this changes no behaviour by arriving,
/// which is the rule the talkback and movement switches already follow.</para>
///
/// <para><b>And a low power cannot be spent on speed alone, which is the whole content of this
/// class.</b> Driving cam-32 for real on 2026-09-01 measured a pan that does not respond below
/// about half speed on an RLC-423: six consecutive <c>left</c> nudges at 0.05 moved it <i>not at
/// all</i> - 17.561 dB three times, flat to three decimals - and 0.15 and 0.25 were the same,
/// while the same camera's tilt moved happily at 0.05. Every camera on this fleet that has a motor
/// is one of those, so a straight power-to-speed map would make powers 1 to 4 silently do nothing
/// for left and right: a setting accepted, reported as applied, and changing neither the picture
/// nor anything a person could see. That is this fleet's signature failure, and the one this
/// setting must not reproduce.</para>
///
/// <para>So below the floor the ask is spent on the <b>other</b> lever. A nudge is speed times
/// time, and only one of those two has a deadband: the move goes out at the slowest speed that
/// camera is known to honour and runs for proportionally less of the hold, so a low power really
/// is a smaller movement rather than an ignored one. The camera is always told a speed it acts
/// on.</para>
/// </summary>
public static class PtzPower
{
    /// <summary>The gentlest setting. Not zero - a power that does not move is not a power.</summary>
    public const int Lowest = 1;

    /// <summary>The hardest setting, and full velocity on whichever transport answers.</summary>
    public const int Highest = 10;

    /// <summary>
    /// Half. It maps to <see cref="CameraPtz.DefaultSpeed"/>, so a fleet nobody has told otherwise
    /// moves exactly as it did before this setting existed.
    /// </summary>
    public const int Default = 5;

    /// <summary>
    /// The slowest speed a Reolink pan is <b>measured</b> to honour. Below this the camera accepts
    /// the command, answers normally, and does not turn.
    ///
    /// <para>0.5 rather than something lower and prettier, because 0.5 is the value that was
    /// observed to move the camera and 0.25 is the value that was observed not to. The real floor
    /// lies somewhere between them and nobody has measured where, so this is the lowest number
    /// this project can honestly claim works.</para>
    /// </summary>
    public const double ReolinkPanFloor = 0.5;

    /// <summary>
    /// The shortest nudge worth sending. A power spent entirely on shortening the hold runs into a
    /// second deadband eventually - the start, the stop and the round trip to the camera all cost
    /// time - so the compensation stops here rather than asking for a move too brief to happen.
    /// </summary>
    public static readonly TimeSpan ShortestNudge = TimeSpan.FromMilliseconds(120);

    /// <summary>Anything outside 1..10 becomes the nearest end of it, rather than a refusal.</summary>
    public static int Clamp(int power) => Math.Clamp(power, Lowest, Highest);

    /// <summary>
    /// A power as a fraction of full velocity: 1 is 0.1 and 10 is 1.0.
    ///
    /// <para>Linear on purpose. A curve would read better on a slider and would put this project in
    /// the position of having an opinion about how a motor responds - and these motors have already
    /// been measured doing something no curve predicts, which is nothing at all below a threshold.
    /// A straight line plus a measured floor says what is known and no more.</para>
    /// </summary>
    public static double SpeedOf(int power) => Clamp(power) / 10.0;

    /// <summary>The nearest power to a raw speed, for reporting a caller's own <c>--speed</c> back.</summary>
    public static int PowerOf(double speed) =>
        Clamp((int)Math.Round(Math.Clamp(Math.Abs(speed), 0.0, 1.0) * 10, MidpointRounding.AwayFromZero));

    /// <summary>
    /// Whether this transport is known to ignore slow moves on this axis, and from what speed.
    ///
    /// <para>Keyed on the <b>transport</b> and never on a model string, which is the standing rule
    /// here: <see cref="PtzVia.Reolink"/> is itself decided by asking the camera, so a firmware
    /// update that gives these cameras a real ONVIF PTZ service moves them out of this case without
    /// anybody editing a list.</para>
    ///
    /// <para>Pan only. Tilt was measured moving at 0.05 on the same camera in the same session, and
    /// zoom was never measured at all - so applying a pan's floor to either would be this code
    /// inventing a limit rather than reporting one.</para>
    /// </summary>
    public static double FloorFor(PtzVia via, PtzDirection direction) =>
        via is PtzVia.Reolink && direction is PtzDirection.Left or PtzDirection.Right
            ? ReolinkPanFloor
            : 0;

    /// <summary>
    /// What a power actually becomes on this camera, on this axis: the speed to send, and how long
    /// to hold it.
    ///
    /// <para>Above the floor there is nothing to do and the hold is the caller's. Below it the
    /// speed goes up to the floor and the hold comes down by the same ratio, so the movement is
    /// about as far as the power asked for rather than about as fast - and, crucially, it happens.
    /// <see cref="PtzEffort.Adjusted"/> exists so every surface can <i>say</i> so rather than
    /// quietly doing it, which is the difference between a compensation and a lie.</para>
    /// </summary>
    public static PtzEffort Resolve(int power, PtzVia via, PtzDirection direction, TimeSpan hold)
    {
        power = Clamp(power);

        var wanted = SpeedOf(power);
        var floor = FloorFor(via, direction);

        if (wanted >= floor) return new PtzEffort(power, wanted, hold, Adjusted: false);

        var shortened = TimeSpan.FromSeconds(hold.TotalSeconds * (wanted / floor));

        if (shortened < ShortestNudge) shortened = ShortestNudge;

        // A hold can only ever come down here. Somebody who asked for a gentle move must not be
        // handed a longer one because the arithmetic went the wrong way on a very short nudge.
        if (shortened > hold) shortened = hold;

        return new PtzEffort(power, floor, shortened, Adjusted: true);
    }

    /// <summary>
    /// A raw speed, taken verbatim.
    ///
    /// <para>Deliberately <b>not</b> put through the floor. A power says "move it about this far"
    /// and may be spent across both levers; <c>--speed</c> says "send exactly this", and a caller
    /// measuring where a camera stops responding needs the number they typed to be the number that
    /// goes out. That is the escape hatch the survey work used to find the deadband in the first
    /// place, and compensating it would have hidden the finding.</para>
    /// </summary>
    public static PtzEffort Verbatim(double speed, TimeSpan hold)
    {
        speed = Math.Clamp(Math.Abs(speed) is 0 ? CameraPtz.DefaultSpeed : Math.Abs(speed), 0.05, 1.0);
        return new PtzEffort(PowerOf(speed), speed, hold, Adjusted: false);
    }
}

/// <summary>
/// What one nudge will actually do, after a power has met whatever the transport will honour.
/// </summary>
/// <param name="Power">The setting that was asked for, 1 to 10.</param>
/// <param name="Speed">The fraction of full velocity actually sent to the camera.</param>
/// <param name="Hold">How long the move runs before the stop.</param>
/// <param name="Adjusted">
/// Whether the speed had to be raised to something this camera acts on, with the hold shortened to
/// match. Reported rather than swallowed: a caller who asked for 1 and got 0.5 should be told what
/// became of their request, and a site reading the log a month later should not have to
/// reconstruct it.
/// </param>
public readonly record struct PtzEffort(int Power, double Speed, TimeSpan Hold, bool Adjusted)
{
    private static string Num(double v) =>
        v.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>One line a person can read, shared by the console, the log entry and the API.</summary>
    public string Describe =>
        $"power {Power} of {PtzPower.Highest} ({Num(Speed)} for {Num(Hold.TotalSeconds)}s)" +
        (Adjusted
            ? " - raised to the slowest speed this camera is known to act on, held for less to match"
            : "");
}

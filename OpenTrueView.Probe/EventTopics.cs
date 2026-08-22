namespace OpenTrueView.Probe;

/// <summary>
/// Decides whether an ONVIF notification is something worth recording.
///
/// This is not fussiness. A PullPoint subscription carries the camera's *whole* notification
/// surface, not just its detectors, and on Hikvision that includes
/// <c>Monitoring/ProcessorUsage</c> - which fires on a timer, forever. Treating every
/// notification as motion made a 4K camera record continuously while nothing at all happened
/// in front of it; 46 MB in the first seventy seconds of testing, and it would not have
/// stopped. The fleet's other status topics are the same shape:
/// <c>Monitoring/OperatingTime/LastReboot</c>, <c>Device/HardwareFailure/StorageFailure</c>,
/// <c>Device/Trigger/Relay</c>.
///
/// So the default is an allowlist, not a denylist. An unrecognised topic does not record -
/// but it is counted and named in the run summary, because the opposite failure (a camera
/// whose detector we do not recognise, silently never recording) has to be discoverable too.
/// </summary>
public static class EventTopics
{
    /// <summary>
    /// Topic fragments that mean "something happened in front of the camera". Matched as a
    /// case-insensitive substring of the full topic path, because vendors disagree about
    /// namespace prefixes and nesting but broadly agree about these names.
    /// </summary>
    private static readonly string[] Recordable =
    [
        // Core ONVIF motion
        "MotionAlarm", "MotionDetector", "CellMotionDetector", "MotionRegionDetector",
        "VideoMotion", "MotionDetection",

        // Geometric rules - what the four Hikvision-family units advertise
        "FieldDetector", "LineDetector", "CrossLineDetection", "CrossRegionDetection",
        "IntrusionDetector", "RegionEntrance", "RegionExiting", "LoiteringDetector",
        "SceneChangeDetection",

        // Object classification - one camera does person/vehicle, five do face
        "ObjectDetect", "FaceDetect", "FaceDetection", "PeopleDetect", "PeopleCounting",
        "HumanDetect", "VehicleDetect", "SmartMotion", "MyRuleDetector",

        // Tamper is not motion, but it is exactly the kind of thing you want footage of
        "TamperDetector", "TamperDetection", "VideoTamper",

        // A wired alarm input (PIR, door contact, gate loop) is a legitimate trigger
        "DigitalInput", "AlarmIn"
    ];

    /// <summary>
    /// Checked before the allowlist, because some status topics contain a recordable word by
    /// coincidence - Hikvision's <c>Monitoring/OperatingTime/LastClockSynchronization</c>
    /// would otherwise be caught by nothing, but the pattern is worth being explicit about.
    /// </summary>
    private static readonly string[] NeverRecordable =
    [
        "Monitoring/", "Device/HardwareFailure", "Device/Trigger/Relay",
        "Recording/", "Media/", "PTZController/", "Configuration/",
        "ProcessorUsage", "OperatingTime"
    ];

    public static bool IsRecordable(string topic)
    {
        foreach (var deny in NeverRecordable)
            if (topic.Contains(deny, StringComparison.OrdinalIgnoreCase))
                return false;

        foreach (var allow in Recordable)
            if (topic.Contains(allow, StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }

    /// <summary>
    /// Applies an operator-supplied allowlist when one is configured, falling back to the
    /// built-in classification. The override exists because this fleet has already produced
    /// two vendor topic schemes nobody predicted, and the next camera will produce a third -
    /// at which point 'config set cam-x triggerTopics ...' beats a code change.
    /// </summary>
    public static bool IsRecordable(string topic, string[]? configured)
    {
        if (configured is not { Length: > 0 }) return IsRecordable(topic);

        foreach (var fragment in configured)
            if (topic.Contains(fragment, StringComparison.OrdinalIgnoreCase))
                return true;

        return false;
    }
}

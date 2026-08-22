using System.Xml.Linq;

namespace OpenTrueView.Probe;

public sealed record CameraEvent(
    DateTimeOffset Utc,
    string Topic,
    IReadOnlyDictionary<string, string> Source,
    IReadOnlyDictionary<string, string> Data,
    string? PropertyOperation = null)
{
    /// <summary>
    /// True when this message is the camera dumping the current value of a property because
    /// we just subscribed, rather than reporting that something changed.
    ///
    /// ONVIF requires that initial dump, and it arrives as a burst in the first second of
    /// every subscription. Acting on it means every reconnect - and the event pump reconnects
    /// on purpose, whenever a camera drops the subscription - fires a fresh clip from stale
    /// state. Hikvision sent seven of these on subscribe during testing.
    /// </summary>
    public bool IsInitialState =>
        string.Equals(PropertyOperation, "Initialized", StringComparison.OrdinalIgnoreCase);


    /// <summary>
    /// True when the camera is asserting something started, rather than reporting it ended.
    /// Cameras send both edges; the "false" edge is what tells you when to stop recording.
    /// </summary>
    public bool? IsActive
    {
        get
        {
            foreach (var (k, v) in Data)
            {
                if (!bool.TryParse(v, out var b)) continue;
                if (k.Contains("IsMotion", StringComparison.OrdinalIgnoreCase)
                 || k.Contains("State", StringComparison.OrdinalIgnoreCase)
                 || k.Contains("IsInside", StringComparison.OrdinalIgnoreCase)
                 || k.Contains("LogicalState", StringComparison.OrdinalIgnoreCase))
                    return b;
            }
            return null;
        }
    }

    /// <summary>
    /// Pulls an object class ("Human", "Vehicle", "Face"...) out of whichever field the
    /// vendor decided to put it in. Every manufacturer names this differently.
    /// </summary>
    public string? ObjectClass
    {
        get
        {
            foreach (var (k, v) in Data)
                if (k.Contains("Type", StringComparison.OrdinalIgnoreCase)
                 || k.Contains("Class", StringComparison.OrdinalIgnoreCase)
                 || k.Contains("Object", StringComparison.OrdinalIgnoreCase))
                    if (!string.IsNullOrWhiteSpace(v) && !bool.TryParse(v, out _))
                        return v;

            // Several vendors encode the class in the topic itself rather than a field.
            foreach (var word in new[] { "Human", "Person", "Pedestrian", "Vehicle", "Car", "Face", "Animal" })
                if (Topic.Contains(word, StringComparison.OrdinalIgnoreCase))
                    return word;

            return null;
        }
    }
}

/// <summary>
/// ONVIF PullPoint subscription. The camera queues events and we long-poll for them,
/// which works through NAT and needs no inbound listener on our side.
/// </summary>
public sealed class EventMonitor(string eventsUrl, string user, string pass)
{
    private string? _pullPointUrl;

    public async Task<string> SubscribeAsync(TimeSpan initialTermination, CancellationToken ct = default)
    {
        var body = await Soap.CallAsync(eventsUrl,
            new XElement(Soap.Tev + "CreatePullPointSubscription",
                new XElement(Soap.Tev + "InitialTerminationTime", Iso(initialTermination))),
            user, pass, "http://www.onvif.org/ver10/events/wsdl/CreatePullPointSubscription", ct);

        var addr = body.Descendants(Soap.Wsa + "Address").FirstOrDefault()?.Value
            ?? throw new InvalidOperationException("Camera did not return a PullPoint address.");

        // Some firmware returns an unroutable address (0.0.0.0, or an internal hostname).
        // Rewrite the host to the one we already know works.
        var known = new Uri(eventsUrl);
        var given = new Uri(addr);
        if (given.Host != known.Host)
            addr = new UriBuilder(given) { Host = known.Host, Port = known.Port }.Uri.ToString();

        _pullPointUrl = addr;
        return addr;
    }

    public async Task<List<CameraEvent>> PullAsync(TimeSpan timeout, int limit, CancellationToken ct = default)
    {
        var url = _pullPointUrl ?? throw new InvalidOperationException("Not subscribed.");

        var body = await Soap.CallAsync(url,
            new XElement(Soap.Tev + "PullMessages",
                new XElement(Soap.Tev + "Timeout", Iso(timeout)),
                new XElement(Soap.Tev + "MessageLimit", limit)),
            user, pass, "http://www.onvif.org/ver10/events/wsdl/PullMessages", ct);

        var results = new List<CameraEvent>();

        foreach (var note in body.Descendants(Soap.Wsnt + "NotificationMessage"))
        {
            var topic = note.Element(Soap.Wsnt + "Topic")?.Value?.Trim() ?? "(no topic)";
            var msg = note.Descendants(Soap.Tt + "Message").FirstOrDefault();
            if (msg is null) continue;

            var utc = DateTimeOffset.TryParse(msg.Attribute("UtcTime")?.Value, out var t)
                ? t : DateTimeOffset.UtcNow;

            results.Add(new CameraEvent(utc, topic,
                Items(msg.Element(Soap.Tt + "Source")),
                Items(msg.Element(Soap.Tt + "Data")),
                msg.Attribute("PropertyOperation")?.Value));
        }

        return results;
    }

    public async Task RenewAsync(TimeSpan termination, CancellationToken ct = default)
    {
        var url = _pullPointUrl ?? throw new InvalidOperationException("Not subscribed.");
        await Soap.CallAsync(url,
            new XElement(Soap.Wsnt + "Renew", new XElement(Soap.Wsnt + "TerminationTime", Iso(termination))),
            user, pass, "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager/RenewRequest", ct);
    }

    public async Task UnsubscribeAsync(CancellationToken ct = default)
    {
        if (_pullPointUrl is null) return;
        try
        {
            await Soap.CallAsync(_pullPointUrl, new XElement(Soap.Wsnt + "Unsubscribe"),
                user, pass, "http://docs.oasis-open.org/wsn/bw-2/SubscriptionManager/UnsubscribeRequest", ct);
        }
        catch { /* the subscription expires on its own soon enough */ }
    }

    private static Dictionary<string, string> Items(XElement? container)
    {
        var result = new Dictionary<string, string>();
        if (container is null) return result;

        foreach (var item in container.Elements(Soap.Tt + "SimpleItem"))
        {
            var name = item.Attribute("Name")?.Value;
            if (name is not null) result[name] = item.Attribute("Value")?.Value ?? "";
        }

        // ElementItem carries the richer payloads (bounding boxes, object lists) as raw XML.
        foreach (var item in container.Elements(Soap.Tt + "ElementItem"))
        {
            var name = item.Attribute("Name")?.Value;
            if (name is not null)
                result[name] = string.Concat(item.Elements().Select(e => e.ToString(SaveOptions.DisableFormatting)));
        }

        return result;
    }

    private static string Iso(TimeSpan t) => $"PT{(int)t.TotalSeconds}S";
}

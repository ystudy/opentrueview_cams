namespace CamWatch.Probe;

/// <summary>
/// Turns a stream of RTP payloads back into whole encoded frames.
///
/// This is one of only three places in the pipeline that has to know which codec it is
/// looking at (see CLAUDE.md). Everything downstream - <see cref="PreRollBuffer"/>, the
/// segment writer, the clip index - moves opaque byte ranges and must not care.
/// </summary>
public interface IDepacketiser
{
    /// <summary>Codec name as it appeared in the SDP rtpmap, e.g. "H264".</summary>
    string Codec { get; }

    /// <summary>
    /// Feeds one RTP payload. Returns a complete frame when <paramref name="marker"/> and the
    /// accumulated NALs say an access unit has ended, otherwise null.
    /// </summary>
    EncodedFrame? Push(ReadOnlySpan<byte> payload, bool marker, uint rtpTimestamp, DateTimeOffset now);

    /// <summary>Parameter sets seen so far (from SDP and in-band), in arrival order.</summary>
    IReadOnlyList<byte[]> ParameterSets { get; }
}

/// <summary>
/// Shared assembly logic. Both codecs differ only in how a payload maps to NAL units and in
/// which NAL types mean "keyframe" and "parameter set" - the buffering, the Annex-B framing
/// and the marker-bit rule are identical, so they live here.
/// </summary>
public abstract class DepacketiserBase : IDepacketiser
{
    private static readonly byte[] StartCode = [0x00, 0x00, 0x00, 0x01];

    private readonly List<byte[]> _pending = [];
    private readonly List<byte[]> _paramSets = [];
    private readonly MemoryStream _fragment = new();

    private bool _fragmentActive;
    private bool _sawKeyframe;
    private uint _pendingTimestamp;
    private DateTimeOffset? _pendingArrival;

    public abstract string Codec { get; }
    public IReadOnlyList<byte[]> ParameterSets => _paramSets;

    /// <summary>Splits one RTP payload into zero or more complete NAL units.</summary>
    protected abstract void Split(ReadOnlySpan<byte> payload, List<byte[]> output);

    protected abstract bool IsKeyframeNal(byte[] nal);
    protected abstract bool IsParameterSetNal(byte[] nal);

    /// <summary>Seeds the parameter sets carried out-of-band in the SDP.</summary>
    public void SeedParameterSets(IEnumerable<byte[]> sets)
    {
        foreach (var s in sets) AddParameterSet(s);
    }

    public EncodedFrame? Push(ReadOnlySpan<byte> payload, bool marker, uint rtpTimestamp, DateTimeOffset now)
    {
        if (payload.Length == 0) return null;

        // RFC 3550: every packet of one access unit carries the same timestamp. So a change of
        // timestamp is a definitive frame boundary, whereas the marker bit is only a *claim*
        // that one has been reached. Flushing on the change first means a camera with an
        // unreliable or per-slice marker still yields correctly assembled frames.
        EncodedFrame? flushed = null;
        if (_pending.Count > 0 && rtpTimestamp != _pendingTimestamp)
            flushed = Emit(_pendingArrival ?? now, _pendingTimestamp);

        _pendingTimestamp = rtpTimestamp;
        _pendingArrival ??= now;

        var nals = new List<byte[]>();
        Split(payload, nals);

        foreach (var nal in nals)
        {
            if (IsParameterSetNal(nal)) AddParameterSet(nal);
            if (IsKeyframeNal(nal)) _sawKeyframe = true;
            _pending.Add(nal);
        }

        // The marker bit ends the access unit early, sparing us a frame of latency waiting for
        // the next timestamp. When it is absent the timestamp check above still catches it.
        if (marker && _pending.Count > 0) return flushed ?? Emit(now, rtpTimestamp);

        return flushed;
    }

    private EncodedFrame? Emit(DateTimeOffset when, uint timestamp)
    {
        if (_pending.Count == 0) return null;

        // A keyframe must carry its parameter sets, or a clip that starts here is undecodable.
        // In-band SPS/PPS is common but not guaranteed, so prepend them when they are missing.
        var frameNals = new List<byte[]>();
        if (_sawKeyframe && !_pending.Any(IsParameterSetNal)) frameNals.AddRange(_paramSets);
        frameNals.AddRange(_pending);

        var size = frameNals.Sum(n => StartCode.Length + n.Length);
        var data = new byte[size];
        var offset = 0;
        foreach (var n in frameNals)
        {
            StartCode.CopyTo(data, offset);
            offset += StartCode.Length;
            n.CopyTo(data, offset);
            offset += n.Length;
        }

        var isKey = _sawKeyframe;
        _pending.Clear();
        _sawKeyframe = false;

        _pendingArrival = null;
        return new EncodedFrame(data, isKey, when, timestamp);
    }

    private void AddParameterSet(byte[] nal)
    {
        // Cameras repeat their parameter sets on every keyframe; only keep distinct ones.
        if (_paramSets.Any(p => p.AsSpan().SequenceEqual(nal))) return;
        _paramSets.Add(nal);
    }

    // --- fragment reassembly helpers, used by both codecs ---

    protected void BeginFragment(ReadOnlySpan<byte> reconstructedHeader)
    {
        _fragment.SetLength(0);
        _fragment.Write(reconstructedHeader);
        _fragmentActive = true;
    }

    protected void AppendFragment(ReadOnlySpan<byte> body)
    {
        if (_fragmentActive) _fragment.Write(body);
    }

    protected byte[]? EndFragment()
    {
        if (!_fragmentActive) return null;
        _fragmentActive = false;
        return _fragment.ToArray();
    }

    protected bool FragmentActive => _fragmentActive;
}

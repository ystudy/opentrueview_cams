namespace OpenTrueView.Probe;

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
    private readonly List<long> _paramKeys = [];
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
        var lengths = new int[frameNals.Count];
        var offset = 0;
        for (var i = 0; i < frameNals.Count; i++)
        {
            var n = frameNals[i];
            StartCode.CopyTo(data, offset);
            offset += StartCode.Length;
            n.CopyTo(data, offset);
            offset += n.Length;

            // Free here, and it spares the MP4 writer a scan of every byte of every frame to
            // rediscover boundaries this loop is writing at known offsets.
            lengths[i] = n.Length;
        }

        var isKey = _sawKeyframe;
        _pending.Clear();
        _sawKeyframe = false;

        _pendingArrival = null;
        return new EncodedFrame(data, isKey, when, timestamp, lengths);
    }

    /// <summary>Whether this codec's NALs are HEVC, for the id parser.</summary>
    protected abstract bool IsHevc { get; }

    /// <summary>The NAL type, used with the parameter set id to tell one from another.</summary>
    protected abstract int NalType(byte[] nal);

    /// <summary>
    /// A hard ceiling on the collection, whatever any camera does. Far above the three or four a
    /// real stream uses, and low enough that nothing here can grow without bound again.
    /// </summary>
    private const int MaxParameterSets = 32;

    /// <summary>
    /// Remembers a parameter set, replacing the one it supersedes.
    ///
    /// <para><b>Keyed on what the parameter set says it is, not on its bytes.</b> This used to keep
    /// every byte-wise distinct set, on the reasoning that cameras repeat the same ones on every
    /// keyframe and duplicates should be dropped. That is true of thirteen of the fourteen cameras
    /// here. <c>cam-17</c> emits an SPS with two varying trailing bytes - a proprietary trailer a
    /// decoder ignores - so every single one looked new, the collection grew for the life of the
    /// process, and the whole of it was prepended to every keyframe. Measured on that camera:
    /// <b>477,750 SPS NALs in one five-minute segment</b> against 5,925 actual pictures, segments
    /// that grew from 1.49 MB to 8.24 MB in a day, and files FFmpeg could not read at all. Growth
    /// is quadratic in run length, so a 150-second test can never show it and a twelve-hour one
    /// buries the camera.</para>
    ///
    /// <para>Replacing rather than accumulating means the init segment carries whichever set was
    /// current when the segment opened. For a trailer a decoder ignores that is exactly right. For
    /// a camera that genuinely changed its SPS mid-segment it would matter - but a real change of
    /// that kind is a change of picture size, which is a bigger problem than this and which the
    /// keyframe-aligned segment cut already breaks on.</para>
    ///
    /// <para>An unparseable id keeps the set rather than discarding it: losing a parameter set
    /// costs footage, keeping a spare costs bytes, and only one of those is recoverable.</para>
    /// </summary>
    private void AddParameterSet(byte[] nal)
    {
        // Same parameter set, byte-identical: the ordinary case, on every keyframe. Checked
        // before the id is parsed, because parsing unescapes and walks the whole NAL and a
        // repeat needs none of that - identical bytes always carry the identical key, so
        // returning here is exactly what the keyed lookup below would have concluded.
        for (var i = 0; i < _paramSets.Count; i++)
            if (_paramSets[i].AsSpan().SequenceEqual(nal)) return;

        var key = Key(nal);

        for (var i = 0; i < _paramSets.Count; i++)
        {
            if (_paramKeys[i] != key) continue;

            _paramSets[i] = nal;
            return;
        }

        // An id this cannot read is stored under a key of its own, so two unparseable sets do not
        // silently replace one another.
        if (_paramSets.Count >= MaxParameterSets)
        {
            _paramSets.RemoveAt(0);
            _paramKeys.RemoveAt(0);
        }

        _paramSets.Add(nal);
        _paramKeys.Add(key);
    }

    /// <summary>
    /// Identity of a parameter set: its NAL type and the id it declares. Where the id will not
    /// parse, the bytes stand in for it, which keeps the old behaviour for that one set without
    /// letting it grow past the ceiling above.
    /// </summary>
    private long Key(byte[] nal)
    {
        var type = NalType(nal);

        if (SpsReader.ParameterSetId(nal, IsHevc) is { } id) return ((long)type << 32) | (uint)id;

        var hash = new System.HashCode();
        hash.AddBytes(nal);
        return ((long)type << 32) | (uint)hash.ToHashCode() | 0x8000_0000L;
    }

    // --- fragment reassembly helpers, used by both codecs ---

    /// <summary>
    /// The aggregation-packet body, identical in both RFCs once past the packet header:
    /// repeating [2-byte big-endian size][NAL]. Only the header length differs - one byte for
    /// H.264's STAP-A, two for H.265's AP - so it is a parameter rather than a second loop.
    /// </summary>
    protected static void SplitAggregation(ReadOnlySpan<byte> payload, int headerBytes, List<byte[]> output)
    {
        var i = headerBytes;
        while (i + 2 <= payload.Length)
        {
            var size = (payload[i] << 8) | payload[i + 1];
            i += 2;
            if (size <= 0 || i + size > payload.Length) break;
            output.Add(payload.Slice(i, size).ToArray());
            i += size;
        }
    }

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

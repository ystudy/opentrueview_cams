namespace OpenTrueView.Probe;

/// <summary>
/// One encoded video frame as it came off the wire. We never decode - the whole point
/// is to move H.264 bytes around untouched, which costs almost no CPU and keeps us out
/// of codec-patent territory.
/// </summary>
/// <param name="NalLengths">
/// The length of each NAL inside <paramref name="Data"/>, in order, when the depacketiser
/// assembled the frame itself - it lays NALs out as a four-byte start code then the NAL, so
/// with the lengths in hand the MP4 writer can turn Annex-B into length-prefixed form by
/// rewriting each start code in place of scanning every byte of every 4K keyframe for the
/// next one. Null on a frame built anywhere else, which takes the scanning path.
/// </param>
public sealed record EncodedFrame(
    byte[] Data, bool IsKeyframe, DateTimeOffset Utc, uint RtpTimestamp = 0, int[]? NalLengths = null)
{
    public int Size => Data.Length;
}

/// <summary>
/// Rolling buffer of encoded frames, so that when motion fires we can reach backwards
/// and include the seconds *before* the trigger.
///
/// The subtlety this class exists to handle: H.264 frames are not independent. A clip
/// must begin on a keyframe or the first second of playback is a smear of green blocks.
/// So both retention and extraction snap to keyframe boundaries rather than to the
/// requested instant, and the buffer always holds a little more than the nominal window.
/// </summary>
public sealed class PreRollBuffer(TimeSpan window, long maxBytes = 256L * 1024 * 1024)
{
    private readonly LinkedList<EncodedFrame> _frames = new();
    private readonly Lock _gate = new();
    private long _bytes;

    // The oldest keyframe held and the one after it. Trim needs the eviction boundary on
    // every Add, inside the lock, and walking the list to find it is O(GOP) per frame -
    // cached, the walk happens once per evicted GOP instead.
    private LinkedListNode<EncodedFrame>? _firstKey;
    private LinkedListNode<EncodedFrame>? _secondKey;

    public TimeSpan Window { get; } = window;

    public int Count { get { lock (_gate) return _frames.Count; } }
    public long Bytes { get { lock (_gate) return _bytes; } }

    public TimeSpan Span
    {
        get
        {
            lock (_gate)
                return _frames.First is null || _frames.Last is null
                    ? TimeSpan.Zero
                    : _frames.Last.Value.Utc - _frames.First.Value.Utc;
        }
    }

    public void Add(EncodedFrame frame)
    {
        lock (_gate)
        {
            var node = _frames.AddLast(frame);
            if (frame.IsKeyframe)
            {
                if (_firstKey is null) _firstKey = node;
                else _secondKey ??= node;
            }
            _bytes += frame.Size;
            Trim(frame.Utc);
        }
    }

    /// <summary>
    /// Drops whole GOPs off the front. Trimming to the exact time cutoff would strand
    /// delta frames whose keyframe had been evicted - they would occupy memory while
    /// being undecodable, which is the worst of both.
    /// </summary>
    private void Trim(DateTimeOffset now)
    {
        var cutoff = now - Window;

        while (true)
        {
            var first = _frames.First;
            if (first is null) return;

            // The eviction boundary is the first keyframe strictly after the front of the
            // buffer: everything before it is a complete, expired GOP - or, when the buffer
            // opens on delta frames whose keyframe was never held, undecodable lead-in.
            var boundary = ReferenceEquals(first, _firstKey) ? _secondKey : _firstKey;
            if (boundary is null) return;  // only one GOP held; it is all still needed

            var overTime = boundary.Value.Utc <= cutoff;
            var overSize = _bytes > maxBytes;
            if (!overTime && !overSize) return;

            while (_frames.First is not null && !ReferenceEquals(_frames.First, boundary))
            {
                _bytes -= _frames.First.Value.Size;
                _frames.RemoveFirst();
            }

            if (ReferenceEquals(boundary, _secondKey))
            {
                _firstKey = boundary;
                _secondKey = null;
                for (var n = boundary.Next; n is not null; n = n.Next)
                    if (n.Value.IsKeyframe) { _secondKey = n; break; }
            }
            // else the boundary was _firstKey: only lead-in deltas were dropped, and the
            // keyframe bookkeeping is already right.
        }
    }

    /// <summary>
    /// Everything from the last keyframe at or before <paramref name="from"/> onwards.
    /// The returned clip therefore starts at or *earlier* than asked - never later,
    /// which is what you want when reconstructing the run-up to an event.
    /// </summary>
    public IReadOnlyList<EncodedFrame> Since(DateTimeOffset from)
    {
        lock (_gate)
        {
            LinkedListNode<EncodedFrame>? start = null;

            for (var n = _frames.First; n is not null; n = n.Next)
            {
                if (!n.Value.IsKeyframe) continue;
                if (n.Value.Utc <= from) start = n;
                else break;
            }

            // Asked for a moment older than anything we still hold: give the oldest
            // complete GOP rather than nothing.
            if (start is null)
                for (var n = _frames.First; n is not null; n = n.Next)
                    if (n.Value.IsKeyframe) { start = n; break; }

            if (start is null) return [];

            var result = new List<EncodedFrame>();
            for (var n = start; n is not null; n = n.Next) result.Add(n.Value);
            return result;
        }
    }

    public void Clear()
    {
        lock (_gate) { _frames.Clear(); _firstKey = null; _secondKey = null; _bytes = 0; }
    }
}

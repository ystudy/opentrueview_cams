namespace OpenTrueView.Probe;

/// <summary>
/// RFC 6184. The NAL header is one byte: F(1) NRI(2) Type(5). Types 1-23 are a NAL sent
/// whole, 24 is STAP-A (several small NALs in one packet), 28 is FU-A (one NAL split across
/// packets). Types 25-27 and 29 exist but no camera in this fleet emits them.
/// </summary>
public sealed class H264Depacketiser : DepacketiserBase
{
    public override string Codec => "H264";

    private const int StapA = 24;
    private const int FuA = 28;

    private const int NalIdr = 5;
    private const int NalSps = 7;
    private const int NalPps = 8;

    protected override bool IsKeyframeNal(byte[] nal) =>
        nal.Length > 0 && (nal[0] & 0x1F) == NalIdr;

    protected override bool IsParameterSetNal(byte[] nal)
    {
        if (nal.Length == 0) return false;
        var t = nal[0] & 0x1F;
        return t is NalSps or NalPps;
    }

    protected override bool IsHevc => false;

    protected override int NalType(byte[] nal) => nal.Length > 0 ? nal[0] & 0x1F : -1;

    protected override void Split(ReadOnlySpan<byte> payload, List<byte[]> output)
    {
        var type = payload[0] & 0x1F;

        switch (type)
        {
            case StapA:
            {
                // 1-byte header, then repeating [2-byte big-endian size][NAL].
                var i = 1;
                while (i + 2 <= payload.Length)
                {
                    var size = (payload[i] << 8) | payload[i + 1];
                    i += 2;
                    if (size <= 0 || i + size > payload.Length) break;
                    output.Add(payload.Slice(i, size).ToArray());
                    i += size;
                }
                break;
            }

            case FuA:
            {
                if (payload.Length < 2) return;

                var indicator = payload[0];
                var header = payload[1];
                var start = (header & 0x80) != 0;
                var end = (header & 0x40) != 0;

                if (start)
                {
                    // Rebuild the original NAL header: F/NRI from the indicator, type from
                    // the FU header. Getting this wrong is the classic way to produce a
                    // stream that looks fine until something tries to decode it.
                    var rebuilt = (byte)((indicator & 0xE0) | (header & 0x1F));
                    BeginFragment([rebuilt]);
                }

                AppendFragment(payload[2..]);

                if (end && EndFragment() is { } complete) output.Add(complete);
                break;
            }

            default:
                // 1-23: a single NAL, already whole.
                if (type is >= 1 and <= 23) output.Add(payload.ToArray());
                break;
        }
    }
}

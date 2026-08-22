namespace OpenTrueView.Probe;

/// <summary>
/// RFC 7798. The HEVC NAL header is *two* bytes, not one:
/// F(1) Type(6) LayerId(6) TID(3), so the type is bits 1-6 of the first byte
/// - <c>(b0 &gt;&gt; 1) &amp; 0x3F</c>, not <c>b0 &amp; 0x1F</c>.
/// Types 0-47 are sent whole, 48 is AP (aggregation) and 49 is FU (fragmentation).
/// </summary>
public sealed class H265Depacketiser : DepacketiserBase
{
    public override string Codec => "H265";

    private const int Ap = 48;
    private const int Fu = 49;

    // 16-21 are the IRAP types that can begin a clip: BLA_W_LP, BLA_W_RADL, BLA_N_LP,
    // IDR_W_RADL, IDR_N_LP, CRA_NUT.
    private const int IrapFirst = 16;
    private const int IrapLast = 21;

    private const int NalVps = 32;
    private const int NalSps = 33;
    private const int NalPps = 34;

    private static int TypeOf(byte b0) => (b0 >> 1) & 0x3F;

    protected override bool IsKeyframeNal(byte[] nal) =>
        nal.Length > 0 && TypeOf(nal[0]) is >= IrapFirst and <= IrapLast;

    protected override bool IsParameterSetNal(byte[] nal)
    {
        if (nal.Length == 0) return false;
        var t = TypeOf(nal[0]);
        return t is NalVps or NalSps or NalPps;
    }

    protected override bool IsHevc => true;

    protected override int NalType(byte[] nal) => nal.Length > 0 ? TypeOf(nal[0]) : -1;

    protected override void Split(ReadOnlySpan<byte> payload, List<byte[]> output)
    {
        if (payload.Length < 2) return;

        var type = TypeOf(payload[0]);

        switch (type)
        {
            case Ap:
            {
                // 2-byte header, then repeating [2-byte big-endian size][NAL].
                var i = 2;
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

            case Fu:
            {
                if (payload.Length < 3) return;

                var fuHeader = payload[2];
                var start = (fuHeader & 0x80) != 0;
                var end = (fuHeader & 0x40) != 0;
                var fuType = fuHeader & 0x3F;

                if (start)
                {
                    // Rebuild the 2-byte header, substituting the real type back into the
                    // 6 type bits of byte 0 and leaving LayerId/TID in byte 1 untouched.
                    var b0 = (byte)((payload[0] & 0x81) | (fuType << 1));
                    BeginFragment([b0, payload[1]]);
                }

                AppendFragment(payload[3..]);

                if (end && EndFragment() is { } complete) output.Add(complete);
                break;
            }

            default:
                if (type <= 47) output.Add(payload.ToArray());
                break;
        }
    }
}

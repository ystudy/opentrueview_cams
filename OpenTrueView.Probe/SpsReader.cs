namespace OpenTrueView.Probe;

/// <summary>Whatever the sample entry needs that only the bitstream can tell us.</summary>
public sealed record SpsInfo(int Width, int Height)
{
    public bool IsUsable => Width > 0 && Height > 0;
}

/// <summary>
/// Reads bits out of an SPS, MSB first, undoing RBSP emulation prevention as it goes.
///
/// Encoders insert a 0x03 byte after any 0x00 0x00 pair so that a start code can never appear
/// inside a NAL body. That byte is not part of the syntax, so every offset after the first one
/// is wrong unless it is stripped first - which is exactly the sort of bug that yields a
/// plausible-but-wrong resolution rather than an obvious failure.
/// </summary>
public sealed class BitReader
{
    private readonly byte[] _data;
    private int _bit;

    public BitReader(ReadOnlySpan<byte> nal, int skipHeaderBytes)
    {
        _data = Unescape(nal, skipHeaderBytes);
    }

    /// <summary>
    /// The NAL body with emulation prevention undone, as bytes.
    ///
    /// <para>Exposed separately because bit-reading is not the only thing that needs it. Both
    /// <c>hvcC</c> and the RFC 6381 codec string copy profile_tier_level out of an HEVC SPS by
    /// offset rather than by parsing it - the twelve bytes are laid out in exactly the order both
    /// records want - and profile_tier_level is <b>full of zero bytes</b>, so it is one of the
    /// likeliest places in the whole bitstream for an encoder to have inserted a 0x03. Copying it
    /// raw shifts every field after the first pair of zeros.</para>
    /// </summary>
    public static byte[] Unescape(ReadOnlySpan<byte> nal, int skipHeaderBytes)
    {
        var rbsp = new List<byte>(nal.Length);
        var zeros = 0;

        for (var i = skipHeaderBytes; i < nal.Length; i++)
        {
            var b = nal[i];

            if (zeros >= 2 && b == 0x03)
            {
                zeros = 0;      // emulation prevention byte - drop it, do not count it
                continue;
            }

            zeros = b == 0x00 ? zeros + 1 : 0;
            rbsp.Add(b);
        }

        return rbsp.ToArray();
    }

    public bool HasMore => _bit < _data.Length * 8;

    public uint U(int bits)
    {
        uint value = 0;
        for (var i = 0; i < bits; i++) value = (value << 1) | U1();
        return value;
    }

    public uint U1()
    {
        if (_bit >= _data.Length * 8) return 0;

        var b = _data[_bit >> 3];
        var shift = 7 - (_bit & 7);
        _bit++;

        return (uint)((b >> shift) & 1);
    }

    /// <summary>Unsigned Exp-Golomb: count leading zeros, then read that many bits.</summary>
    public uint Ue()
    {
        var leadingZeros = 0;
        while (HasMore && U1() == 0 && leadingZeros < 32) leadingZeros++;

        if (leadingZeros == 0) return 0;
        return (uint)((1 << leadingZeros) - 1) + U(leadingZeros);
    }

    /// <summary>Signed Exp-Golomb.</summary>
    public int Se()
    {
        var k = Ue();
        var sign = (k & 1) == 0 ? -1 : 1;
        return sign * (int)((k + 1) / 2);
    }

    public void SkipScalingList(int size)
    {
        var lastScale = 8;
        var nextScale = 8;

        for (var i = 0; i < size; i++)
        {
            if (nextScale != 0)
            {
                var delta = Se();
                nextScale = (lastScale + delta + 256) % 256;
            }
            lastScale = nextScale == 0 ? lastScale : nextScale;
        }
    }
}

public static class SpsReader
{
    /// <summary>H.264 SPS is NAL type 7; H.265 SPS is type 33.</summary>
    public static byte[]? FindSps(IEnumerable<byte[]> parameterSets, bool hevc) =>
        parameterSets.FirstOrDefault(n => n.Length > 2 && (hevc
            ? ((n[0] >> 1) & 0x3F) == 33
            : (n[0] & 0x1F) == 7));

    public static SpsInfo? Read(byte[] sps, bool hevc) => hevc ? ReadHevc(sps) : ReadAvc(sps);

    /// <summary>
    /// The id a parameter set declares, so a later one can replace the same one rather than being
    /// collected alongside it.
    ///
    /// <para>This exists because of <c>cam-17</c>, which emits an SPS carrying two varying trailing
    /// bytes - a proprietary trailer a decoder ignores. Compared byte for byte every one of those
    /// is a new parameter set, and the recorder was keeping them all: 477,750 SPS NALs in a single
    /// five-minute segment near the end of a twelve-hour run, and files no decoder could open. The
    /// id is what says they are all the same SPS.</para>
    ///
    /// <para>Null when it cannot be read, which the caller has to treat as "keep it" rather than
    /// "discard it" - losing a parameter set costs footage, and keeping a spare costs bytes.</para>
    /// </summary>
    public static int? ParameterSetId(byte[] nal, bool hevc)
    {
        try
        {
            if (hevc)
            {
                if (nal.Length < 3) return null;
                var type = (nal[0] >> 1) & 0x3F;
                var r = new BitReader(nal, skipHeaderBytes: 2);

                switch (type)
                {
                    case 32:                        // VPS
                        return (int)r.U(4);         // vps_video_parameter_set_id

                    case 33:                        // SPS
                        r.U(4);                     // sps_video_parameter_set_id
                        var maxSubLayersMinus1 = (int)r.U(3);
                        r.U1();                     // sps_temporal_id_nesting_flag
                        SkipProfileTierLevel(r, maxSubLayersMinus1);
                        return (int)r.Ue();         // sps_seq_parameter_set_id

                    case 34:                        // PPS
                        return (int)r.Ue();         // pps_pic_parameter_set_id

                    default: return null;
                }
            }

            if (nal.Length < 2) return null;
            var avcType = nal[0] & 0x1F;
            var a = new BitReader(nal, skipHeaderBytes: 1);

            switch (avcType)
            {
                case 7:                             // SPS
                    a.U(8);                         // profile_idc
                    a.U(8);                         // constraint flags + reserved
                    a.U(8);                         // level_idc
                    return (int)a.Ue();             // seq_parameter_set_id

                case 8:                             // PPS
                    return (int)a.Ue();             // pic_parameter_set_id

                default: return null;
            }
        }
        catch
        {
            // A parameter set this cannot parse is still a parameter set. Saying so honestly is
            // the caller's cue to keep it rather than to drop it.
            return null;
        }
    }

    // ------------------------------------------------------------------ H.264

    private static SpsInfo? ReadAvc(byte[] sps)
    {
        try
        {
            var r = new BitReader(sps, skipHeaderBytes: 1);

            var profileIdc = r.U(8);
            r.U(8);                 // constraint flags + reserved
            r.U(8);                 // level_idc
            r.Ue();                 // seq_parameter_set_id

            uint chromaFormat = 1;  // 4:2:0 unless the high-profile block says otherwise
            var separateColourPlane = false;

            if (profileIdc is 100 or 110 or 122 or 244 or 44 or 83 or 86 or 118
                           or 128 or 138 or 139 or 134 or 135)
            {
                chromaFormat = r.Ue();
                if (chromaFormat == 3) separateColourPlane = r.U1() == 1;

                r.Ue();             // bit_depth_luma_minus8
                r.Ue();             // bit_depth_chroma_minus8
                r.U1();             // qpprime_y_zero_transform_bypass_flag

                if (r.U1() == 1)    // seq_scaling_matrix_present_flag
                    for (var i = 0; i < (chromaFormat != 3 ? 8 : 12); i++)
                        if (r.U1() == 1) r.SkipScalingList(i < 6 ? 16 : 64);
            }

            r.Ue();                 // log2_max_frame_num_minus4

            var picOrderCntType = r.Ue();
            if (picOrderCntType == 0)
            {
                r.Ue();             // log2_max_pic_order_cnt_lsb_minus4
            }
            else if (picOrderCntType == 1)
            {
                r.U1();             // delta_pic_order_always_zero_flag
                r.Se();             // offset_for_non_ref_pic
                r.Se();             // offset_for_top_to_bottom_field
                var cycle = r.Ue();
                for (var i = 0; i < cycle; i++) r.Se();
            }

            r.Ue();                 // max_num_ref_frames
            r.U1();                 // gaps_in_frame_num_value_allowed_flag

            var widthMbs = r.Ue() + 1;
            var heightMapUnits = r.Ue() + 1;
            var frameMbsOnly = r.U1();

            if (frameMbsOnly == 0) r.U1();  // mb_adaptive_frame_field_flag
            r.U1();                         // direct_8x8_inference_flag

            var width = (int)(widthMbs * 16);
            var height = (int)((2 - frameMbsOnly) * heightMapUnits * 16);

            if (r.U1() == 1)                // frame_cropping_flag
            {
                var left = r.Ue();
                var right = r.Ue();
                var top = r.Ue();
                var bottom = r.Ue();

                // Crop units depend on chroma subsampling, and on whether the picture is
                // frame- or field-coded. 4:2:0 is universal on this fleet but the general
                // form costs two lines.
                var subW = chromaFormat is 1 or 2 && !separateColourPlane ? 2 : 1;
                var subH = chromaFormat == 1 && !separateColourPlane ? 2 : 1;

                width -= (int)(left + right) * subW;
                height -= (int)(top + bottom) * subH * (int)(2 - frameMbsOnly);
            }

            return new SpsInfo(width, height);
        }
        catch
        {
            return null;
        }
    }

    // ------------------------------------------------------------------ H.265

    private static SpsInfo? ReadHevc(byte[] sps)
    {
        try
        {
            var r = new BitReader(sps, skipHeaderBytes: 2);

            r.U(4);                                 // sps_video_parameter_set_id
            var maxSubLayersMinus1 = (int)r.U(3);
            r.U1();                                 // sps_temporal_id_nesting_flag

            SkipProfileTierLevel(r, maxSubLayersMinus1);

            r.Ue();                                 // sps_seq_parameter_set_id

            var chromaFormat = r.Ue();
            if (chromaFormat == 3) r.U1();          // separate_colour_plane_flag

            var width = (int)r.Ue();
            var height = (int)r.Ue();

            if (r.U1() == 1)                        // conformance_window_flag
            {
                var left = r.Ue();
                var right = r.Ue();
                var top = r.Ue();
                var bottom = r.Ue();

                var subW = chromaFormat is 1 or 2 ? 2 : 1;
                var subH = chromaFormat == 1 ? 2 : 1;

                width -= (int)(left + right) * subW;
                height -= (int)(top + bottom) * subH;
            }

            return new SpsInfo(width, height);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// profile_tier_level is 12 bytes for the general layer, then two flags per sub-layer,
    /// then padding to a byte boundary, then a variable block per sub-layer. Cameras almost
    /// always use a single sub-layer, but skipping this wrongly silently corrupts the width
    /// and height that follow.
    /// </summary>
    internal static void SkipProfileTierLevel(BitReader r, int maxSubLayersMinus1)
    {
        r.U(8);                     // profile_space, tier_flag, profile_idc
        for (var i = 0; i < 4; i++) r.U(8);      // profile_compatibility_flags
        for (var i = 0; i < 6; i++) r.U(8);      // constraint indicator flags
        r.U(8);                     // general_level_idc

        var profilePresent = new bool[maxSubLayersMinus1];
        var levelPresent = new bool[maxSubLayersMinus1];

        for (var i = 0; i < maxSubLayersMinus1; i++)
        {
            profilePresent[i] = r.U1() == 1;
            levelPresent[i] = r.U1() == 1;
        }

        if (maxSubLayersMinus1 > 0)
            for (var i = maxSubLayersMinus1; i < 8; i++) r.U(2);

        for (var i = 0; i < maxSubLayersMinus1; i++)
        {
            if (profilePresent[i]) for (var j = 0; j < 11; j++) r.U(8);
            if (levelPresent[i]) r.U(8);
        }
    }
}

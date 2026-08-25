namespace OpenTrueView.Probe;

/// <summary>
/// G.711 encoding, both laws. The other direction of <see cref="G711Depacketiser"/>, which only
/// ever had to hand the samples on because a decoder was somebody else's problem.
///
/// <para>Written here rather than left to each client for one specific reason: <b>which law a
/// camera takes is the camera's business, not the caller's.</b> On this fleet cam-17 offers PCMA
/// and PCMU, cam-21 offers PCMU and G.726, and cam-23 offers PCMU at 16 kHz - so a phone that
/// encoded before sending would have to know each camera's menu, and would be wrong the first
/// time a camera was replaced. The wire contract into this system is plain 16-bit PCM at a rate
/// the server names, and the choice of law is made where the menu is known.</para>
/// </summary>
public static class G711
{
    private const int Bias = 0x84;
    private const int Clip = 32635;

    /// <summary>
    /// One sample to µ-law. The standard's own algorithm: bias, find the segment, keep four bits
    /// of mantissa, invert. Written out rather than table-driven because the table would be the
    /// thing to get wrong and this is checked against the reverse mapping in the self-test.
    /// </summary>
    public static byte ToMuLaw(short sample)
    {
        // Widened to int BEFORE the negation, and that is the whole reason this is not written
        // in short. -(-32768) does not fit in a short: it is -32768 again, so the magnitude stays
        // negative and every field after it is read out of a number that is still signed. The
        // sample decodes to full-scale of the WRONG SIGN - a 65535-count error on one sample,
        // which is an audible click and reads as a bad microphone rather than as a bad encoder.
        // It survives every test whose fixture never happens to contain the rail.
        int value = sample;

        var sign = (value >> 8) & 0x80;
        if (sign != 0) value = -value;
        if (value > Clip) value = Clip;

        value += Bias;

        var exponent = 7;
        for (var mask = 0x4000; (value & mask) == 0 && exponent > 0; mask >>= 1) exponent--;

        var mantissa = (value >> (exponent + 3)) & 0x0F;

        return (byte)~(sign | (exponent << 4) | mantissa);
    }

    /// <summary>One sample to A-law. Same shape, a different companding curve and a fixed 0x55 mask.</summary>
    public static byte ToALaw(short sample)
    {
        int magnitude = sample;                       // int before the negation - see ToMuLaw

        var sign = ((~magnitude) >> 8) & 0x80;
        if (sign == 0) magnitude = -magnitude;
        if (magnitude > Clip) magnitude = Clip;

        int value;

        if (magnitude >= 256)
        {
            var exponent = 7;
            for (var mask = 0x4000; (magnitude & mask) == 0 && exponent > 0; mask >>= 1) exponent--;

            var mantissa = (magnitude >> (exponent + 3)) & 0x0F;
            value = (exponent << 4) | mantissa;
        }
        else value = magnitude >> 4;

        return (byte)((value | sign) ^ 0x55);
    }

    /// <summary>
    /// A block of little-endian 16-bit PCM to G.711. An odd trailing byte is dropped rather than
    /// padded: half a sample is not a sample, and inventing the other half of it puts a click in
    /// somebody's ear on every packet boundary.
    /// </summary>
    public static byte[] Encode(ReadOnlySpan<byte> pcm, AudioKind law)
    {
        var count = pcm.Length / 2;
        var outp = new byte[count];

        for (var i = 0; i < count; i++)
        {
            var sample = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
            outp[i] = law == AudioKind.Pcma ? ToALaw(sample) : ToMuLaw(sample);
        }

        return outp;
    }
}

/// <summary>
/// Which of a backchannel's menu to actually send, and why that is a decision rather than a
/// lookup.
///
/// <para>A backchannel offers formats, not a format - cam-24 lists twenty-five - and the client
/// picks one. Picking the camera's first preference would be wrong on this fleet twice over:
/// cam-24 leads with <b>L16 at 8 kHz</b>, which is uncompressed 128 kbit/s from a phone on a
/// cellular link, and cam-26 leads with <b>AAC at 64 kHz</b>, which would need an encoder in a
/// path that has never had one and would put a patent-encumbered codec on the sending side of a
/// product that deliberately only ever remuxes.</para>
///
/// <para>So G.711 wins, at the lowest rate offered: it is 64 kbit/s, it is a shift and a compare
/// per sample, it is unencumbered, and <b>every camera on this fleet that offers a backchannel at
/// all offers it</b> - which was measured rather than assumed, by <c>audio</c>.</para>
/// </summary>
public sealed record BackchannelFormat(SdpFormat Format, AudioKind Law)
{
    /// <summary>Samples per second the caller must send. Named rather than assumed: cam-23 wants 16 kHz.</summary>
    public int Rate => Format.ClockRate;

    public string Summary => $"{Format.Codec} {Format.ClockRate} Hz";
}

public static class Backchannel
{
    /// <summary>
    /// How much audio goes in one RTP packet. Twenty milliseconds is what telephony has used for
    /// forty years and what every camera here expects: shorter multiplies the packet overhead
    /// against a 64 kbit/s payload, longer adds latency to a person's own voice, which is the one
    /// kind of delay people notice immediately.
    /// </summary>
    public static readonly TimeSpan PacketLength = TimeSpan.FromMilliseconds(20);

    /// <summary>
    /// Picks a format out of what the camera offered, or null if there is nothing sendable.
    ///
    /// <para>Null is a real answer and not a failure: a camera that offers only L16 and AAC has a
    /// backchannel this cannot drive, and saying so is better than sending it something it did not
    /// offer and calling that support.</para>
    /// </summary>
    public static BackchannelFormat? Choose(SdpMedia media)
    {
        var usable = media.Formats
            .Where(f => f.IsUsable && Law(f.Codec) is not AudioKind.None)
            .Where(f => f.Channels <= 1)
            .OrderBy(f => f.ClockRate)              // the cheapest that works
            .ToList();

        var pick = usable.FirstOrDefault();

        return pick is null ? null : new BackchannelFormat(pick, Law(pick.Codec));
    }

    private static AudioKind Law(string? codec) => codec?.ToUpperInvariant() switch
    {
        "PCMU" => AudioKind.Pcmu,
        "PCMA" => AudioKind.Pcma,
        _ => AudioKind.None
    };

    /// <summary>
    /// Wraps a payload in an RTP header, RFC 3550. Twelve bytes: version 2, no padding, no
    /// extension, no CSRCs, the payload type the camera named, a sequence number, a timestamp in
    /// samples and a synchronisation source.
    ///
    /// <para>The <b>marker bit is set on the first packet of a talk burst and on no other</b>,
    /// which is what RFC 3551 says it means for audio: the start of a talkspurt after silence. It
    /// is the only thing in the header that tells a camera the difference between somebody
    /// beginning to speak and a stream that never stopped.</para>
    /// </summary>
    public static byte[] Packet(
        byte payloadType, ushort sequence, uint timestamp, uint ssrc, ReadOnlySpan<byte> payload,
        bool marker = false)
    {
        var packet = new byte[12 + payload.Length];

        packet[0] = 0x80;                                            // version 2
        packet[1] = (byte)((marker ? 0x80 : 0) | (payloadType & 0x7F));
        packet[2] = (byte)(sequence >> 8);
        packet[3] = (byte)sequence;
        packet[4] = (byte)(timestamp >> 24);
        packet[5] = (byte)(timestamp >> 16);
        packet[6] = (byte)(timestamp >> 8);
        packet[7] = (byte)timestamp;
        packet[8] = (byte)(ssrc >> 24);
        packet[9] = (byte)(ssrc >> 16);
        packet[10] = (byte)(ssrc >> 8);
        packet[11] = (byte)ssrc;

        payload.CopyTo(packet.AsSpan(12));
        return packet;
    }
}

namespace OpenTrueView.Probe;

/// <summary>One audio access unit, ready to become an MP4 sample.</summary>
public sealed record AudioFrame(byte[] Data, uint RtpTimestamp, DateTimeOffset Utc, int Samples);

/// <summary>How this fleet's audio arrives, which is three formats rather than the one assumed.</summary>
public enum AudioKind { None, Pcma, Pcmu, Aac }

/// <summary>
/// Turning audio RTP into access units.
///
/// <para><b>The fleet needs two implementations, not one.</b> Ten cameras send G.711 - PCMA on
/// four, PCMU on six - where the payload is simply the samples and a packet is an access unit.
/// The four Reolinks send AAC under MPEG4-GENERIC, which prefixes an AU-headers section saying
/// how many units are in the packet and how long each is, and can carry several per packet.
/// Treating an AAC payload as raw samples produces a file that plays as a burst of noise, which
/// is the sort of failure nobody notices until somebody listens to evidence.</para>
/// </summary>
public abstract class AudioDepacketiser
{
    public abstract AudioKind Kind { get; }

    /// <summary>Samples per second, from the rtpmap and never from the payload type.</summary>
    public int ClockRate { get; protected init; }

    public int Channels { get; protected init; }

    /// <summary>Access units from one RTP packet. Usually one; AAC may carry several.</summary>
    public abstract IEnumerable<AudioFrame> Push(byte[] payload, uint timestamp, DateTimeOffset arrived);

    /// <summary>
    /// Chooses an implementation from what the camera said it was about to send.
    ///
    /// <para>Keyed on the rtpmap encoding name, never on the payload type. cam-23 declares
    /// payload type 0 - which RFC 3551 fixes as PCMU at 8000 Hz - and then says PCMU/16000
    /// beside it. The rtpmap wins, so that camera records at the rate it is really sending
    /// rather than at half speed.</para>
    /// </summary>
    public static AudioDepacketiser? For(SdpMedia media)
    {
        if (!media.IsAudio || media.Codec is not { Length: > 0 } codec) return null;

        return codec.ToUpperInvariant() switch
        {
            "PCMA" => new G711Depacketiser(AudioKind.Pcma, media),
            "PCMU" => new G711Depacketiser(AudioKind.Pcmu, media),
            "MPEG4-GENERIC" => AacDepacketiser.TryCreate(media),
            _ => null
        };
    }
}

/// <summary>
/// G.711, both laws. RFC 3551: the payload is the samples, one byte each, no header of any kind.
/// </summary>
public sealed class G711Depacketiser : AudioDepacketiser
{
    public override AudioKind Kind { get; }

    public G711Depacketiser(AudioKind kind, SdpMedia media)
    {
        Kind = kind;
        ClockRate = media.ClockRate;
        Channels = media.Channels;
    }

    public override IEnumerable<AudioFrame> Push(byte[] payload, uint timestamp, DateTimeOffset arrived)
    {
        if (payload.Length == 0) yield break;

        // One byte per sample per channel, so the sample count - which is what the MP4 duration
        // is measured in - comes straight from the length.
        yield return new AudioFrame(payload, timestamp, arrived, payload.Length / Math.Max(1, Channels));
    }
}

/// <summary>
/// AAC over RTP, RFC 3640 AAC-hbr - the mode every camera that sends AAC uses.
///
/// <para>The payload begins with a 16-bit AU-headers-length <b>in bits</b>, then that many bits
/// of headers, then the access units back to back. Each header is sizelength bits of octet
/// length followed by indexlength bits (first header) or indexdeltalength bits (the rest), which
/// are interleaving indices this ignores - cameras do not interleave, and a stream that did
/// would need reordering rather than a different reader.</para>
///
/// <para>Those lengths are not guessable: they come from the fmtp line, and 13/3/3 is only the
/// common case. Getting sizelength wrong shifts every access unit boundary in the packet.</para>
/// </summary>
public sealed class AacDepacketiser : AudioDepacketiser
{
    public override AudioKind Kind => AudioKind.Aac;

    private readonly int _sizeLength, _indexLength, _indexDeltaLength;

    /// <summary>AudioSpecificConfig, for the esds box. Two bytes at every rate this fleet uses.</summary>
    public byte[] Config { get; }

    private AacDepacketiser(SdpMedia media, int sizeLength, int indexLength, int indexDeltaLength, byte[] config)
    {
        ClockRate = media.ClockRate;
        Channels = media.Channels;
        _sizeLength = sizeLength;
        _indexLength = indexLength;
        _indexDeltaLength = indexDeltaLength;
        Config = config;
    }

    public static AacDepacketiser? TryCreate(SdpMedia media)
    {
        // Only AAC-hbr is handled. aac-lbr packs its headers differently and no camera here
        // sends it, so refusing is better than reading it wrongly and writing noise.
        var mode = media.FmtpValue("mode");
        if (mode is not null && !mode.Equals("AAC-hbr", StringComparison.OrdinalIgnoreCase)) return null;

        var size = Int(media.FmtpValue("sizelength"), 13);
        var index = Int(media.FmtpValue("indexlength"), 3);
        var delta = Int(media.FmtpValue("indexdeltalength"), 3);

        if (size is <= 0 or > 32) return null;

        var config = Hex(media.FmtpValue("config"))
                     ?? AudioSpecificConfig(media.ClockRate, media.Channels);

        return new AacDepacketiser(media, size, index, delta, config);

        static int Int(string? s, int fallback) => int.TryParse(s, out var v) ? v : fallback;
    }

    public override IEnumerable<AudioFrame> Push(byte[] payload, uint timestamp, DateTimeOffset arrived)
    {
        if (payload.Length < 2) yield break;

        var headerBits = (payload[0] << 8) | payload[1];
        var headerBytes = (headerBits + 7) / 8;

        if (headerBytes <= 0 || 2 + headerBytes > payload.Length) yield break;

        var reader = new BitCursor(payload, 2 * 8);
        var sizes = new List<int>();

        for (var bit = 0; bit + _sizeLength <= headerBits; )
        {
            sizes.Add((int)reader.Read(_sizeLength));
            bit += _sizeLength;

            var indexBits = sizes.Count == 1 ? _indexLength : _indexDeltaLength;
            if (bit + indexBits > headerBits) break;

            reader.Read(indexBits);
            bit += indexBits;
        }

        var offset = 2 + headerBytes;

        // Every access unit in one packet shares the packet timestamp in RFC 3640, and the ones
        // after the first are that many frames later. 1024 samples per frame is fixed for AAC-LC,
        // which is what every camera here sends.
        var frameIndex = 0;

        foreach (var size in sizes)
        {
            if (size <= 0 || offset + size > payload.Length) yield break;

            yield return new AudioFrame(
                payload[offset..(offset + size)],
                (uint)(timestamp + frameIndex * 1024),
                arrived,
                1024);

            offset += size;
            frameIndex++;
        }
    }

    /// <summary>
    /// A minimal AudioSpecificConfig for a camera that sends no config= : AAC-LC, the declared
    /// rate, the declared channel count. Five bits of object type, four of rate index, four of
    /// channels.
    /// </summary>
    internal static byte[] AudioSpecificConfig(int rate, int channels)
    {
        int[] rates = [96000, 88200, 64000, 48000, 44100, 32000, 24000, 22050,
                       16000, 12000, 11025, 8000, 7350];

        var index = Array.IndexOf(rates, rate);
        if (index < 0) index = 11;                      // 8000, the commonest here

        var value = (2 << 11) | (index << 7) | (Math.Clamp(channels, 1, 7) << 3);
        return [(byte)(value >> 8), (byte)value];
    }

    private static byte[]? Hex(string? s)
    {
        if (s is not { Length: > 1 } || s.Length % 2 != 0) return null;

        var bytes = new byte[s.Length / 2];

        for (var i = 0; i < bytes.Length; i++)
            if (!byte.TryParse(s.AsSpan(i * 2, 2), System.Globalization.NumberStyles.HexNumber,
                               null, out bytes[i])) return null;

        return bytes;
    }

    /// <summary>Reads big-endian bit fields, which is what every length in RFC 3640 is.</summary>
    private struct BitCursor(byte[] data, int bitOffset)
    {
        private int _bit = bitOffset;

        public uint Read(int bits)
        {
            uint value = 0;

            for (var i = 0; i < bits; i++)
            {
                var byteIndex = _bit >> 3;
                if (byteIndex >= data.Length) return value << (bits - i);

                var bit = (data[byteIndex] >> (7 - (_bit & 7))) & 1;
                value = (value << 1) | (uint)bit;
                _bit++;
            }

            return value;
        }
    }
}

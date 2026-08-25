using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// A QR code encoder, written here rather than pulled in, for the same reason SOAP, RTSP, SNTP,
/// STUN and DPAPI were: the zero-NuGet line. The one consumer is the phone-pairing panel, which
/// puts an address, an API token and the certificate fingerprint into one scan - see
/// <see cref="Pairing"/> for what the payload is.
///
/// <para><b>Byte mode, error-correction level M, always.</b> The payload is JSON, which the
/// alphanumeric mode cannot carry (no lowercase), and M is the ordinary middle setting: a phone
/// scanning a screen is about the cleanest capture a QR code ever gets, so L would work too, but
/// M costs one symbol version and shrugs off a smudged screen. Hardcoding both keeps the tables
/// here to a quarter of the standard's.</para>
///
/// <para><b>How it is verified, honestly stated.</b> The self-test pins the two hardcoded tables
/// against each other (every version's block structure must sum to its total codeword count, and
/// the placement routine must find exactly the module count those codewords need - geometry
/// checking arithmetic), checks every Reed-Solomon block by its syndromes, and decodes a symbol
/// back through <see cref="ReadBack"/>. ReadBack shares this file's traversal code, so it proves
/// the encoding is self-consistent rather than that the traversal matches the standard - that
/// half was settled by decoding real symbols with an independent decoder (jsQR) in a browser,
/// which is the same rule as every codec question here: decided by attempting it.</para>
/// </summary>
public static class QrCode
{
    // ------------------------------------------------------------------ the symbol

    /// <summary>One finished symbol. <c>Dark[row, col]</c>, no quiet zone - the renderer adds it.</summary>
    public sealed record Symbol(int Version, int Size, bool[,] Dark)
    {
        /// <summary>
        /// The symbol as a standalone SVG. Deliberately black on white rather than theme tokens:
        /// this is the one picture on the site that exists to be read by a camera, and the quiet
        /// zone plus contrast are part of the QR standard, not a styling choice. The four-module
        /// quiet zone is the standard's own minimum.
        /// </summary>
        public string ToSvg()
        {
            const int quiet = 4;
            var w = Size + 2 * quiet;
            var sb = new StringBuilder();

            sb.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {w} {w}\" " +
                      "shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"pairing code\">");
            sb.Append($"<rect width=\"{w}\" height=\"{w}\" fill=\"#fff\"/>");
            sb.Append("<path fill=\"#000\" d=\"");

            // One path of horizontal runs, which keeps a version-9 symbol to a few KB of markup.
            for (var r = 0; r < Size; r++)
            {
                var c = 0;
                while (c < Size)
                {
                    if (!Dark[r, c]) { c++; continue; }
                    var start = c;
                    while (c < Size && Dark[r, c]) c++;
                    sb.Append($"M{start + quiet} {r + quiet}h{c - start}v1h-{c - start}z");
                }
            }

            sb.Append("\"/></svg>");
            return sb.ToString();
        }
    }

    // ------------------------------------------------------------------ tables

    /// <summary>Total codewords (data + error correction) per version, from the standard.</summary>
    internal static readonly int[] TotalCodewords =
    [
        0, // versions are 1-based
        26, 44, 70, 100, 134, 172, 196, 242, 292, 346,
        404, 466, 532, 581, 655, 733, 815, 901, 991, 1085,
        1156, 1258, 1364, 1474, 1588, 1706, 1828, 1921, 2051, 2185,
        2323, 2465, 2611, 2761, 2876, 3034, 3196, 3362, 3532, 3706
    ];

    /// <summary>
    /// Block structure at level M per version: EC codewords per block, then group 1's block count
    /// and data length, then group 2's. The self-test cross-checks every row against
    /// <see cref="TotalCodewords"/>, so a mistyped entry fails loudly rather than producing a
    /// symbol no scanner reads.
    /// </summary>
    internal static readonly (int Ec, int G1Blocks, int G1Data, int G2Blocks, int G2Data)[] BlocksM =
    [
        default, // 1-based
        (10, 1, 16, 0, 0),   (16, 1, 28, 0, 0),   (26, 1, 44, 0, 0),   (18, 2, 32, 0, 0),
        (24, 2, 43, 0, 0),   (16, 4, 27, 0, 0),   (18, 4, 31, 0, 0),   (22, 2, 38, 2, 39),
        (22, 3, 36, 2, 37),  (26, 4, 43, 1, 44),  (30, 1, 50, 4, 51),  (22, 6, 36, 2, 37),
        (22, 8, 37, 1, 38),  (24, 4, 40, 5, 41),  (24, 5, 41, 5, 42),  (28, 7, 45, 3, 46),
        (28, 10, 46, 1, 47), (26, 9, 43, 4, 44),  (26, 3, 44, 11, 45), (26, 3, 41, 13, 42),
        (26, 17, 42, 0, 0),  (28, 17, 46, 0, 0),  (28, 4, 47, 14, 48), (28, 6, 45, 14, 46),
        (28, 8, 47, 13, 48), (28, 19, 46, 4, 47), (28, 22, 45, 3, 46), (28, 3, 45, 23, 46),
        (28, 21, 45, 7, 46), (28, 19, 47, 10, 48),(28, 2, 46, 29, 47), (28, 10, 46, 23, 47),
        (28, 14, 46, 21, 47),(28, 14, 46, 23, 47),(28, 12, 47, 26, 48),(28, 6, 47, 34, 48),
        (28, 29, 46, 14, 47),(28, 13, 46, 32, 47),(28, 40, 47, 7, 48), (28, 18, 47, 31, 48)
    ];

    /// <summary>
    /// Alignment pattern centre coordinates per version. Always starts at 6 and ends at size-7,
    /// which the self-test pins for all forty rather than trusting the typing.
    /// </summary>
    internal static readonly int[][] AlignmentPositions =
    [
        [], // 1-based; version 1 has none
        [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34],
        [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50], [6, 30, 54], [6, 32, 58], [6, 34, 62],
        [6, 26, 46, 66], [6, 26, 48, 70], [6, 26, 50, 74], [6, 30, 54, 78], [6, 30, 56, 82],
        [6, 30, 58, 86], [6, 34, 62, 90],
        [6, 28, 50, 72, 94], [6, 26, 50, 74, 98], [6, 30, 54, 78, 102], [6, 28, 54, 80, 106],
        [6, 32, 58, 84, 110], [6, 30, 58, 86, 114], [6, 34, 62, 90, 118],
        [6, 26, 50, 74, 98, 122], [6, 30, 54, 78, 102, 126], [6, 26, 52, 78, 104, 130],
        [6, 30, 56, 82, 108, 134], [6, 34, 60, 86, 112, 138], [6, 30, 58, 86, 114, 142],
        [6, 34, 62, 90, 118, 146],
        [6, 30, 54, 78, 102, 126, 150], [6, 24, 50, 76, 102, 128, 154],
        [6, 28, 54, 80, 106, 132, 158], [6, 32, 58, 84, 110, 136, 162],
        [6, 26, 54, 82, 110, 138, 166], [6, 30, 58, 86, 114, 142, 170]
    ];

    /// <summary>
    /// Leftover bits after the interleaved codewords - the data region is not always a whole
    /// number of bytes. Zero-filled, and the placement loop asserts the count comes out exact.
    /// </summary>
    internal static int RemainderBits(int version) => version switch
    {
        1 => 0,
        >= 2 and <= 6 => 7,
        >= 7 and <= 13 => 0,
        >= 14 and <= 20 => 3,
        >= 21 and <= 27 => 4,
        >= 28 and <= 34 => 3,
        _ => 0
    };

    /// <summary>Data codewords available at level M.</summary>
    internal static int DataCodewords(int version)
    {
        var b = BlocksM[version];
        return b.G1Blocks * b.G1Data + b.G2Blocks * b.G2Data;
    }

    internal static int SizeOf(int version) => 17 + 4 * version;

    // ------------------------------------------------------------------ GF(256) and Reed-Solomon

    private static readonly byte[] Exp = new byte[512];
    private static readonly byte[] Log = new byte[256];

    static QrCode()
    {
        // The QR polynomial: x^8 + x^4 + x^3 + x^2 + 1.
        var x = 1;
        for (var i = 0; i < 255; i++)
        {
            Exp[i] = (byte)x;
            Log[x] = (byte)i;
            x <<= 1;
            if (x >= 256) x ^= 0x11D;
        }
        for (var i = 255; i < 512; i++) Exp[i] = Exp[i - 255];
    }

    private static byte Mul(byte a, byte b) => a == 0 || b == 0 ? (byte)0 : Exp[Log[a] + Log[b]];

    /// <summary>The generator polynomial for <paramref name="ecLen"/> EC codewords - the product of (x - a^i).</summary>
    internal static byte[] Generator(int ecLen)
    {
        var g = new byte[] { 1 };
        for (var i = 0; i < ecLen; i++)
        {
            var next = new byte[g.Length + 1];
            for (var j = 0; j < g.Length; j++)
            {
                next[j] ^= Mul(g[j], Exp[i]);
                next[j + 1] ^= g[j];
            }
            g = next;
        }
        // Highest-degree coefficient first for the division below.
        Array.Reverse(g);
        return g;
    }

    /// <summary>Reed-Solomon EC codewords for one block: the remainder of data*x^ecLen / generator.</summary>
    internal static byte[] EcFor(ReadOnlySpan<byte> data, int ecLen)
    {
        var gen = Generator(ecLen);
        var rem = new byte[data.Length + ecLen];
        data.CopyTo(rem);

        for (var i = 0; i < data.Length; i++)
        {
            var lead = rem[i];
            if (lead == 0) continue;
            for (var j = 0; j < gen.Length; j++)
                rem[i + j] ^= Mul(gen[j], lead);
        }

        return rem[^ecLen..];
    }

    /// <summary>
    /// The syndromes of a full codeword block - all zero exactly when the block is a valid RS
    /// codeword. The self-test's check on every block of every symbol it makes.
    /// </summary>
    internal static bool SyndromesZero(ReadOnlySpan<byte> block, int ecLen)
    {
        for (var i = 0; i < ecLen; i++)
        {
            byte s = 0;
            foreach (var b in block) s = (byte)(Mul(s, Exp[i]) ^ b);
            if (s != 0) return false;
        }
        return true;
    }

    // ------------------------------------------------------------------ format and version info

    /// <summary>BCH remainder: <paramref name="value"/> already shifted left, divided by <paramref name="generator"/>.</summary>
    private static int BchRemainder(int value, int generator)
    {
        var genDegree = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)generator);
        for (var degree = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)Math.Max((uint)value, 1));
             degree >= genDegree && value != 0;
             degree = 31 - System.Numerics.BitOperations.LeadingZeroCount((uint)value))
            value ^= generator << (degree - genDegree);
        return value;
    }

    /// <summary>The 15 format bits for level M and a mask: 5 data bits, BCH(15,5), then the fixed XOR.</summary>
    internal static int FormatBits(int mask)
    {
        const int levelM = 0b00;
        var data = (levelM << 3) | mask;
        var code = (data << 10) | BchRemainder(data << 10, 0b10100110111);
        return code ^ 0b101010000010010;
    }

    /// <summary>The 18 version bits for versions 7 and up: 6 data bits and BCH(18,6).</summary>
    internal static int VersionBits(int version) =>
        (version << 12) | BchRemainder(version << 12, 0b1111100100101);

    // ------------------------------------------------------------------ encoding

    /// <summary>UTF-8 bytes this text costs, and the smallest version that carries them at M.</summary>
    internal static int VersionFor(int byteCount)
    {
        for (var v = 1; v <= 40; v++)
        {
            // 4 mode bits + the character count (8 bits through version 9, 16 after) must fit
            // alongside the data within the version's data codewords.
            var headerBits = 4 + (v <= 9 ? 8 : 16);
            if (headerBits + 8 * byteCount <= 8 * DataCodewords(v)) return v;
        }
        throw new ArgumentException($"{byteCount} bytes is more than any QR symbol carries at level M.");
    }

    public static Symbol Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text);
        if (bytes.Length == 0) throw new ArgumentException("Nothing to encode.");

        var version = VersionFor(bytes.Length);
        var dataLen = DataCodewords(version);

        // ---- the bit stream: mode, count, data, terminator, padding
        var bits = new List<bool>(8 * dataLen);
        void Push(int value, int count)
        {
            for (var i = count - 1; i >= 0; i--) bits.Add(((value >> i) & 1) != 0);
        }

        Push(0b0100, 4); // byte mode
        Push(bytes.Length, version <= 9 ? 8 : 16);
        foreach (var b in bytes) Push(b, 8);

        // Terminator: up to four zero bits, fewer at a full symbol.
        Push(0, Math.Min(4, 8 * dataLen - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);

        var data = new byte[dataLen];
        for (var i = 0; i < bits.Count; i++)
            if (bits[i]) data[i / 8] |= (byte)(0x80 >> (i % 8));

        // Pad bytes, alternating - the standard's own filler.
        for (int i = bits.Count / 8, alt = 0; i < dataLen; i++, alt++)
            data[i] = alt % 2 == 0 ? (byte)0xEC : (byte)0x11;

        // ---- blocks, EC, interleave
        var (ec, g1Blocks, g1Data, g2Blocks, g2Data) = BlocksM[version];
        var blocks = new List<byte[]>();
        var ecs = new List<byte[]>();
        var offset = 0;

        for (var i = 0; i < g1Blocks + g2Blocks; i++)
        {
            var len = i < g1Blocks ? g1Data : g2Data;
            var block = data.AsSpan(offset, len).ToArray();
            offset += len;
            blocks.Add(block);
            ecs.Add(EcFor(block, ec));
        }

        var interleaved = new List<byte>(TotalCodewords[version]);
        var maxData = Math.Max(g1Data, g2Blocks > 0 ? g2Data : 0);
        for (var i = 0; i < maxData; i++)
            foreach (var block in blocks)
                if (i < block.Length) interleaved.Add(block[i]);
        for (var i = 0; i < ec; i++)
            foreach (var e in ecs)
                interleaved.Add(e[i]);

        // ---- the matrix
        var size = SizeOf(version);
        var dark = new bool[size, size];
        var reserved = new bool[size, size];
        PlaceFunctionPatterns(version, dark, reserved);

        // Data bits, zigzag, plus the version's remainder bits of zero. The count coming out
        // exact is the geometry agreeing with the codeword table, and it is asserted rather
        // than trusted because both are hand-typed.
        var payloadBits = interleaved.Count * 8 + RemainderBits(version);
        var placed = 0;
        foreach (var (r, c) in DataOrder(size, reserved))
        {
            if (placed < interleaved.Count * 8)
                dark[r, c] = (interleaved[placed / 8] & (0x80 >> (placed % 8))) != 0;
            placed++;
        }
        if (placed != payloadBits)
            throw new InvalidOperationException(
                $"version {version} has {placed} data modules and its codewords need {payloadBits} - " +
                "the geometry and the codeword table disagree.");

        // ---- choose the mask the standard's own penalty rules like best
        var bestPenalty = int.MaxValue;
        bool[,]? best = null;

        for (var mask = 0; mask < 8; mask++)
        {
            var candidate = (bool[,])dark.Clone();
            ApplyMask(candidate, reserved, mask);
            PlaceFormatBits(candidate, size, FormatBits(mask));
            var penalty = Penalty(candidate, size);
            if (penalty < bestPenalty)
            {
                bestPenalty = penalty;
                best = candidate;
            }
        }

        return new Symbol(version, size, best!);
    }

    // ------------------------------------------------------------------ function patterns

    internal static void PlaceFunctionPatterns(int version, bool[,] dark, bool[,] reserved)
    {
        var size = SizeOf(version);

        void Finder(int top, int left)
        {
            for (var r = -1; r <= 7; r++)
                for (var c = -1; c <= 7; c++)
                {
                    var rr = top + r;
                    var cc = left + c;
                    if (rr < 0 || rr >= size || cc < 0 || cc >= size) continue;
                    reserved[rr, cc] = true;
                    // The 7x7 pattern: ring at distance 0 and centre 3x3 dark, separator light.
                    var inPattern = r is >= 0 and <= 6 && c is >= 0 and <= 6;
                    dark[rr, cc] = inPattern &&
                        (r == 0 || r == 6 || c == 0 || c == 6 || (r is >= 2 and <= 4 && c is >= 2 and <= 4));
                }
        }

        Finder(0, 0);
        Finder(0, size - 7);
        Finder(size - 7, 0);

        // Timing patterns.
        for (var i = 8; i < size - 8; i++)
        {
            reserved[6, i] = true;
            dark[6, i] = i % 2 == 0;
            reserved[i, 6] = true;
            dark[i, 6] = i % 2 == 0;
        }

        // Alignment patterns - every centre pair except the three that would sit on a finder.
        var centres = AlignmentPositions[version];
        foreach (var cr in centres)
            foreach (var cc in centres)
            {
                if ((cr <= 8 && cc <= 8) || (cr <= 8 && cc >= size - 9) || (cr >= size - 9 && cc <= 8))
                    continue;
                for (var r = -2; r <= 2; r++)
                    for (var c = -2; c <= 2; c++)
                    {
                        reserved[cr + r, cc + c] = true;
                        dark[cr + r, cc + c] =
                            Math.Max(Math.Abs(r), Math.Abs(c)) != 1;
                    }
            }

        // The dark module, and the format areas - reserved now so data placement skips them,
        // written per mask later.
        dark[size - 8, 8] = true;
        reserved[size - 8, 8] = true;

        for (var i = 0; i <= 8; i++)
        {
            if (i != 6) { reserved[8, i] = true; reserved[i, 8] = true; }
        }
        for (var i = 0; i < 8; i++)
        {
            reserved[8, size - 1 - i] = true;
            reserved[size - 1 - i, 8] = true;
        }

        // Version information, 7 and up: two 6x3 blocks beside the finders.
        if (version >= 7)
        {
            var bits = VersionBits(version);
            for (var i = 0; i < 18; i++)
            {
                var on = ((bits >> i) & 1) != 0;
                var r = i / 3;
                var c = i % 3;
                dark[size - 11 + c, r] = on;
                reserved[size - 11 + c, r] = true;
                dark[r, size - 11 + c] = on;
                reserved[r, size - 11 + c] = true;
            }
        }
    }

    /// <summary>
    /// The zigzag every data bit follows: column pairs from the right edge, alternating upward
    /// and downward, skipping the vertical timing column and every reserved module. Shared with
    /// <see cref="ReadBack"/> so the two cannot disagree about the order - which also means the
    /// order itself is vouched for by the external decode, not by the read-back.
    /// </summary>
    internal static IEnumerable<(int R, int C)> DataOrder(int size, bool[,] reserved)
    {
        var upward = true;
        for (var right = size - 1; right > 0; right -= 2)
        {
            if (right == 6) right--; // the timing column is not a data column
            for (var i = 0; i < size; i++)
            {
                var r = upward ? size - 1 - i : i;
                for (var dc = 0; dc < 2; dc++)
                {
                    var c = right - dc;
                    if (!reserved[r, c]) yield return (r, c);
                }
            }
            upward = !upward;
        }
    }

    private static void ApplyMask(bool[,] dark, bool[,] reserved, int mask)
    {
        var size = dark.GetLength(0);
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
            {
                if (reserved[r, c]) continue;
                var flip = mask switch
                {
                    0 => (r + c) % 2 == 0,
                    1 => r % 2 == 0,
                    2 => c % 3 == 0,
                    3 => (r + c) % 3 == 0,
                    4 => (r / 2 + c / 3) % 2 == 0,
                    5 => r * c % 2 + r * c % 3 == 0,
                    6 => (r * c % 2 + r * c % 3) % 2 == 0,
                    _ => ((r + c) % 2 + r * c % 3) % 2 == 0
                };
                if (flip) dark[r, c] = !dark[r, c];
            }
    }

    /// <summary>Both copies of the 15 format bits, bit 14 first, in the standard's positions.</summary>
    private static void PlaceFormatBits(bool[,] dark, int size, int format)
    {
        bool Bit(int i) => ((format >> i) & 1) != 0;

        // Around the top-left finder.
        var around = new (int R, int C)[]
        {
            (8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8),
            (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)
        };
        for (var i = 0; i < 15; i++) dark[around[i].R, around[i].C] = Bit(14 - i);

        // Split between the bottom-left and top-right finders.
        for (var i = 0; i < 7; i++) dark[size - 1 - i, 8] = Bit(14 - i);
        for (var i = 7; i < 15; i++) dark[8, size - 15 + i] = Bit(14 - i);
    }

    // ------------------------------------------------------------------ mask penalties

    private static int Penalty(bool[,] dark, int size)
    {
        var total = 0;

        // Rule 1: runs of five or more alike, rows and columns.
        for (var axis = 0; axis < 2; axis++)
            for (var i = 0; i < size; i++)
            {
                var run = 1;
                for (var j = 1; j < size; j++)
                {
                    var same = axis == 0 ? dark[i, j] == dark[i, j - 1] : dark[j, i] == dark[j - 1, i];
                    if (same) run++;
                    else run = 1;
                    if (run == 5) total += 3;
                    else if (run > 5) total += 1;
                }
            }

        // Rule 2: 2x2 blocks of one colour.
        for (var r = 0; r + 1 < size; r++)
            for (var c = 0; c + 1 < size; c++)
                if (dark[r, c] == dark[r, c + 1] && dark[r, c] == dark[r + 1, c] && dark[r, c] == dark[r + 1, c + 1])
                    total += 3;

        // Rule 3: the finder-like 1011101 with four clear modules on one side.
        static bool Matches(Func<int, bool> at, int start, bool[] pattern)
        {
            for (var i = 0; i < pattern.Length; i++)
                if (at(start + i) != pattern[i]) return false;
            return true;
        }
        bool[] p1 = [true, false, true, true, true, false, true, false, false, false, false];
        bool[] p2 = [false, false, false, false, true, false, true, true, true, false, true];
        for (var i = 0; i < size; i++)
        {
            var row = i;
            var col = i;
            for (var j = 0; j + 11 <= size; j++)
            {
                if (Matches(k => dark[row, k], j, p1) || Matches(k => dark[row, k], j, p2)) total += 40;
                if (Matches(k => dark[k, col], j, p1) || Matches(k => dark[k, col], j, p2)) total += 40;
            }
        }

        // Rule 4: overall balance, in steps of five per cent from half dark.
        var darkCount = 0;
        for (var r = 0; r < size; r++)
            for (var c = 0; c < size; c++)
                if (dark[r, c]) darkCount++;
        var percent = darkCount * 100 / (size * size);
        var prev = percent / 5 * 5;
        var next = prev + 5;
        total += Math.Min(Math.Abs(prev - 50), Math.Abs(next - 50)) / 5 * 10;

        return total;
    }

    // ------------------------------------------------------------------ read-back, for the self-test

    /// <summary>
    /// Decodes a symbol this class made: reads the mask off the format bits, unmasks, walks the
    /// same zigzag, de-interleaves, refuses any block whose syndromes are not zero, and parses
    /// the byte segment back out. No error correction - a self-check, not a scanner.
    /// </summary>
    internal static string? ReadBack(Symbol symbol)
    {
        var size = symbol.Size;
        var version = symbol.Version;
        var dark = (bool[,])symbol.Dark.Clone();

        // Format bits from the copy around the top-left finder, undoing the fixed XOR. Level
        // must read back as M; anything else is a placement fault.
        var format = 0;
        var around = new (int R, int C)[]
        {
            (8, 0), (8, 1), (8, 2), (8, 3), (8, 4), (8, 5), (8, 7), (8, 8),
            (7, 8), (5, 8), (4, 8), (3, 8), (2, 8), (1, 8), (0, 8)
        };
        for (var i = 0; i < 15; i++)
            if (dark[around[i].R, around[i].C]) format |= 1 << (14 - i);
        format ^= 0b101010000010010;
        var level = (format >> 13) & 0b11;
        var mask = (format >> 10) & 0b111;
        if (level != 0b00) return null;

        // Rebuild the reserved map the way the encoder did, unmask, and collect the bits.
        var scratchDark = new bool[size, size];
        var reserved = new bool[size, size];
        PlaceFunctionPatterns(version, scratchDark, reserved);
        ApplyMask(dark, reserved, mask);

        var bits = new List<bool>();
        foreach (var (r, c) in DataOrder(size, reserved)) bits.Add(dark[r, c]);

        var total = TotalCodewords[version];
        var codewords = new byte[total];
        for (var i = 0; i < total * 8; i++)
            if (bits[i]) codewords[i / 8] |= (byte)(0x80 >> (i % 8));

        // De-interleave into blocks, then check every one by its syndromes.
        var (ec, g1Blocks, g1Data, g2Blocks, g2Data) = BlocksM[version];
        var blockCount = g1Blocks + g2Blocks;
        var lengths = Enumerable.Range(0, blockCount).Select(i => i < g1Blocks ? g1Data : g2Data).ToArray();
        var blocks = lengths.Select(l => new byte[l + ec]).ToArray();

        var pos = 0;
        for (var i = 0; i < lengths.Max(); i++)
            for (var b = 0; b < blockCount; b++)
                if (i < lengths[b]) blocks[b][i] = codewords[pos++];
        for (var i = 0; i < ec; i++)
            for (var b = 0; b < blockCount; b++)
                blocks[b][lengths[b] + i] = codewords[pos++];

        foreach (var block in blocks)
            if (!SyndromesZero(block, ec)) return null;

        var data = blocks.SelectMany((block, i) => block.Take(lengths[i])).ToArray();

        // Parse the one segment: byte mode, count, bytes.
        var reader = 0;
        int Read(int count)
        {
            var value = 0;
            for (var i = 0; i < count; i++, reader++)
                value = (value << 1) | ((data[reader / 8] >> (7 - reader % 8)) & 1);
            return value;
        }

        if (Read(4) != 0b0100) return null;
        var length = Read(version <= 9 ? 8 : 16);
        var payload = new byte[length];
        for (var i = 0; i < length; i++) payload[i] = (byte)Read(8);
        return Encoding.UTF8.GetString(payload);
    }
}

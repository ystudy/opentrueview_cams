using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// Just enough ISO base media file format to assemble boxes by hand.
///
/// Everything in MP4 is a box: a 4-byte big-endian length, a 4-character type, then a payload
/// that is usually more boxes. Building them with a helper rather than a library keeps the
/// NuGet list empty, which is the same licence-hygiene reason the ONVIF layer is hand-rolled.
/// </summary>
public static class Mp4Box
{
    /// <summary>A plain box: length, type, payload.</summary>
    public static byte[] Box(string type, params byte[][] parts)
    {
        var payload = Concat(parts);
        var result = new byte[8 + payload.Length];

        WriteU32(result, 0, (uint)result.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(result, 4);
        payload.CopyTo(result, 8);

        return result;
    }

    /// <summary>
    /// A FullBox: a box whose payload begins with a 1-byte version and 3-byte flags. Which
    /// boxes are full boxes is not guessable - it is per-box in the spec, and getting it wrong
    /// shifts every subsequent field by four bytes.
    /// </summary>
    public static byte[] FullBox(string type, byte version, uint flags, params byte[][] parts) =>
        Box(type, [version, (byte)(flags >> 16), (byte)(flags >> 8), (byte)flags], Concat(parts));

    public static byte[] U8(byte v) => [v];

    public static byte[] U16(ushort v) => [(byte)(v >> 8), (byte)v];

    public static byte[] U32(uint v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];

    public static byte[] U64(ulong v) =>
    [
        (byte)(v >> 56), (byte)(v >> 48), (byte)(v >> 40), (byte)(v >> 32),
        (byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v
    ];

    public static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    public static byte[] Zeros(int count) => new byte[count];

    /// <summary>The unity transform. Every video track carries one and nothing reads it.</summary>
    public static byte[] UnityMatrix() => Concat(
    [
        U32(0x00010000), U32(0), U32(0),
        U32(0), U32(0x00010000), U32(0),
        U32(0), U32(0), U32(0x40000000)
    ]);

    public static void WriteU32(byte[] buffer, int offset, uint value)
    {
        buffer[offset] = (byte)(value >> 24);
        buffer[offset + 1] = (byte)(value >> 16);
        buffer[offset + 2] = (byte)(value >> 8);
        buffer[offset + 3] = (byte)value;
    }

    public static byte[] Concat(IReadOnlyList<byte[]> parts)
    {
        var total = 0;
        foreach (var p in parts) total += p.Length;

        var result = new byte[total];
        var offset = 0;
        foreach (var p in parts)
        {
            p.CopyTo(result, offset);
            offset += p.Length;
        }

        return result;
    }
}

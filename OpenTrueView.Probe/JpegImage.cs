namespace OpenTrueView.Probe;

/// <summary>
/// Reads what a JPEG says about itself - today, its pixel dimensions.
///
/// <para><b>Why anything needs to ask.</b> The expanded view's "main stream" picture is the
/// camera's own JPEG snapshot, and on this fleet the snapshot path and the video path are
/// independent encoders that need not agree. Most cameras here ignore the profile on a snapshot
/// request and return their full main-stream picture whatever was asked - which is a documented
/// nuisance for the tile path and exactly what the expanded view wants. cam-17 is the opposite:
/// the one camera that honours the profile is also the one whose JPEG encoder tops out at
/// 1024x480, a quarter of the 4096x1944 it records - so its "main stream" still was a small
/// picture wearing a big label, and zooming it had nothing to magnify. Whether a snapshot is
/// really the resolution its label claims is answerable only by reading the picture itself,
/// which is what this does.</para>
/// </summary>
public static class JpegImage
{
    /// <summary>
    /// The width and height out of the frame header, or null for anything that is not a JPEG
    /// carrying one. Walks the marker segments to the start-of-frame; entropy-coded data is
    /// never touched, so this is a few dozen byte reads however large the picture.
    /// </summary>
    public static (int Width, int Height)? Dimensions(byte[]? jpeg)
    {
        if (jpeg is not { Length: > 3 } || jpeg[0] != 0xFF || jpeg[1] != 0xD8) return null;

        var i = 2;
        while (i + 3 < jpeg.Length)
        {
            if (jpeg[i] != 0xFF) return null;          // lost sync where a marker must be

            var marker = jpeg[i + 1];
            if (marker == 0xFF) { i++; continue; }     // fill byte before a marker

            // Standalone markers carry no length field: TEM, RSTn, SOI, EOI.
            if (marker == 0x01 || (marker >= 0xD0 && marker <= 0xD9)) { i += 2; continue; }

            var len = (jpeg[i + 2] << 8) | jpeg[i + 3];
            if (len < 2) return null;

            // Any start-of-frame variant carries the dimensions at the same offsets. C4, C8 and
            // CC sit in the same numeric range and are not frames (Huffman tables, JPG
            // extensions, arithmetic conditioning).
            if (marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC))
            {
                if (i + 9 >= jpeg.Length) return null;
                var h = (jpeg[i + 5] << 8) | jpeg[i + 6];
                var w = (jpeg[i + 7] << 8) | jpeg[i + 8];
                return w > 0 && h > 0 ? (w, h) : null;
            }

            // Start of scan with no frame header seen: not a picture whose size can be known.
            if (marker == 0xDA) return null;

            i += 2 + len;
        }

        return null;
    }

    /// <summary>
    /// Whether a snapshot at this width undersells a stream recorded at that width - far enough
    /// under that a frame pulled off the stream itself is worth an RTSP session. Half the linear
    /// resolution is a quarter of the pixels, which is the point where the label has stopped
    /// being true; a snapshot merely a little under (encoder rounding, a 3840 snapshot of a 4096
    /// stream) is left alone, because the session costs more than those pixels are worth.
    /// </summary>
    public static bool Undersells(int snapshotWidth, int recordWidth) =>
        snapshotWidth > 0 && recordWidth > 0 && snapshotWidth * 2 <= recordWidth;
}

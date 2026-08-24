using static OpenTrueView.Probe.Mp4Box;

namespace OpenTrueView.Probe;

/// <summary>
/// Writes fragmented MP4: an init segment (ftyp + moov), then a moof+mdat pair per fragment.
///
/// Fragmented rather than plain MP4 because a plain MP4 writes its index at close, so a power
/// cut leaves an unplayable file - which for a recorder is the one failure that matters. An
/// fMP4 stays playable up to the last complete fragment, and needs no transcode to serve to a
/// browser.
///
/// The codec only reaches this class in one place: the sample entry (avc1+avcC vs hvc1+hvcC).
/// Everything else here moves opaque bytes.
/// </summary>
public sealed class Fmp4Writer
{
    private const uint TrackId = 1;
    private const uint AudioTrackId = 2;

    private readonly Stream _output;
    private readonly bool _hevc;
    private readonly IReadOnlyList<byte[]> _parameterSets;
    private readonly uint _timescale;

    private uint _sequence;
    private ulong _baseDecodeTime;

    /// <summary>
    /// The audio track, when one was asked for. Null means a video-only file, byte for byte
    /// what this writer produced before audio existed - which is what every camera without an
    /// audio track, and every camera whose owner has not opted in, still gets.
    /// </summary>
    private readonly AudioTrack? _audio;

    private ulong _audioBaseDecodeTime;

    /// <summary>
    /// Places the first audio sample on the timeline, relative to the first video sample.
    ///
    /// <para>Both tracks start at zero unless told otherwise, so audio that begins a fraction of
    /// a second after the video - which it always does, because the pre-roll reaches back to a
    /// keyframe and the audio buffer holds whatever it holds - would be pulled forward to sit
    /// under the wrong pictures. On a ten-second pre-roll the error is however far apart the two
    /// buffers happen to start, and it is audible.</para>
    ///
    /// <para>tfdt is exactly the box for this: the audio track simply begins later. Nothing is
    /// invented, no silence is fabricated, and the file says truthfully that the sound starts
    /// when it starts.</para>
    /// </summary>
    public void StartAudioAt(TimeSpan afterVideoStart)
    {
        if (_audio is null || afterVideoStart <= TimeSpan.Zero) return;

        _audioBaseDecodeTime = (ulong)(afterVideoStart.TotalSeconds * _audio.Timescale);
    }

    /// <summary>What the audio track is, or null. Fixed for the life of the file.</summary>
    public sealed record AudioTrack(AudioKind Kind, uint Timescale, int Channels, byte[] Config)
    {
        /// <summary>Bits per sample. G.711 is 8; AAC declares 16 by convention.</summary>
        public ushort SampleSize => Kind == AudioKind.Aac ? (ushort)16 : (ushort)8;

        public string SampleEntryType => Kind switch
        {
            AudioKind.Pcma => "alaw",
            AudioKind.Pcmu => "ulaw",
            _ => "mp4a"
        };
    }

    public bool HasAudio => _audio is not null;

    public int Width { get; }
    public int Height { get; }
    public string Codec => _hevc ? "H265" : "H264";
    public int FragmentsWritten => (int)_sequence;

    public Fmp4Writer(
        Stream output, string codec, IReadOnlyList<byte[]> parameterSets,
        int width = 0, int height = 0, uint timescale = 90000, AudioTrack? audio = null)
    {
        _output = output;
        _audio = audio;
        _hevc = codec.Contains("265", StringComparison.OrdinalIgnoreCase)
             || codec.Equals("HEVC", StringComparison.OrdinalIgnoreCase);
        _parameterSets = parameterSets;
        _timescale = timescale;

        // Prefer the bitstream over anything a caller was told. ONVIF has already been caught
        // reporting an H.265 encoder as H.264 on this fleet, so its numbers are a hint at best.
        if (SpsReader.FindSps(parameterSets, _hevc) is { } sps
            && SpsReader.Read(sps, _hevc) is { IsUsable: true } info)
        {
            Width = info.Width;
            Height = info.Height;
        }
        else
        {
            Width = width;
            Height = height;
        }
    }

    /// <summary>
    /// Opens a file to write fragmented MP4 into, <b>shared for reading</b>.
    ///
    /// <para>Use this rather than <c>File.Create</c>, which opens with <c>FileShare.None</c> and
    /// throws away the main property this format was chosen for. fMP4 stays playable while it is
    /// being written; an exclusive lock means nothing on the machine can find that out. Measured
    /// during the first soak: FFmpeg, a file copy and the web viewer were all refused with
    /// "permission denied" on a clip that had been recording for six minutes, and on the
    /// continuous segment of every camera - which is always the most recent five minutes of
    /// footage the site has. So "show me what just happened", the request an NVR exists to
    /// answer, was the one request that could not be served.</para>
    ///
    /// <para>Readers see whole fragments and nothing else, because every fragment is flushed as
    /// it is written. A reader that arrives mid-fragment gets the file up to the last complete
    /// one, which is exactly the truncation case this format already survives.</para>
    /// </summary>
    public static FileStream CreateOutput(string path) =>
        new(path, FileMode.Create, FileAccess.Write, FileShare.Read);

    // ------------------------------------------------------------ init segment

    public void WriteInitSegment()
    {
        _output.Write(Ftyp());
        _output.Write(Moov());
        _output.Flush();
    }

    private static byte[] Ftyp() => Box("ftyp",
        Ascii("iso5"), U32(512),
        Ascii("iso5"), Ascii("iso6"), Ascii("mp41"));

    private byte[] Moov() => _audio is null
        ? Box("moov", Mvhd(), Trak(), Mvex())
        : Box("moov", Mvhd(), Trak(), AudioTrak(), Mvex());

    private byte[] Mvhd() => FullBox("mvhd", 0, 0,
        U32(0), U32(0),             // creation, modification
        U32(_timescale),
        U32(0),                     // duration - unknowable while still recording
        U32(0x00010000),            // rate 1.0
        U16(0x0100),                // volume 1.0
        U16(0), Zeros(8),
        UnityMatrix(),
        Zeros(24),

        // next_track_ID: one past the highest in the file, or a player that adds a track picks
        // an id already in use.
        U32(_audio is null ? TrackId + 1 : AudioTrackId + 1));

    private byte[] Trak() => Box("trak", Tkhd(), Mdia());

    private byte[] Tkhd() => FullBox("tkhd", 0, 0x000007,    // enabled | in movie | in preview
        U32(0), U32(0),
        U32(TrackId),
        U32(0),
        U32(0),                     // duration
        Zeros(8),
        U16(0), U16(0),             // layer, alternate_group
        U16(0), U16(0),             // volume (0 for video), reserved
        UnityMatrix(),
        U32((uint)Width << 16), U32((uint)Height << 16));

    private byte[] Mdia() => Box("mdia", Mdhd(), Hdlr(), Minf());

    private byte[] Mdhd() => FullBox("mdhd", 0, 0,
        U32(0), U32(0),
        U32(_timescale),
        U32(0),
        U16(0x55C4),                // 'und', packed 5 bits per letter
        U16(0));

    private static byte[] Hdlr() => FullBox("hdlr", 0, 0,
        U32(0), Ascii("vide"), Zeros(12), Ascii("OpenTrueView\0"));

    private byte[] Minf() => Box("minf",
        FullBox("vmhd", 0, 1, U16(0), U16(0), U16(0), U16(0)),
        Box("dinf", FullBox("dref", 0, 0, U32(1), FullBox("url ", 0, 1))),
        Stbl());

    /// <summary>
    /// The sample table is deliberately empty: in a fragmented file every sample is described
    /// by its fragment's trun, and duplicating that here is what makes a file unplayable when
    /// the two disagree.
    /// </summary>
    private byte[] Stbl() => Box("stbl",
        FullBox("stsd", 0, 0, U32(1), SampleEntry()),
        FullBox("stts", 0, 0, U32(0)),
        FullBox("stsc", 0, 0, U32(0)),
        FullBox("stsz", 0, 0, U32(0), U32(0)),
        FullBox("stco", 0, 0, U32(0)));

    // ------------------------------------------------------------ the audio track

    private byte[] AudioTrak() => Box("trak", AudioTkhd(), AudioMdia());

    /// <summary>
    /// Same shape as the video tkhd with three differences that matter: the track id, a volume
    /// of 1.0 rather than 0, and a width and height of zero. A sound track with a picture size
    /// makes some players lay out a blank video pane for it.
    /// </summary>
    private byte[] AudioTkhd() => FullBox("tkhd", 0, 0x000007,
        U32(0), U32(0),
        U32(AudioTrackId),
        U32(0),
        U32(0),                     // duration
        Zeros(8),
        U16(0), U16(1),             // layer, alternate_group 1 - the sound group
        U16(0x0100), U16(0),        // volume 1.0
        UnityMatrix(),
        U32(0), U32(0));            // no picture

    private byte[] AudioMdia() => Box("mdia",

        // The media timescale is the sampling rate, so durations are sample counts and nothing
        // has to be rescaled. It is emphatically not the video timescale: at 90000 an 8 kHz
        // track would play eleven times too fast, and the file would look entirely normal.
        FullBox("mdhd", 0, 0,
            U32(0), U32(0),
            U32(_audio!.Timescale),
            U32(0),
            U16(0x55C4),            // 'und'
            U16(0)),

        FullBox("hdlr", 0, 0, U32(0), Ascii("soun"), Zeros(12), Ascii("OpenTrueView\0")),

        Box("minf",
            FullBox("smhd", 0, 0, U16(0), U16(0)),   // balance centre
            Box("dinf", FullBox("dref", 0, 0, U32(1), FullBox("url ", 0, 1))),
            Box("stbl",
                FullBox("stsd", 0, 0, U32(1), AudioSampleEntry()),
                FullBox("stts", 0, 0, U32(0)),
                FullBox("stsc", 0, 0, U32(0)),
                FullBox("stsz", 0, 0, U32(0), U32(0)),
                FullBox("stco", 0, 0, U32(0)))));

    /// <summary>
    /// AudioSampleEntry. The 4CC is the format: <c>alaw</c> and <c>ulaw</c> carry G.711 with no
    /// further description, and <c>mp4a</c> needs an esds saying what is inside it.
    /// </summary>
    private byte[] AudioSampleEntry()
    {
        var body = Concat(
        [
            Zeros(6), U16(1),                       // reserved, data_reference_index
            U32(0), U32(0),                         // version/revision/vendor
            U16((ushort)Math.Clamp(_audio!.Channels, 1, 2)),
            U16(_audio.SampleSize),
            U16(0), U16(0),                         // pre_defined, reserved

            // 16.16 fixed point. A rate above 65535 cannot be expressed here, which is why the
            // mdhd timescale above is the one that actually governs playback speed.
            U32(Math.Min(_audio.Timescale, 65535) << 16)
        ]);

        return _audio.Kind == AudioKind.Aac
            ? Box("mp4a", body, Esds())
            : Box(_audio.SampleEntryType, body);
    }

    /// <summary>
    /// The ES descriptor, which is where AAC says what it is.
    ///
    /// <para>Three nested descriptors, each a tag byte, a length, and a payload - and the length
    /// is what catches people out: it is a variable-length integer, and while every AAC config
    /// on this fleet is short enough for one byte, writing it as a fixed byte would produce a
    /// file that is correct here and wrong on the first camera that sends a longer one.</para>
    ///
    /// <para>objectTypeIndication 0x40 is MPEG-4 audio and streamType 0x15 is AudioStream; both
    /// are constants rather than choices. The decoder-specific info is the AudioSpecificConfig
    /// the camera put in its fmtp, which carries the real sample rate and channel count.</para>
    /// </summary>
    private byte[] Esds()
    {
        var dsi = Descriptor(0x05, _audio!.Config);                 // DecoderSpecificInfo

        var dcd = Descriptor(0x04, Concat(
        [
            new byte[] { 0x40 },                                   // MPEG-4 audio
            new byte[] { 0x15 },                                   // AudioStream
            new byte[] { 0, 0, 0 },                                // buffer size, unknown
            U32(0), U32(0),                                        // max and average bitrate
            dsi
        ]));

        var sl = Descriptor(0x06, [0x02]);                         // SLConfig: MP4 framing

        var es = Descriptor(0x03, Concat(
        [
            U16((ushort)AudioTrackId),
            new byte[] { 0x00 },                                   // no flags
            dcd,
            sl
        ]));

        return FullBox("esds", 0, 0, es);
    }

    /// <summary>An MPEG-4 descriptor: tag, a variable-length size, then the payload.</summary>
    private static byte[] Descriptor(byte tag, byte[] payload)
    {
        var size = new List<byte>();
        var value = payload.Length;

        do
        {
            size.Insert(0, (byte)(value & 0x7F));
            value >>= 7;
        }
        while (value > 0);

        for (var i = 0; i < size.Count - 1; i++) size[i] |= 0x80;   // continuation bit

        return Concat([[tag], size.ToArray(), payload]);
    }

    /// <summary>
    /// mvex is what declares the file fragmented. Without it a player reads the empty sample
    /// table above, concludes the track has no samples, and shows nothing at all - the file
    /// opens perfectly and plays zero frames.
    /// </summary>
    private byte[] Mvex() => _audio is null
        ? Box("mvex", Trex(TrackId))
        : Box("mvex", Trex(TrackId), Trex(AudioTrackId));

    /// <summary>
    /// One per track, and <b>both are required</b>. A trex missing for a track that has trafs
    /// is the audio-track version of omitting mvex entirely: the file opens, the video plays,
    /// and the audio track is silently ignored by anything that reads the spec strictly.
    /// </summary>
    private static byte[] Trex(uint track) =>
        FullBox("trex", 0, 0,
            U32(track),
            U32(1),         // default_sample_description_index
            U32(0),         // default_sample_duration
            U32(0),         // default_sample_size
            U32(0));        // default_sample_flags

    private byte[] SampleEntry()
    {
        // VisualSampleEntry, identical for both codecs; only the type and the trailing
        // configuration box differ.
        var visual = Concat(
        [
            Zeros(6), U16(1),                       // reserved, data_reference_index
            U16(0), U16(0), Zeros(12),              // pre_defined, reserved, pre_defined
            U16((ushort)Width), U16((ushort)Height),
            U32(0x00480000), U32(0x00480000),       // 72 dpi horizontal and vertical
            U32(0),
            U16(1),                                 // frame_count
            CompressorName(),
            U16(0x0018),                            // depth: colour, no alpha
            U16(0xFFFF)                             // pre_defined = -1
        ]);

        return _hevc
            ? Box("hvc1", visual, HvcC())
            : Box("avc1", visual, AvcC());
    }

    /// <summary>A fixed 32-byte Pascal string. Not a C string, and not variable length.</summary>
    private static byte[] CompressorName()
    {
        var name = "OpenTrueView"u8;
        var field = new byte[32];
        field[0] = (byte)name.Length;
        name.CopyTo(field.AsSpan(1));
        return field;
    }

    private IEnumerable<byte[]> NalsOfType(params int[] types) =>
        _parameterSets.Where(n => n.Length > 2 && types.Contains(
            _hevc ? (n[0] >> 1) & 0x3F : n[0] & 0x1F));

    /// <summary>
    /// AVCDecoderConfigurationRecord. Profile, compatibility and level are lifted straight out
    /// of the SPS - bytes 1..3, immediately after its NAL header byte.
    /// </summary>
    private byte[] AvcC()
    {
        var spsList = NalsOfType(7).ToList();
        var ppsList = NalsOfType(8).ToList();

        if (spsList.Count == 0) throw new InvalidOperationException("No SPS available; cannot write avcC.");

        var sps = spsList[0];
        var parts = new List<byte[]>
        {
            U8(1),
            U8(sps[1]), U8(sps[2]), U8(sps[3]),
            U8(0xFF),                               // 6 bits reserved | lengthSizeMinusOne = 3
            U8((byte)(0xE0 | spsList.Count))        // 3 bits reserved | numOfSPS
        };

        foreach (var s in spsList) { parts.Add(U16((ushort)s.Length)); parts.Add(s); }

        parts.Add(U8((byte)ppsList.Count));
        foreach (var p in ppsList) { parts.Add(U16((ushort)p.Length)); parts.Add(p); }

        return Box("avcC", Concat(parts));
    }

    /// <summary>
    /// HEVCDecoderConfigurationRecord. Much wider than avcC, but the first 12 bytes of the SPS
    /// payload are profile_tier_level in exactly the order this record wants them, so they can
    /// be copied across verbatim rather than re-encoded field by field.
    /// </summary>
    private byte[] HvcC()
    {
        var vps = NalsOfType(32).ToList();
        var sps = NalsOfType(33).ToList();
        var pps = NalsOfType(34).ToList();

        if (sps.Count == 0) throw new InvalidOperationException("No SPS available; cannot write hvcC.");

        // Emulation prevention has to be undone first, and this cost real time to find. The SPS is
        // stored in the arrays below exactly as it arrived, escapes and all, which is correct -
        // but the fields copied out of it here are syntax, and profile_tier_level is mostly zero
        // bytes, so it is one of the likeliest places in the stream to carry an inserted 0x03.
        // Reading it raw shifts every field after the first pair of zeros: measured on this
        // fleet's H.265 cameras, the compatibility flags came out 60 00 00 03 instead of
        // 60 00 00 00 and general_level_idc landed on 0, which is not a level at all.
        //
        // It stayed invisible because decoders take the real parameter sets from the arrays and
        // largely ignore this record's copy - so every HEVC file written before this fix plays
        // correctly and is still, strictly, malformed.
        var body = BitReader.Unescape(sps[0], 2);   // past the 2-byte HEVC NAL header

        // body[0] holds vps_id / max_sub_layers_minus1 / temporal_id_nesting; profile_tier_level
        // is the twelve bytes after it.
        var ptl = new byte[12];
        if (body.Length > 1) Array.Copy(body, 1, ptl, 0, Math.Min(12, body.Length - 1));

        var subLayersMinus1 = (body[0] >> 1) & 0x07;
        var temporalIdNested = body[0] & 0x01;

        var parts = new List<byte[]>
        {
            U8(1),                                  // configurationVersion
            U8(ptl[0]),                             // profile_space | tier_flag | profile_idc
            new byte[] { ptl[1], ptl[2], ptl[3], ptl[4] },     // profile_compatibility_flags
            new byte[] { ptl[5], ptl[6], ptl[7], ptl[8], ptl[9], ptl[10] },  // constraint flags
            U8(ptl[11]),                            // general_level_idc
            U16(0xF000),                            // reserved | min_spatial_segmentation_idc
            U8(0xFC),                               // reserved | parallelismType = 0
            U8(0xFC | 1),                           // reserved | chromaFormat 4:2:0
            U8(0xF8),                               // reserved | bitDepthLumaMinus8 = 0
            U8(0xF8),                               // reserved | bitDepthChromaMinus8 = 0
            U16(0),                                 // avgFrameRate: 0 = unspecified
            U8((byte)((0 << 6) | ((subLayersMinus1 + 1) << 3) | (temporalIdNested << 2) | 3))
        };

        var arrays = new List<(int Type, List<byte[]> Nals)>
        {
            (32, vps), (33, sps), (34, pps)
        }.Where(a => a.Nals.Count > 0).ToList();

        parts.Add(U8((byte)arrays.Count));

        foreach (var (type, nals) in arrays)
        {
            parts.Add(U8((byte)(0x80 | type)));     // array_completeness | reserved | NAL type
            parts.Add(U16((ushort)nals.Count));
            foreach (var n in nals) { parts.Add(U16((ushort)n.Length)); parts.Add(n); }
        }

        return Box("hvcC", Concat(parts));
    }

    // --------------------------------------------------------------- fragments

    /// <summary>
    /// Writes one moof+mdat. Sample durations come from the RTP timestamps rather than arrival
    /// times: arrival jitter would otherwise be baked into the file as real timing.
    /// </summary>
    /// <param name="nextRtpTimestamp">
    /// The timestamp of the frame that will follow this fragment, when the caller already holds
    /// it. Only the last sample needs it; every other duration is measured against its own
    /// successor inside the fragment.
    ///
    /// Recording to disk never has it - the next frame has not arrived when a fragment closes -
    /// and guessing one frame per fragment costs nothing there. The live path does have it,
    /// because it holds a frame back deliberately, and it needs the exact value: a fragment of a
    /// <i>single</i> frame has no previous interval to reuse either, so without this it falls
    /// back to a flat 25 fps and a 4 fps camera's timeline advances six times too fast for the
    /// player to keep up with.
    /// </param>
    /// <param name="audio">
    /// Audio access units to interleave into this fragment, in order. Ignored when the writer
    /// has no audio track - a caller that hands audio to a video-only file has made a mistake
    /// somewhere earlier, and silently writing it into a track that does not exist would hide it.
    /// </param>
    public void WriteFragment(IReadOnlyList<EncodedFrame> frames, uint? nextRtpTimestamp = null,
                              IReadOnlyList<AudioFrame>? audio = null)
    {
        if (frames.Count == 0) return;

        var samples = new List<VideoSample>(frames.Count);

        for (var i = 0; i < frames.Count; i++)
        {
            var duration = i + 1 < frames.Count
                ? Delta(frames[i].RtpTimestamp, frames[i + 1].RtpTimestamp)
                : nextRtpTimestamp is { } next ? Delta(frames[i].RtpTimestamp, next) : 0;

            // A frame the depacketiser assembled carries its NAL lengths and is written straight
            // from its own bytes, start codes rewritten in flight; anything else is converted
            // here, by the scan. See VideoSample.
            samples.Add(new VideoSample(duration, frames[i],
                Rewritable(frames[i]) ? null : AnnexBToLengthPrefixed(frames[i].Data)));
        }

        // The final sample has no successor to measure against; reuse the previous interval,
        // which is right to within one frame and keeps the fragment duration honest.
        if (samples.Count > 1 && samples[^1].Duration == 0)
            samples[^1] = samples[^1] with { Duration = samples[^2].Duration };
        else if (samples.Count == 1 && samples[0].Duration == 0)
            samples[0] = samples[0] with { Duration = _timescale / 25 };

        // Audio samples, when there is a track for them. Duration is the sample count the
        // depacketiser reported rather than a timestamp difference: at 8 kHz a G.711 packet is
        // exactly 320 samples and saying so is better than deriving it and inheriting the
        // camera's jitter on a track where a few samples of drift accumulates audibly.
        var audioSamples = new List<(uint Duration, byte[] Data, bool Key)>();

        if (_audio is not null && audio is { Count: > 0 })
            foreach (var au in audio)
                audioSamples.Add(((uint)au.Samples, au.Data, true));   // every audio sample is a sync sample

        _sequence++;

        long videoLength = 0;
        foreach (var s in samples) videoLength += s.Size;

        long audioLength = 0;
        foreach (var s in audioSamples) audioLength += s.Data.Length;

        // The moof describes durations, sizes and flags, never the bytes themselves.
        var videoMeta = samples.Select(s => (s.Duration, s.Size, s.Frame.IsKeyframe)).ToList();
        var audioMeta = audioSamples.Select(a => (a.Duration, a.Data.Length, a.Key)).ToList();

        // trun's data_offset is measured from the first byte of the moof, so the moof has to be
        // built once to learn its own size before the offset can be filled in. Building it
        // twice is simpler and less fragile than patching bytes after the fact.
        //
        // With two tracks there are two offsets into one mdat, and the second is the first plus
        // however many bytes of video went in front of it. Getting that wrong does not fail: the
        // audio track reads video bytes as audio and plays as noise, which is the single most
        // likely way this whole feature goes wrong quietly.
        var provisional = Moof(videoMeta, 0, audioMeta, 0);
        var header = provisional.Length + 8;

        var moof = Moof(videoMeta, header, audioMeta, header + (int)videoLength);

        _output.Write(moof);

        // The mdat is streamed, not assembled: its size is knowable from the sample sizes, so
        // the samples go straight to the output behind an 8-byte header. This used to
        // concatenate every sample into one buffer and then copy that again into a box - a
        // multi-MB allocation per GOP per camera, straight onto the large-object heap, for
        // bytes that were about to be written out and dropped.
        _output.Write(U32((uint)(8 + videoLength + audioLength)));
        _output.Write(Ascii("mdat"));

        foreach (var s in samples) s.WriteTo(_output);
        foreach (var s in audioSamples) _output.Write(s.Data);
        _output.Flush();

        foreach (var s in samples) _baseDecodeTime += s.Duration;
        foreach (var s in audioSamples) _audioBaseDecodeTime += s.Duration;
    }

    /// <summary>
    /// One video sample of the fragment being written. <c>Converted</c> is null for the ordinary
    /// case - a frame the depacketiser assembled, whose NAL lengths make the length-prefixed form
    /// writable straight from the frame's own bytes - and holds the scanned conversion otherwise.
    /// </summary>
    private readonly record struct VideoSample(uint Duration, EncodedFrame Frame, byte[]? Converted)
    {
        /// <summary>
        /// Identical either way: a four-byte start code becomes a four-byte length prefix, so a
        /// rewritable frame's MP4 size is its Annex-B size, byte for byte.
        /// </summary>
        public int Size => Converted?.Length ?? Frame.Data.Length;

        public void WriteTo(Stream output)
        {
            if (Converted is { } scanned)
            {
                output.Write(scanned);
                return;
            }

            // Each start code goes out as the length of the NAL it precedes, and the NAL bytes
            // go out of the frame's own buffer. Nothing is copied and the frame is never
            // mutated - the same array is still sitting in the pre-roll buffer as Annex-B.
            var data = Frame.Data;
            var at = 0;
            Span<byte> prefix = stackalloc byte[4];

            foreach (var length in Frame.NalLengths!)
            {
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(prefix, (uint)length);
                output.Write(prefix);
                output.Write(data, at + 4, length);
                at += 4 + length;
            }
        }
    }

    /// <summary>
    /// Whether a frame can skip the scan: it must carry the depacketiser's NAL lengths and they
    /// must account for every byte of the data, or it was built somewhere else - a test, a
    /// future caller - and takes the scanning path, which handles any legal Annex-B.
    /// </summary>
    private static bool Rewritable(EncodedFrame frame)
    {
        if (frame.NalLengths is not { Length: > 0 } lengths) return false;

        long total = 0;
        foreach (var length in lengths) total += 4 + length;
        return total == frame.Data.Length;
    }

    private static uint Delta(uint from, uint to)
    {
        // RTP timestamps are 32-bit and wrap. Unsigned subtraction handles the wrap correctly;
        // the guard is for reordering, which should not happen over TCP but costs nothing.
        var d = unchecked(to - from);
        return d > uint.MaxValue / 2 ? 0 : d;
    }

    private byte[] Moof(List<(uint Duration, int Size, bool Key)> samples, int dataOffset,
                        List<(uint Duration, int Size, bool Key)>? audioSamples = null,
                        int audioOffset = 0)
    {
        var video = Box("traf",
            FullBox("tfhd", 0, 0x020000, U32(TrackId)),         // default-base-is-moof
            FullBox("tfdt", 1, 0, U64(_baseDecodeTime)),
            Trun(samples, dataOffset));

        // A fragment with no audio in it gets no audio traf at all, rather than an empty one.
        // An empty traf is legal and some players treat a zero-sample run as a gap in the track.
        if (audioSamples is not { Count: > 0 })
            return Box("moof", FullBox("mfhd", 0, 0, U32(_sequence)), video);

        var sound = Box("traf",
            FullBox("tfhd", 0, 0x020000, U32(AudioTrackId)),
            FullBox("tfdt", 1, 0, U64(_audioBaseDecodeTime)),
            Trun(audioSamples, audioOffset));

        return Box("moof", FullBox("mfhd", 0, 0, U32(_sequence)), video, sound);
    }

    private static byte[] Trun(List<(uint Duration, int Size, bool Key)> samples, int dataOffset)
    {
        // data-offset | sample-duration | sample-size | sample-flags
        const uint flags = 0x000001 | 0x000100 | 0x000200 | 0x000400;

        var parts = new List<byte[]>
        {
            U32((uint)samples.Count),
            U32((uint)dataOffset)
        };

        foreach (var s in samples)
        {
            parts.Add(U32(s.Duration));
            parts.Add(U32((uint)s.Size));

            // sample_depends_on = 2 means "this is an I-frame"; 1 means it references others.
            // The non-sync bit is what a player seeks by, so a wrong value here shows up as
            // seeking that lands on a smear of blocks.
            parts.Add(U32(s.Key ? 0x02000000u : 0x01010000u));
        }

        return FullBox("trun", 0, flags, Concat(parts));
    }

    /// <summary>
    /// MP4 stores NALs length-prefixed, not with Annex-B start codes. The depacketiser emits
    /// Annex-B because that is what the pre-roll buffer and any future ONNX tier want, so the
    /// conversion happens here, at the one point that needs the other form.
    /// </summary>
    public static byte[] AnnexBToLengthPrefixed(byte[] annexB)
    {
        var output = new MemoryStream(annexB.Length + 16);
        var i = 0;

        while (i < annexB.Length)
        {
            var start = NextStartCode(annexB, i, out var codeLength);
            if (start < 0) break;

            var nalStart = start + codeLength;
            var next = NextStartCode(annexB, nalStart, out _);
            var nalEnd = next < 0 ? annexB.Length : next;
            var length = nalEnd - nalStart;

            if (length > 0)
            {
                output.Write(U32((uint)length));
                output.Write(annexB, nalStart, length);
            }

            i = nalEnd;
        }

        return output.ToArray();
    }

    private static int NextStartCode(byte[] data, int from, out int codeLength)
    {
        for (var i = from; i + 2 < data.Length; i++)
        {
            if (data[i] != 0 || data[i + 1] != 0) continue;

            if (data[i + 2] == 1) { codeLength = 3; return i; }
            if (i + 3 < data.Length && data[i + 2] == 0 && data[i + 3] == 1) { codeLength = 4; return i; }
        }

        codeLength = 0;
        return -1;
    }
}

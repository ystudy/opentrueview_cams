using System.Net.Sockets;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;

namespace OpenTrueView.Probe;

public sealed class RtspException(string message) : Exception(message);

/// <summary>One RTP packet as it arrived, already stripped of its interleaving frame.</summary>
public readonly record struct RtpPacket(
    int Channel, byte[] Payload, bool Marker, uint Timestamp, ushort Sequence, uint Ssrc = 0);

public sealed record RtspResponse(int Status, string Reason, Dictionary<string, string> Headers, string Body)
{
    public string? Header(string name) => Headers.GetValueOrDefault(name);
}

/// <summary>
/// A minimal RTSP 1.0 client that streams over <b>interleaved TCP</b> rather than UDP.
///
/// TCP is the deliberate choice: it needs no inbound RTP/RTCP port pairs punched through the
/// VLAN boundary, and it cannot silently drop packets the way UDP does on a loaded switch -
/// a recorder that loses packets produces clips that look fine until someone actually needs
/// them. The cost is head-of-line blocking, which does not matter when writing to disk.
/// </summary>
public sealed class RtspClient(Uri url, string? user, string? pass, bool keepalive = true) : IDisposable
{
    private TcpClient? _tcp;
    private NetworkStream? _stream;
    private int _cseq;
    private string? _session;
    private string? _contentBase;

    // Digest state, remembered once the camera has challenged us.
    private string? _realm, _nonce, _qop, _opaque;
    private bool _useBasic;
    private int _nonceCount;

    // Keepalive state. Once PLAY has started the socket is carrying media, so a keepalive
    // must be written without waiting for its reply - the reply arrives interleaved and is
    // drained by the packet reader instead.
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly bool _keepaliveEnabled = keepalive;
    private volatile bool _streaming;
    private TimeSpan _sessionTimeout = TimeSpan.FromSeconds(60);
    private CancellationTokenSource? _keepaliveCts;
    private Task? _keepaliveLoop;
    private string[] _publicMethods = [];
    /// <summary>
    /// The locked-on synchronisation source, <b>per interleaved channel</b>.
    ///
    /// <para>One source per connection was right while a session carried one track. Recording
    /// audio means video on channel 0 and audio on channel 2, which are two entirely legitimate
    /// SSRCs on one socket - so a single lock would drop every packet of whichever track arrived
    /// second, and which one that was would depend on timing. The anti-replay property is kept
    /// exactly as it was, one source per track rather than one per connection.</para>
    /// </summary>
    private readonly Dictionary<int, uint> _sources = [];

    /// <summary>Interleaved channels this client actually asked for, in SETUP order.</summary>
    private readonly HashSet<int> _channels = [];

    /// <summary>Session timeout the camera asked for, from the SETUP response.</summary>
    public TimeSpan SessionTimeout => _sessionTimeout;

    /// <summary>Which verb is being used to hold the session open.</summary>
    public string KeepaliveMethod { get; private set; } = "OPTIONS";

    public int KeepalivesSent { get; private set; }

    /// <summary>Which interleaved channel each SETUP media section ended up on.</summary>
    public Dictionary<SdpMedia, int> Interleaved { get; } = [];

    /// <summary>
    /// Packets discarded because they belonged to a different synchronisation source than the
    /// one this session locked onto. Non-zero means the camera is multiplexing other sessions'
    /// streams onto this connection - see ReadPacketsAsync. Worth surfacing rather than hiding,
    /// because it is a sign that sessions are being left behind somewhere.
    /// </summary>
    public int ForeignPackets { get; private set; }
    public Uri Url { get; } = url;
    public string? SessionId => _session;

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        _tcp = new TcpClient { NoDelay = true };
        await _tcp.ConnectAsync(Url.Host, Url.Port <= 0 ? 554 : Url.Port, ct);
        _stream = _tcp.GetStream();

        // OPTIONS up front is how an RTSP session normally opens, and its Public header is
        // what tells us which verb to hold the session open with later.
        try
        {
            var resp = await SendAsync("OPTIONS", Url.ToString(), null, ct);
            _publicMethods = (resp.Header("Public") ?? "")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        }
        catch (RtspException)
        {
            // Not fatal: some firmware refuses OPTIONS before SETUP. We just fall back to the
            // default keepalive verb.
        }

        // GET_PARAMETER is the better choice where it exists: it is the verb RFC 2326 intends
        // for this, and .17 does not even list OPTIONS in its own Public header.
        KeepaliveMethod = _publicMethods.Any(m => m.Equals("GET_PARAMETER", StringComparison.OrdinalIgnoreCase))
            ? "GET_PARAMETER"
            : "OPTIONS";
    }

    // ---------------------------------------------------------------- requests

    public Task<RtspResponse> OptionsAsync(CancellationToken ct = default) =>
        SendAsync("OPTIONS", Url.ToString(), null, ct);

    /// <param name="backchannel">
    /// Ask the camera to include its <b>audio backchannel</b> - the track a client pushes voice
    /// up to the camera's speaker - by sending ONVIF's Require header.
    ///
    /// <para>It is a <c>Require:</c> rather than a hint, and that is the point: RFC 2326 obliges a
    /// server that does not understand a Require option to answer <b>551 Option not supported</b>
    /// rather than ignoring it. So a camera with no backchannel says so in a status code instead
    /// of quietly returning its ordinary SDP and leaving a caller to conclude from an absence -
    /// which is the difference between "this camera has no speaker" and "we asked wrongly", and
    /// this fleet has already taught the cost of not being able to tell those apart.</para>
    /// </param>
    public async Task<List<SdpMedia>> DescribeAsync(CancellationToken ct = default, bool backchannel = false)
    {
        var headers = new Dictionary<string, string> { ["Accept"] = "application/sdp" };

        if (backchannel) headers["Require"] = "www.onvif.org/ver20/backchannel";

        var resp = await SendAsync("DESCRIBE", Url.ToString(), headers, ct);

        if (resp.Status != 200) throw new RtspException($"DESCRIBE failed: {resp.Status} {resp.Reason}");

        _contentBase = resp.Header("Content-Base") ?? resp.Header("Content-Location");
        return Sdp.Parse(resp.Body);
    }

    /// <summary>The SDP as it arrived, for looking at when the parsed form is surprising.</summary>
    public async Task<string> DescribeBodyAsync(CancellationToken ct = default, bool backchannel = false)
    {
        var headers = new Dictionary<string, string> { ["Accept"] = "application/sdp" };

        if (backchannel) headers["Require"] = "www.onvif.org/ver20/backchannel";

        var resp = await SendAsync("DESCRIBE", Url.ToString(), headers, ct);

        if (resp.Status != 200) throw new RtspException($"DESCRIBE failed: {resp.Status} {resp.Reason}");

        _contentBase = resp.Header("Content-Base") ?? resp.Header("Content-Location");
        return resp.Body;
    }

    /// <summary>
    /// SETUP over interleaved TCP. Channels are 0 (RTP) and 1 (RTCP); we only read 0, but the
    /// pair must still be requested or some firmware rejects the transport outright.
    /// </summary>
    /// <param name="channel">
    /// Which interleaved channel pair to ask for: 0-1 for the first track, 2-3 for the second.
    /// The camera is asked for a specific pair rather than left to choose, because the reply
    /// header is optional on some firmware and a client that guessed would be reading the wrong
    /// track's bytes into the wrong depacketiser.
    /// </param>
    public async Task SetupAsync(SdpMedia media, CancellationToken ct = default, int channel = 0)
    {
        var target = ResolveControl(media.Control);

        var resp = await SendAsync("SETUP", target,
            new Dictionary<string, string>
            {
                ["Transport"] = $"RTP/AVP/TCP;unicast;interleaved={channel}-{channel + 1}"
            }, ct);

        if (resp.Status != 200) throw new RtspException($"SETUP failed: {resp.Status} {resp.Reason}");

        // What the camera actually granted, when it says. Asking for 2-3 and being given 4-5 is
        // legal, and reading the requested pair would then be reading nothing at all.
        var granted = channel;

        if (resp.Header("Transport") is { } transport)
        {
            foreach (var part in transport.Split(';', StringSplitOptions.TrimEntries))
            {
                if (!part.StartsWith("interleaved=", StringComparison.OrdinalIgnoreCase)) continue;
                var lo = part["interleaved=".Length..].Split('-')[0];
                if (int.TryParse(lo, out var got)) granted = got;
            }
        }

        _channels.Add(granted);
        Interleaved[media] = granted;

        // "Session: 12345678;timeout=60" - the id before the semicolon is mandatory, the
        // timeout is how long the camera will hold the session with no traffic from us. Miss
        // it and the stream simply stops, typically a minute in, long after any short test.
        var session = resp.Header("Session") ?? throw new RtspException("SETUP returned no Session header.");
        _session = session.Split(';')[0].Trim();

        foreach (var part in session.Split(';').Skip(1))
        {
            var p = part.Trim();
            if (!p.StartsWith("timeout=", StringComparison.OrdinalIgnoreCase)) continue;
            if (int.TryParse(p["timeout=".Length..], out var secs) && secs > 0)
                _sessionTimeout = TimeSpan.FromSeconds(secs);
        }
    }

    public async Task PlayAsync(CancellationToken ct = default)
    {
        var resp = await SendAsync("PLAY", _contentBase ?? Url.ToString(),
            new Dictionary<string, string> { ["Range"] = "npt=0.000-" }, ct);

        if (resp.Status != 200) throw new RtspException($"PLAY failed: {resp.Status} {resp.Reason}");

        // From here the socket carries media, so every later request is write-only.
        _streaming = true;

        if (!_keepaliveEnabled) return;

        _keepaliveCts = new CancellationTokenSource();
        _keepaliveLoop = KeepaliveLoopAsync(_keepaliveCts.Token);
    }

    /// <summary>
    /// Re-arms the session well before it expires. Half the advertised timeout leaves room for
    /// one keepalive to be lost without the session dying, which matters because we never see
    /// an acknowledgement - the reply is drained by the packet reader, not read here.
    /// </summary>
    private async Task KeepaliveLoopAsync(CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(5, _sessionTimeout.TotalSeconds / 2));

        try
        {
            while (!ct.IsCancellationRequested)
            {
                await Task.Delay(interval, ct);
                await SendKeepaliveAsync(ct);
            }
        }
        catch (OperationCanceledException) { /* teardown */ }
        catch (Exception) { /* the stream is failing anyway; the reader will surface it */ }
    }

    private async Task SendKeepaliveAsync(CancellationToken ct)
    {
        var target = _contentBase ?? Url.ToString();
        await WriteRequestAsync(KeepaliveMethod, target, null, ct);
        KeepalivesSent++;
    }

    public async Task TeardownAsync(CancellationToken ct = default)
    {
        if (_keepaliveCts is not null)
        {
            await _keepaliveCts.CancelAsync();
            if (_keepaliveLoop is not null)
                try { await _keepaliveLoop; } catch { /* already cancelled */ }
        }

        if (_session is null || _stream is null) return;

        try
        {
            // Write-only: after streaming there may still be unread media in the socket, so
            // trying to read a reply here would parse whatever happens to be next.
            if (_streaming) await WriteRequestAsync("TEARDOWN", _contentBase ?? Url.ToString(), null, ct);
            else await SendAsync("TEARDOWN", _contentBase ?? Url.ToString(), null, ct);
        }
        catch { /* the socket is about to close anyway */ }
    }


    /// <summary>
    /// Reads interleaved RTP off the same socket the control messages used. Framing is
    /// a dollar sign, a 1-byte channel, a 2-byte big-endian length, then that many bytes.
    /// </summary>
    public async IAsyncEnumerable<RtpPacket> ReadPacketsAsync([EnumeratorCancellation] CancellationToken ct = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Not connected.");

        // Reused across packets, because this loop runs per RTP packet for every camera at once.
        // It used to await four single-byte reads - each allocating its own byte[1] - and then
        // allocate the whole payload before any of the drop tests ran, so RTCP, unrequested
        // channels and foreign-SSRC packets all paid a full allocation to be discarded. cam-32
        // pushed 15.7 million foreign packets down one healthy twelve-hour session; at its
        // packet sizes that was on the order of 40 GB allocated purely to be dropped. The
        // interleaved length field is 16 bits, so the scratch never exceeds 64 KB. Batching the
        // fixed 3-byte header after '$' is safe where batching RTSP header parsing is not:
        // its length is known, so nothing can be over-read.
        var header = new byte[3];
        var scratch = new byte[2048];

        while (!ct.IsCancellationRequested)
        {
            await ReadExactlyAsync(stream, header.AsMemory(0, 1), ct);

            if (header[0] != 0x24)
            {
                // An RTSP message (a keepalive reply, or an announcement) has arrived mid
                // stream. Consume all of it, so the next marker lands on a real frame
                // boundary rather than somewhere inside a header.
                await DrainMessageAsync(stream, header[0], ct);
                continue;
            }

            await ReadExactlyAsync(stream, header, ct);
            var channel = (int)header[0];
            var length = (header[1] << 8) | header[2];

            if (scratch.Length < length) scratch = new byte[Math.Max(length, scratch.Length * 2)];
            await ReadExactlyAsync(stream, scratch.AsMemory(0, length), ct);

            // Odd channels are RTCP for the track on the even channel below them, and we read
            // none of them. A channel we never asked for is not ours at all.
            if (length < 12 || (channel & 1) == 1 || !_channels.Contains(channel)) continue;

            if (RtpHeader(scratch, length) is not { } h) continue;

            // RFC 3550: an RTP session carries one synchronisation source, and every packet of
            // one stream shares its SSRC and its timestamp base. Lock onto the first source seen
            // and drop anything else.
            //
            // This is not theoretical tidiness. **Reolink sends every RTP stream it still has
            // registered down the newest interleaved connection**, so after a few reconnects a
            // single session delivers two, three or five interleaved copies of the same video,
            // each with its own random timestamp base. Fed into one depacketiser they assemble
            // into frames whose timestamps leap by hours between neighbours - which is exactly
            // what a recorder bakes into a file as real timing. Measured on `.25` and `.32`:
            // three SSRCs, identical frame sizes, three unrelated clocks.
            //
            // The failure is quiet and it is worst where it matters most: every reconnect is a
            // transient the supervisor is designed to absorb, so the camera most likely to be
            // corrupted is the one that has been dropping and recovering all night.
            if (!_sources.TryGetValue(channel, out var locked))
                _sources[channel] = locked = h.Ssrc;

            if (h.Ssrc != locked) { ForeignPackets++; continue; }

            // The one copy, made only for packets that are being kept.
            yield return new RtpPacket(
                channel, scratch[h.PayloadOffset..length], h.Marker, h.Timestamp, h.Sequence, h.Ssrc);
        }
    }

    /// <summary>
    /// RTP header: V/P/X/CC, M/PT, sequence, timestamp, SSRC, then any CSRCs and an optional
    /// extension. Both are rare from cameras, but skipping them is four lines and *not*
    /// skipping them corrupts every payload on the cameras that do send them.
    ///
    /// Header only, never the payload: the caller checks the SSRC against the locked source
    /// first, because on a flooded session most of what arrives is packets about to be dropped
    /// and a payload copy per drop is the cost this loop exists not to pay.
    /// </summary>
    private static (bool Marker, ushort Sequence, uint Timestamp, uint Ssrc, int PayloadOffset)? RtpHeader(
        byte[] buf, int length)
    {
        var csrcCount = buf[0] & 0x0F;
        var hasExtension = (buf[0] & 0x10) != 0;
        var marker = (buf[1] & 0x80) != 0;

        var sequence = (ushort)((buf[2] << 8) | buf[3]);
        var timestamp = (uint)((buf[4] << 24) | (buf[5] << 16) | (buf[6] << 8) | buf[7]);
        var ssrc = (uint)((buf[8] << 24) | (buf[9] << 16) | (buf[10] << 8) | buf[11]);

        var offset = 12 + csrcCount * 4;
        if (offset > length) return null;

        if (hasExtension)
        {
            if (offset + 4 > length) return null;
            var words = (buf[offset + 2] << 8) | buf[offset + 3];
            offset += 4 + words * 4;
            if (offset > length) return null;
        }

        return (marker, sequence, timestamp, ssrc, offset);
    }

    // ---------------------------------------------------------------- plumbing

    private string ResolveControl(string? control)
    {
        if (string.IsNullOrEmpty(control) || control == "*") return _contentBase ?? Url.ToString();
        if (control.StartsWith("rtsp://", StringComparison.OrdinalIgnoreCase)) return control;

        var b = _contentBase ?? Url.ToString();
        return b.EndsWith('/') ? b + control : b + "/" + control;
    }

    private async Task<RtspResponse> SendAsync(
        string method, string target, Dictionary<string, string>? headers, CancellationToken ct)
    {
        var resp = await SendOnceAsync(method, target, headers, ct);

        // A 401 on the first attempt is the norm, not a failure: the camera is telling us
        // which scheme it wants. Repeat the request with credentials attached.
        if (resp.Status == 401 && user is not null)
        {
            ReadChallenge(resp);
            resp = await SendOnceAsync(method, target, headers, ct);
        }

        return resp;
    }

    private async Task<RtspResponse> SendOnceAsync(
        string method, string target, Dictionary<string, string>? headers, CancellationToken ct)
    {
        var stream = _stream ?? throw new InvalidOperationException("Not connected.");

        await WriteRequestAsync(method, target, headers, ct);

        // Media can arrive *before* the reply, which is the mirror image of the case the packet
        // reader already handles. Reolink starts pushing interleaved RTP for a session it still
        // believes in as soon as the connection opens, so a DESCRIBE or PLAY reply arrives behind
        // a wall of binary. Reading it as a status line yields "PLAY failed: 0" followed by a
        // screenful of rubbish - a camera that is working perfectly, reported as broken.
        var first = await SkipInterleavedAsync(stream, ct);

        var head = await ReadHeaderBlockAsync(stream, first, ct);
        return await FinishResponseAsync(stream, head, ct);
    }

    /// <summary>
    /// Consumes any interleaved media frames sitting in front of an RTSP reply and returns the
    /// first byte that is not one. The packets are discarded: they belong to a session that is
    /// not ours, and until PLAY returns there is nothing that could decode them anyway.
    /// </summary>
    private static async Task<byte> SkipInterleavedAsync(NetworkStream stream, CancellationToken ct)
    {
        while (true)
        {
            var b = await ReadByteAsync(stream, ct);
            if (b != 0x24) return b;

            await ReadByteAsync(stream, ct);                    // channel
            var hi = await ReadByteAsync(stream, ct);
            var lo = await ReadByteAsync(stream, ct);

            var discard = new byte[(hi << 8) | lo];
            await ReadExactlyAsync(stream, discard, ct);
        }
    }

    /// <summary>
    /// Writes a request and returns without waiting for a reply.
    ///
    /// The lock matters: the keepalive loop runs on its own task while the caller may still be
    /// issuing requests, and two half-written request lines interleaved on the socket would
    /// desynchronise the session permanently. Reading concurrently is fine - TCP is full
    /// duplex - so only writes are serialised.
    /// </summary>
    private async Task WriteRequestAsync(
        string method, string target, Dictionary<string, string>? headers, CancellationToken ct)
    {
        var stream = _stream ?? throw new InvalidOperationException("Not connected.");

        await _writeLock.WaitAsync(ct);
        try
        {
            var sb = new StringBuilder();
            sb.Append($"{method} {target} RTSP/1.0\r\n");
            sb.Append($"CSeq: {Interlocked.Increment(ref _cseq)}\r\n");
            sb.Append("User-Agent: OpenTrueView\r\n");

            if (_session is not null) sb.Append($"Session: {_session}\r\n");
            if (Authorization(method, target) is { } auth) sb.Append($"Authorization: {auth}\r\n");
            if (headers is not null)
                foreach (var (k, v) in headers) sb.Append($"{k}: {v}\r\n");

            sb.Append("\r\n");

            var bytes = Encoding.ASCII.GetBytes(sb.ToString());
            await stream.WriteAsync(bytes, ct);
            await stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }


    /// <summary>
    /// Sends one RTP packet <b>to</b> the camera on an interleaved channel - the talkback
    /// direction, and the first time anything in this project has written media rather than read
    /// it.
    ///
    /// <para>Framing is the same four bytes the reader already understands: <c>$</c>, the channel,
    /// and a 16-bit length. It goes through the same write lock as every request, for the reason
    /// the keepalive already needed one - two half-written frames interleaved on this socket would
    /// desynchronise the session permanently, and now there is a second writer running at fifty
    /// packets a second alongside it.</para>
    ///
    /// <para>The channel is the one the camera GRANTED at SETUP, never the one we asked for.
    /// Asking for 4-5 and being given 6-7 is legal, and writing to the requested pair would be
    /// talking into a channel nothing is listening on - silently, since nothing answers.</para>
    /// </summary>
    public async Task SendInterleavedAsync(int channel, ReadOnlyMemory<byte> packet, CancellationToken ct = default)
    {
        var stream = _stream ?? throw new InvalidOperationException("Not connected.");

        if (packet.Length > ushort.MaxValue)
            throw new RtspException($"An interleaved frame cannot exceed {ushort.MaxValue} bytes.");

        await _writeLock.WaitAsync(ct);
        try
        {
            var header = new byte[4];
            header[0] = 0x24;                                  // '$'
            header[1] = (byte)channel;
            header[2] = (byte)(packet.Length >> 8);
            header[3] = (byte)packet.Length;

            await stream.WriteAsync(header, ct);
            await stream.WriteAsync(packet, ct);
            await stream.FlushAsync(ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private void ReadChallenge(RtspResponse resp)
    {
        var header = resp.Header("WWW-Authenticate");
        if (header is null) return;

        if (header.StartsWith("Basic", StringComparison.OrdinalIgnoreCase))
        {
            _useBasic = true;
            return;
        }

        _useBasic = false;
        _realm = Token(header, "realm");
        _nonce = Token(header, "nonce");
        _qop = Token(header, "qop");
        _opaque = Token(header, "opaque");
        _nonceCount = 0;

        static string? Token(string s, string key)
        {
            var needle = key + "=\"";
            var i = s.IndexOf(needle, StringComparison.OrdinalIgnoreCase);
            if (i < 0) return null;
            i += needle.Length;
            var j = s.IndexOf('"', i);
            return j < 0 ? null : s[i..j];
        }
    }

    /// <summary>
    /// RFC 2617 digest: response = MD5( HA1 : nonce : HA2 ), with HA1 = MD5(user:realm:pass)
    /// and HA2 = MD5(method:uri). When the camera offers qop the middle term grows to
    /// nonce:nc:cnonce:qop. MD5 is not a security choice here - it is what the spec and every
    /// camera on this network implement.
    /// </summary>
    private string? Authorization(string method, string uri)
    {
        if (user is null) return null;
        var password = pass ?? "";

        if (_useBasic)
            return "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes($"{user}:{password}"));

        if (_realm is null || _nonce is null) return null;

        var ha1 = Md5($"{user}:{_realm}:{password}");
        var ha2 = Md5($"{method}:{uri}");

        var sb = new StringBuilder();
        sb.Append($"Digest username=\"{user}\", realm=\"{_realm}\", nonce=\"{_nonce}\", uri=\"{uri}\"");

        string response;
        if (!string.IsNullOrEmpty(_qop))
        {
            var nc = (++_nonceCount).ToString("x8");
            var cnonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
            var qop = _qop.Split(',')[0].Trim();

            response = Md5($"{ha1}:{_nonce}:{nc}:{cnonce}:{qop}:{ha2}");
            sb.Append($", qop={qop}, nc={nc}, cnonce=\"{cnonce}\"");
        }
        else
        {
            response = Md5($"{ha1}:{_nonce}:{ha2}");
        }

        sb.Append($", response=\"{response}\"");
        if (_opaque is not null) sb.Append($", opaque=\"{_opaque}\"");

        return sb.ToString();
    }

    private static string Md5(string s) =>
        Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    private static async Task DrainMessageAsync(NetworkStream stream, byte first, CancellationToken ct)
    {
        var head = await ReadHeaderBlockAsync(stream, first, ct);
        await FinishResponseAsync(stream, head, ct);
    }

    /// <summary>
    /// Reads to the blank line one byte at a time. A buffered reader would be faster and
    /// would also over-read into the binary RTP that follows, which is unrecoverable.
    /// </summary>
    private static async Task<string> ReadHeaderBlockAsync(NetworkStream stream, byte? firstByte, CancellationToken ct)
    {
        var sb = new StringBuilder();
        if (firstByte is { } f) sb.Append((char)f);

        var matched = 0;
        while (matched < 4)
        {
            var c = (char)await ReadByteAsync(stream, ct);
            sb.Append(c);
            matched = c switch
            {
                '\r' when matched is 0 or 2 => matched + 1,
                '\n' when matched is 1 or 3 => matched + 1,
                _ => 0
            };
        }

        return sb.ToString();
    }

    private static async Task<RtspResponse> FinishResponseAsync(NetworkStream stream, string head, CancellationToken ct)
    {
        var lines = head.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        var status = 0;
        var reason = "";

        if (lines.Length > 0)
        {
            var parts = lines[0].Split(' ', 3);
            if (parts.Length >= 2) int.TryParse(parts[1], out status);
            if (parts.Length >= 3) reason = parts[2];
        }

        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in lines.Skip(1))
        {
            var colon = line.IndexOf(':');
            if (colon > 0) headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
        }

        var body = "";
        if (headers.TryGetValue("Content-Length", out var lenText)
            && int.TryParse(lenText, out var len) && len > 0)
        {
            var buf = new byte[len];
            await ReadExactlyAsync(stream, buf, ct);
            body = Encoding.UTF8.GetString(buf);
        }

        return new RtspResponse(status, reason, headers, body);
    }

    private static async Task<byte> ReadByteAsync(NetworkStream stream, CancellationToken ct)
    {
        var one = new byte[1];
        await ReadExactlyAsync(stream, one, ct);
        return one[0];
    }

    private static async Task ReadExactlyAsync(NetworkStream stream, Memory<byte> buffer, CancellationToken ct)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var n = await stream.ReadAsync(buffer[read..], ct);
            if (n == 0) throw new RtspException("Connection closed by camera.");
            read += n;
        }
    }

    public void Dispose()
    {
        _keepaliveCts?.Cancel();
        _keepaliveCts?.Dispose();
        _writeLock.Dispose();
        _stream?.Dispose();
        _tcp?.Dispose();
    }
}

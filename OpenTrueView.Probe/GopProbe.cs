namespace OpenTrueView.Probe;

public sealed record GopMeasurement(int Frames, int Keyframes, double Fps, double AverageGop, double MaxGop)
{
    public bool IsUsable => Keyframes >= 2;
}

/// <summary>
/// Measures a stream's real keyframe spacing by watching it.
///
/// This exists because ONVIF's answer turned out not to be good enough. On 2026-08-19,
/// after <c>config tune</c> wrote a new keyframe interval to all fourteen cameras, two of them
/// reported the new value back over ONVIF while their encoders carried on emitting the old
/// one - `.45` said 1.0s and was still sending 4.0s, and `.27` said 1.0s and settled near
/// 1.3s. Both would have been recorded as successes by a readback check alone.
///
/// So the same rule that already governs codec selection governs this: ONVIF is a statement of
/// intent, the bitstream is ground truth. The number that matters for pre-roll accuracy is what
/// arrives on the wire, and the only way to know it is to look.
/// </summary>
public static class GopProbe
{
    public static async Task<GopMeasurement> MeasureAsync(
        Uri rtspUrl, string user, string pass, TimeSpan duration, CancellationToken ct = default)
    {
        using var client = new RtspClient(rtspUrl, user, pass);
        await client.ConnectAsync(ct);

        var video = (await client.DescribeAsync(ct)).FirstOrDefault(m => m.IsVideo)
            ?? throw new RtspException("No video media in the SDP.");

        DepacketiserBase depack = video.Codec?.ToUpperInvariant() switch
        {
            "H264" => new H264Depacketiser(),
            "H265" or "HEVC" => new H265Depacketiser(),
            var other => throw new RtspException($"Unsupported codec '{other}'.")
        };
        depack.SeedParameterSets(video.ParameterSets);

        await client.SetupAsync(video, ct);
        await client.PlayAsync(ct);

        var frames = 0;
        var keyframes = 0;
        DateTimeOffset? first = null;
        DateTimeOffset? lastKey = null;
        var gaps = new List<double>();

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(duration);

        try
        {
            await foreach (var packet in client.ReadPacketsAsync(deadline.Token))
            {
                if (depack.Push(packet.Payload, packet.Marker, packet.Timestamp, DateTimeOffset.UtcNow)
                    is not { } frame) continue;

                frames++;
                first ??= frame.Utc;

                if (!frame.IsKeyframe) continue;

                keyframes++;

                // The first gap after PLAY is not a real GOP: cameras emit an IDR on PLAY and
                // then resume their own schedule, which shows up as a very short first interval.
                // Including it drags the average down and would make a camera that ignored the
                // change look like it had taken it.
                if (lastKey is { } prev)
                {
                    var gap = (frame.Utc - prev).TotalSeconds;
                    if (gaps.Count > 0 || gap > 0.25) gaps.Add(gap);
                }

                lastKey = frame.Utc;
            }
        }
        catch (OperationCanceledException) { /* the deadline */ }
        finally
        {
            await client.TeardownAsync(CancellationToken.None);
        }

        var elapsed = first is { } f && frames > 1 ? (DateTimeOffset.UtcNow - f).TotalSeconds : duration.TotalSeconds;

        return new GopMeasurement(
            frames, keyframes,
            frames / Math.Max(elapsed, 0.001),
            gaps.Count > 0 ? gaps.Average() : 0,
            gaps.Count > 0 ? gaps.Max() : 0);
    }
}

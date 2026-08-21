namespace CamWatch.Probe;

/// <summary>
/// Where in the picture the change is, as opposed to how much of it there was.
///
/// <para>This is the instrument the zone is aimed with, and it exists because the zone is
/// useless without it. Every number this project had about pixel detection was a single score
/// per frame, so every remedy anybody reached for was a threshold - and on two cameras here no
/// threshold can work, because the thing triggering them outscores a person. The information
/// that says so was in the differencer all along and was being thrown away one frame at a
/// time.</para>
///
/// <para>Collection is opt-in. The recorder walks these same pixels fourteen times over for
/// every frame it sees, and it has no use for a heatmap.</para>
/// </summary>
public sealed class MotionMap(PixelMotionOptions options, int keepFrames = 1200)
{
    private readonly int[] _heat = new int[options.PixelCount];
    private readonly List<byte[]> _frames = [];

    public int FramesSeen { get; private set; }
    public long ChangedPixels { get; private set; }

    /// <summary>Whether frames were dropped from the replay buffer, so the report can say so.</summary>
    public bool Truncated { get; private set; }

    /// <summary>
    /// Accumulates one analysed frame. The caller's buffer is reused by the decoder, so it is
    /// copied here rather than referenced.
    /// </summary>
    public void Add(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != options.PixelCount) return;

        FramesSeen++;

        if (_frames.Count < keepFrames) _frames.Add(frame.ToArray());
        else Truncated = true;

        if (_frames.Count < 2) return;

        var previous = _frames[^2];
        if (_frames.Count > keepFrames) return;

        for (var i = 0; i < frame.Length; i++)
        {
            var d = frame[i] - previous[i];
            if (d < 0) d = -d;
            if (d <= options.PixelThreshold) continue;

            _heat[i]++;
            ChangedPixels++;
        }
    }

    /// <summary>
    /// The heat folded onto a coarse grid, each cell carrying its share of all the change.
    /// Coarse because the answer is "that corner", and a 160x90 dump is not an answer anybody
    /// can act on.
    /// </summary>
    public double[,] Grid(int columns = 16, int rows = 9)
    {
        var grid = new double[rows, columns];
        if (ChangedPixels == 0) return grid;

        for (var y = 0; y < options.Height; y++)
            for (var x = 0; x < options.Width; x++)
                grid[y * rows / options.Height, x * columns / options.Width] += _heat[y * options.Width + x];

        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
                grid[r, c] /= ChangedPixels;

        return grid;
    }

    /// <summary>
    /// The rectangle worth ignoring, or null when the change is spread too evenly for a zone to
    /// be the right tool.
    ///
    /// Deliberately conservative about offering one. A zone is a promise to stop looking
    /// somewhere, and suggesting one for a camera whose change is genuinely all over the
    /// picture would be advising somebody to blind it a bit at a time.
    /// </summary>
    public MotionRegion? Suggest(int columns = 16, int rows = 9)
    {
        var grid = Grid(columns, rows);
        if (ChangedPixels == 0) return null;

        // "Hot" means several times what this cell would carry if the change were spread
        // evenly. Three is not a tuned constant - it is far enough above uniform that a
        // genuinely diffuse scene never reaches it.
        var uniform = 1.0 / (columns * rows);
        var hot = new bool[rows, columns];
        var hottest = (r: -1, c: -1, v: 0.0);

        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
            {
                if (grid[r, c] >= uniform * 3) hot[r, c] = true;
                if (grid[r, c] > hottest.v) hottest = (r, c, grid[r, c]);
            }

        if (hottest.r < 0 || !hot[hottest.r, hottest.c]) return null;

        // The connected run of hot cells around the hottest one, so a single rectangle does not
        // get stretched across two unrelated corners.
        var seen = new bool[rows, columns];
        var queue = new Queue<(int r, int c)>();
        queue.Enqueue((hottest.r, hottest.c));
        seen[hottest.r, hottest.c] = true;

        int r0 = rows, r1 = -1, c0 = columns, c1 = -1;
        var share = 0.0;

        while (queue.Count > 0)
        {
            var (r, c) = queue.Dequeue();
            share += grid[r, c];
            r0 = Math.Min(r0, r); r1 = Math.Max(r1, r);
            c0 = Math.Min(c0, c); c1 = Math.Max(c1, c);

            foreach (var (dr, dc) in new[] { (-1, 0), (1, 0), (0, -1), (0, 1) })
            {
                int nr = r + dr, nc = c + dc;
                if (nr < 0 || nr >= rows || nc < 0 || nc >= columns) continue;
                if (seen[nr, nc] || !hot[nr, nc]) continue;
                seen[nr, nc] = true;
                queue.Enqueue((nr, nc));
            }
        }

        // Not worth a zone if the hot patch is not carrying much of the change, or if it is so
        // large that ignoring it is close to switching the camera off.
        var area = (double)(r1 - r0 + 1) * (c1 - c0 + 1) / (rows * columns);
        if (share < 0.35 || area > 0.6) return null;

        return new MotionRegion(
            (double)c0 / columns,
            (double)r0 / rows,
            (double)(c1 - c0 + 1) / columns,
            (double)(r1 - r0 + 1) / rows);
    }

    /// <summary>What share of all the change falls inside a region.</summary>
    public double ShareIn(MotionRegion region)
    {
        if (ChangedPixels == 0) return 0;

        var mask = Mask.Build([region], options.Width, options.Height);
        long inside = 0;

        for (var i = 0; i < _heat.Length; i++)
            if (!mask.Watch(i)) inside += _heat[i];

        return (double)inside / ChangedPixels;
    }

    /// <summary>
    /// Re-scores the frames actually seen, through the real <see cref="FrameDifferencer"/>, with
    /// and without a zone.
    ///
    /// Through the real differencer rather than by subtracting the heat, because the question is
    /// what the recorder would have done - and the recorder holds one-signed changes for a
    /// frame, suppresses whole-frame lighting and warms up first. A tally that skipped all that
    /// would be an estimate of a different program.
    /// </summary>
    public Replay Score(IReadOnlyList<MotionRegion>? ignore)
    {
        var differ = new FrameDifferencer(options with { IgnoreRegions = ignore ?? [] });

        int motion = 0, bursts = 0, analysed = 0;
        var scores = new List<double>();
        var wasMotion = false;

        foreach (var frame in _frames)
        {
            var result = differ.Push(frame);
            analysed++;
            scores.Add(result.Score);

            if (result.IsMotion)
            {
                motion++;
                if (!wasMotion) bursts++;
            }

            wasMotion = result.IsMotion;
        }

        scores.Sort();
        var median = scores.Count == 0 ? 0 : scores[scores.Count / 2];

        return new Replay(analysed, motion, bursts, median, scores.Count == 0 ? 0 : scores[^1]);
    }
}

public sealed record Replay(int Frames, int MotionFrames, int Bursts, double Median, double Max)
{
    public double MotionShare => Frames == 0 ? 0 : (double)MotionFrames / Frames;
}

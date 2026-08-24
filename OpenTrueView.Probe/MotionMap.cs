namespace OpenTrueView.Probe;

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

    /// <summary>
    /// Per coarse cell, how many frames it changed in at all - as opposed to how many pixels it
    /// contributed. See <see cref="Persistence"/>, which is the number that tells a tree from a
    /// car and which this class was wrong without.
    /// </summary>
    private readonly int[,] _cellFrames = new int[SuggestRows, SuggestColumns];

    private const int SuggestColumns = 16, SuggestRows = 9;

    public int FramesSeen { get; private set; }
    public long ChangedPixels { get; private set; }

    /// <summary>Whether frames were dropped from the replay buffer, so the report can say so.</summary>
    public bool Truncated { get; private set; }

    /// <summary>
    /// The last frame seen, so the diff stays frame-to-frame after the replay buffer stops
    /// growing. Diffing against <c>_frames[^2]</c> looked equivalent and was not: once the
    /// buffer filled, that entry froze, and every later frame was scored against a snapshot
    /// from the moment it filled - so anything that had changed since (a car that parked,
    /// shadows that moved) read as changing in ~100% of frames, cleared the persistence bar,
    /// and could steer <see cref="Suggest"/> at exactly the region it exists to protect.
    /// </summary>
    private byte[]? _previous;

    /// <summary>
    /// Two alternating copies for frames past the replay buffer, so a long sample does not
    /// allocate per frame. Two, because the diff reads <see cref="_previous"/> before the
    /// incoming frame is copied - one buffer would overwrite the frame it is compared against.
    /// </summary>
    private readonly byte[]?[] _scratch = new byte[]?[2];
    private int _flip;

    private readonly bool[,] _touched = new bool[SuggestRows, SuggestColumns];

    /// <summary>
    /// Accumulates one analysed frame. The caller's buffer is reused by the decoder, so it is
    /// copied here rather than referenced.
    /// </summary>
    public void Add(ReadOnlySpan<byte> frame)
    {
        if (frame.Length != options.PixelCount) return;

        FramesSeen++;

        if (_previous is { } previous)
        {
            Array.Clear(_touched);

            for (var i = 0; i < frame.Length; i++)
            {
                var d = frame[i] - previous[i];
                if (d < 0) d = -d;
                if (d <= options.PixelThreshold) continue;

                _heat[i]++;
                ChangedPixels++;

                int y = i / options.Width, x = i % options.Width;
                _touched[y * SuggestRows / options.Height, x * SuggestColumns / options.Width] = true;
            }

            for (var r = 0; r < SuggestRows; r++)
                for (var c = 0; c < SuggestColumns; c++)
                    if (_touched[r, c]) _cellFrames[r, c]++;
        }

        if (_frames.Count < keepFrames)
        {
            var copy = frame.ToArray();
            _frames.Add(copy);
            _previous = copy;
        }
        else
        {
            Truncated = true;

            var scratch = _scratch[_flip] ??= new byte[options.PixelCount];
            _flip ^= 1;

            frame.CopyTo(scratch);
            _previous = scratch;
        }
    }

    /// <summary>
    /// Per cell, the fraction of frames in which anything in it changed - and the number that
    /// separates a thing worth ignoring from a thing worth recording.
    ///
    /// <para><b>Share of change alone points at the wrong place, and it did.</b> Asked to map
    /// cam-25 in the afternoon, when the sun had moved and put the palm in deep shade, the
    /// heaviest concentration of changed pixels was the car park itself - a vehicle crossing it
    /// moves a great many pixels for a few seconds - and the suggestion that came back was a
    /// rectangle over the parking bays. Following it would have masked the one part of that
    /// scene the camera exists to watch, and nothing afterwards would have looked wrong.</para>
    ///
    /// <para>Persistence tells them apart because the two behave completely differently in time.
    /// A palm moves in a quarter of every frame it appears in, all day. A car crosses the view in
    /// three seconds and is gone: many pixels, almost no frames. So a region is only worth
    /// offering if it is changing <i>most of the time</i>, which is the definition of something
    /// that is not an event.</para>
    /// </summary>
    public double[,] Persistence(int columns = SuggestColumns, int rows = SuggestRows)
    {
        var grid = new double[rows, columns];
        var frames = Math.Max(1, FramesSeen - 1);

        for (var r = 0; r < rows && r < SuggestRows; r++)
            for (var c = 0; c < columns && c < SuggestColumns; c++)
                grid[r, c] = (double)_cellFrames[r, c] / frames;

        return grid;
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
    /// How much of the time a cell must be changing before it can be part of a suggested region.
    ///
    /// A fifth of all frames. Measured on this fleet: cam-25's palm reaches 20-26% of frames in
    /// its hottest cells over a windy sample, while a vehicle crossing a car park occupies a cell
    /// for a few frames out of hundreds. The gap between the two is wide enough that the exact
    /// value is not the interesting part - what matters is that there is a bar at all.
    /// </summary>
    private const double PersistentEnough = 0.20;

    /// <summary>
    /// The rectangle worth ignoring, or null when nothing in the sample qualifies.
    ///
    /// Deliberately conservative about offering one, on two counts: the change has to be
    /// concentrated rather than spread across the picture, and it has to be happening
    /// <i>most of the time</i> rather than in bursts. A zone is a promise to stop looking
    /// somewhere, and the cost of suggesting a bad one is a camera that quietly stops seeing
    /// part of its scene.
    /// </summary>
    public MotionRegion? Suggest(int columns = SuggestColumns, int rows = SuggestRows)
    {
        var grid = Grid(columns, rows);
        var persist = Persistence(columns, rows);
        if (ChangedPixels == 0) return null;

        // Hot *and* persistent. Share of change says where the pixels were; persistence says
        // whether it is a thing or an event, and without it this method points at whatever
        // happened to be moving during the sample - see Persistence for the afternoon it did.
        var uniform = 1.0 / (columns * rows);
        var hot = new bool[rows, columns];
        var hottest = (r: -1, c: -1, v: 0.0);

        for (var r = 0; r < rows; r++)
            for (var c = 0; c < columns; c++)
            {
                if (grid[r, c] < uniform * 3 || persist[r, c] < PersistentEnough) continue;

                hot[r, c] = true;
                if (grid[r, c] > hottest.v) hottest = (r, c, grid[r, c]);
            }

        if (hottest.r < 0) return null;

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

    /// <summary>
    /// The highest persistence of any cell inside a region - how much of the time the busiest
    /// part of it was changing. The maximum rather than the mean, because a rectangle around a
    /// tree necessarily includes sky at its corners, and averaging in the still parts would
    /// understate what is actually going on inside it.
    /// </summary>
    public double PersistenceIn(MotionRegion region)
    {
        var persist = Persistence();
        var best = 0.0;

        for (var r = 0; r < SuggestRows; r++)
            for (var c = 0; c < SuggestColumns; c++)
            {
                var cx = (c + 0.5) / SuggestColumns;
                var cy = (r + 0.5) / SuggestRows;

                if (cx >= region.X && cx < region.Right && cy >= region.Y && cy < region.Bottom)
                    best = Math.Max(best, persist[r, c]);
            }

        return best;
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

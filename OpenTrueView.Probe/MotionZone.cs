using System.Globalization;
using System.Text.Json.Serialization;

namespace OpenTrueView.Probe;

/// <summary>
/// One rectangle of the picture, as fractions of the frame rather than pixels.
///
/// Fractions because the analysis grid is a tuning parameter, not a constant:
/// <see cref="PixelMotionOptions.Width"/> and <see cref="PixelMotionOptions.Height"/> are 160x90
/// today, and a zone stored in those units would quietly mean somewhere else the day either
/// changes. It is also the form a drawing UI produces naturally, and the form that survives a
/// camera being swapped for one of a different resolution - which on this fleet is a when
/// rather than an if.
/// </summary>
/// <param name="X">Left edge, 0 at the left of the picture.</param>
/// <param name="Y">Top edge, 0 at the top.</param>
/// <param name="Width">Fraction of the picture's width.</param>
/// <param name="Height">Fraction of its height.</param>
public sealed record MotionRegion(double X, double Y, double Width, double Height)
{
    // Derived, so not stored. Without this the config file grows a 'right', 'bottom' and
    // 'area' beside every rectangle - noise in a file people read and hand-edit, and three
    // more numbers that would be wrong the moment somebody changed x or width by hand.
    [JsonIgnore] public double Right => X + Width;
    [JsonIgnore] public double Bottom => Y + Height;

    /// <summary>Fraction of the whole picture this rectangle covers, before any overlap.</summary>
    [JsonIgnore] public double Area => Math.Max(0, Width) * Math.Max(0, Height);

    /// <summary>
    /// Accepts "x,y,w,h" in fractions. Deliberately strict about the count and the numbers: a
    /// half-understood region is a region that ignores the wrong part of the picture, and the
    /// whole difficulty with this feature is that nobody ever sees what a detector is not
    /// looking at.
    /// </summary>
    public static bool TryParse(string? text, out MotionRegion region, out string problem)
    {
        region = new MotionRegion(0, 0, 0, 0);
        problem = "";

        var parts = (text ?? "").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 4)
        {
            problem = $"'{text}' is not a region - it wants four numbers, x,y,width,height as " +
                      "fractions of the picture (for example 0.65,0.6,0.35,0.4)";
            return false;
        }

        var v = new double[4];
        for (var i = 0; i < 4; i++)
            if (!double.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out v[i]))
            {
                problem = $"'{parts[i]}' is not a number";
                return false;
            }

        var candidate = new MotionRegion(v[0], v[1], v[2], v[3]);

        if (candidate.Width <= 0 || candidate.Height <= 0)
        {
            problem = $"'{text}' has no area - width and height must both be above zero";
            return false;
        }

        // Clamped rather than refused: a rectangle dragged off the edge of a picture is an
        // ordinary thing to do and means "to the edge", not "invalid".
        candidate = candidate.Tidied();


        if (candidate.Width <= 0 || candidate.Height <= 0)
        {
            problem = $"'{text}' is entirely outside the picture";
            return false;
        }

        region = candidate;
        return true;
    }

    public MotionRegion Clamped()
    {
        var x = Math.Clamp(X, 0, 1);
        var y = Math.Clamp(Y, 0, 1);
        return new MotionRegion(x, y, Math.Clamp(Right, 0, 1) - x, Math.Clamp(Bottom, 0, 1) - y);
    }

    /// <summary>
    /// Rounded to the precision the picture can actually resolve, because otherwise subtracting
    /// two clamped fractions writes 0.31299999999999994 into a config file people read. Three
    /// decimals is a third of a pixel on a 160-wide analysis grid and finer than any hand or
    /// mouse will ever place an edge.
    /// </summary>
    public MotionRegion Tidied()
    {
        var r = Clamped();
        return new MotionRegion(
            Math.Round(r.X, 3), Math.Round(r.Y, 3),
            Math.Round(r.Width, 3), Math.Round(r.Height, 3));
    }

    /// <summary>Round-trips through <see cref="TryParse"/>, and is what the CLI accepts.</summary>
    public string Format() =>
        string.Create(CultureInfo.InvariantCulture, $"{X:0.###},{Y:0.###},{Width:0.###},{Height:0.###}");

    /// <summary>
    /// Where this is, in words, because a reader of the config should not have to picture four
    /// decimals. "the bottom-right corner" is what somebody wrote it down to mean.
    /// </summary>
    public string Describe()
    {
        var midX = X + Width / 2;
        var midY = Y + Height / 2;

        var across = Width > 0.8 ? "full width" : midX < 0.34 ? "left" : midX > 0.66 ? "right" : "middle";
        var down = Height > 0.8 ? "full height" : midY < 0.34 ? "top" : midY > 0.66 ? "bottom" : "middle";

        var where = (across, down) switch
        {
            ("full width", "full height") => "the whole picture",
            ("full width", var d) => $"a band across the {d}",
            (var a, "full height") => $"a strip down the {a}",
            (var a, var d) => $"the {d}-{a}"
        };

        return $"{where}, {Area:P0} of the frame";
    }
}

/// <summary>
/// The parts of a camera's picture that pixel detection is told to leave alone, rasterised onto
/// the analysis grid so the differencer can apply them per pixel.
///
/// <para><b>Why ignore rather than watch.</b> The same feature could have been "only look here",
/// which is the more natural thing to say out loud. It is the wrong default direction. An empty
/// or mistyped watch-here list means the camera watches <i>nothing</i>, silently - and a camera
/// recording nothing is the quietest failure this system has, the one it took a twelve-hour soak
/// and a purpose-built audit to catch four cameras doing. An empty or mistyped ignore list means
/// the camera watches everything, which is what it did before anybody touched it. Every real
/// case on this fleet is "ignore that bit" in any event: a palm on cam-25, a public road on
/// cam-20, a lamp on cam-23.</para>
///
/// <para><b>Two denominators, on purpose.</b> A masked pixel is removed from the numerator, but
/// which total it is measured against depends on the question. See
/// <see cref="WatchedPixels"/> and <see cref="TotalPixels"/>.</para>
/// </summary>
public sealed class Mask
{
    /// <summary>True where the detector should look. Only allocated when something is masked.</summary>
    private readonly bool[] _watch;

    public int Width { get; }
    public int Height { get; }

    /// <summary>
    /// Pixels being looked at, and the denominator for "did everything I can see change at
    /// once" - the whole-frame lighting ceiling.
    ///
    /// It has to be this one, and getting it wrong breaks dusk suppression without a word.
    /// Mask 40% of a picture and a lighting event that changes every remaining pixel scores
    /// 60% of the <i>frame</i>, which is under the 70% ceiling, so the IR cut filter switching
    /// would sail through as motion on exactly the cameras somebody had just tuned.
    /// </summary>
    public int WatchedPixels { get; }

    /// <summary>
    /// Every pixel, ignored or not, and the denominator for "how big was the thing that moved" -
    /// the trigger threshold and the floor for the lighting test.
    ///
    /// It has to be this one for the opposite reason: a person is 0.33% of the picture because
    /// of where they are standing, not because of how much of the picture anybody is watching.
    /// Measuring the trigger against the watched area instead would make every threshold
    /// silently stricter the moment a zone was added, so adding a zone would change the
    /// camera's behaviour in the part of the scene it was supposed to leave alone.
    /// </summary>
    public int TotalPixels => Width * Height;

    public double WatchedFraction => TotalPixels == 0 ? 0 : (double)WatchedPixels / TotalPixels;

    /// <summary>Whether anything is masked at all. A no-op mask lets the hot loop skip the test.</summary>
    public bool Any { get; }

    public bool Watch(int index) => !Any || _watch[index];

    private Mask(bool[] watch, int width, int height, bool any)
    {
        _watch = watch;
        Width = width;
        Height = height;
        Any = any;
        WatchedPixels = any ? watch.Count(w => w) : width * height;
    }

    public static Mask None(int width, int height) => new([], width, height, false);

    /// <summary>
    /// Rasterises the ignore list onto the analysis grid.
    ///
    /// A pixel is ignored when its <b>centre</b> falls inside a rectangle - the ordinary
    /// rasterisation rule, chosen because it is unbiased and predictable rather than because it
    /// rounds in the safe direction. Rounding "safely" here would mean ignoring only pixels a
    /// rectangle fully covers, which makes a small region round away to nothing and hands back
    /// a zone that quietly does less than it says.
    /// </summary>
    public static Mask Build(IReadOnlyList<MotionRegion>? ignore, int width, int height)
    {
        if (ignore is null || ignore.Count == 0 || width <= 0 || height <= 0)
            return None(width, height);

        var watch = new bool[width * height];
        Array.Fill(watch, true);
        var touched = false;

        foreach (var r in ignore.Select(r => r.Clamped()))
        {
            if (r.Width <= 0 || r.Height <= 0) continue;

            for (var y = 0; y < height; y++)
            {
                var cy = (y + 0.5) / height;
                if (cy < r.Y || cy >= r.Bottom) continue;

                for (var x = 0; x < width; x++)
                {
                    var cx = (x + 0.5) / width;
                    if (cx < r.X || cx >= r.Right) continue;

                    watch[y * width + x] = false;
                    touched = true;
                }
            }
        }

        return touched ? new Mask(watch, width, height, true) : None(width, height);
    }

    /// <summary>
    /// Parses a whole zone: regions separated by ';'. Reports what it could not understand
    /// rather than throwing, because one bad rectangle in a config file must not stop a camera
    /// recording - and must not be dropped in silence either.
    /// </summary>
    public static List<MotionRegion> Parse(string? text, List<string> problems)
    {
        var regions = new List<MotionRegion>();
        if (string.IsNullOrWhiteSpace(text)) return regions;

        foreach (var piece in text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            if (MotionRegion.TryParse(piece, out var r, out var problem)) regions.Add(r);
            else problems.Add(problem);
        }

        return regions;
    }

    public static string Format(IEnumerable<MotionRegion> regions) =>
        string.Join(";", regions.Select(r => r.Format()));
}

using System.Text.Json;
using System.Text.Json.Serialization;
using Mangosteen.Core.Imaging;

namespace Mangosteen.Core.Media;

public enum WatermarkContent
{
    Text, Logo, Both,
}

public enum WatermarkLayout
{
    /// <summary>One mark at an anchor.</summary>
    Single,
    /// <summary>The mark repeated over the whole frame in staggered rows: the hardest to crop or paint out.</summary>
    Tiled,
}

/// <summary>How the mark moves on a video, so no fixed crop removes it. Photos always show it standing still.</summary>
public enum WatermarkMotion
{
    None,
    /// <summary>Bounces between the edges, like the DVD player's screen saver.</summary>
    Dvd,
    /// <summary>Falls from top to bottom, drifting slightly sideways; each pass starts in a new place.</summary>
    Rain,
    Circle,
    /// <summary>Circles while the radius shrinks to the centre and grows back.</summary>
    Spiral,
}

/// <summary>The nine places of a still mark, row by row.</summary>
public enum WatermarkAnchor
{
    TopLeft, Top, TopRight, Left, Center, Right, BottomLeft, Bottom, BottomRight,
}

/// <summary>
/// What a watermark looks like and where it goes. Sizes are fractions of the frame, so the same settings look the same
/// on a 6000-pixel photo and a 720p video. Kept between uses.
/// </summary>
public sealed record WatermarkSettings
{
    public WatermarkContent Content { get; init; } = WatermarkContent.Text;
    public string Text { get; init; } = "";
    /// <summary>A font family; empty for the system font.</summary>
    public string FontFamily { get; init; } = "";
    public bool Bold { get; init; } = true;
    public uint TextColor { get; init; } = 0xFFFFFFFF;
    public bool Shadow { get; init; } = true;
    public string? LogoPath { get; init; }
    public WatermarkLayout Layout { get; init; } = WatermarkLayout.Single;
    public WatermarkMotion Motion { get; init; } = WatermarkMotion.None;
    public WatermarkAnchor Anchor { get; init; } = WatermarkAnchor.BottomRight;
    /// <summary>Width of the mark (before rotation) against the frame's width.</summary>
    public double Size { get; init; } = 0.25;
    public double Opacity { get; init; } = 0.6;
    /// <summary>Degrees, counter-clockwise.</summary>
    public double Rotation { get; init; }
    /// <summary>Distance from the edges against the frame's shorter side.</summary>
    public double Margin { get; init; } = 0.03;
    /// <summary>Tiled: the gap between marks against the mark's own size.</summary>
    public double Spacing { get; init; } = 0.6;
    /// <summary>Seconds for one cycle of the motion: a crossing, a fall, a turn.</summary>
    public double Period { get; init; } = 12;

    [JsonIgnore]
    public bool UsesText => Content != WatermarkContent.Logo;
    [JsonIgnore]
    public bool UsesLogo => Content != WatermarkContent.Text;
    [JsonIgnore]
    public bool HasText => UsesText && !string.IsNullOrWhiteSpace(Text);

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Converters = { new JsonStringEnumConverter() } };

    /// <summary>The settings of the last watermark saved in <paramref name="file"/>; null when there are none.</summary>
    public static WatermarkSettings? Load(string file)
    {
        try
        {
            return File.Exists(file) ? JsonSerializer.Deserialize<WatermarkSettings>(File.ReadAllText(file), Json) : null;
        }
        catch (Exception error) when (error is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string file)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(file))!);
        File.WriteAllText(file, JsonSerializer.Serialize(this, Json));
    }
}

/// <summary>
/// Where a watermark goes on a picture and how it moves over a video. The mark itself (text, logo) is drawn once by the
/// app; a picture gets it blended on top, a video gets the same picture through FFmpeg's overlay, so both look like the
/// preview.
/// </summary>
public static class Watermark
{
    /// <summary>Down-to-across period ratio of the bounce: the golden ratio, so its path never repeats closely.</summary>
    private const double Golden = 1.618034;

    /// <summary>The mark laid out in its own picture: how much its content is scaled and the size of that picture.</summary>
    public readonly record struct MarkLayout(double Scale, int Width, int Height, double Blur);

    /// <summary>
    /// How to draw a mark whose content is <paramref name="contentWidth"/>×<paramref name="contentHeight"/> for a frame
    /// <paramref name="frameWidth"/> wide: scaled to the chosen width, turned, with room for the shadow. Null when it
    /// would be empty or absurdly large.
    /// </summary>
    public static MarkLayout? Layout(WatermarkSettings settings, double contentWidth, double contentHeight, int frameWidth)
    {
        if (!(contentWidth > 0 && contentHeight > 0))
        {
            return null;
        }
        var scale = Math.Max(settings.Size * frameWidth, 4) / contentWidth;
        var angle = settings.Rotation * Math.PI / 180;
        double w = contentWidth * scale, h = contentHeight * scale;
        double sin = Math.Abs(Math.Sin(angle)), cos = Math.Abs(Math.Cos(angle));
        var blur = settings.Shadow ? Math.Max(h * 0.06, 1) : 0;
        var padding = Math.Ceiling(blur * 2.5);
        // Rounding noise must not add a pixel: a mark that is exactly 1000 wide stays 1000 wide.
        var width = Math.Ceiling(w * cos + h * sin - 1e-6) + padding * 2;
        var height = Math.Ceiling(w * sin + h * cos - 1e-6) + padding * 2;
        return width < 30000 && height < 30000 && width * height < 400_000_000 ? new MarkLayout(scale, Math.Max(1, (int)width), Math.Max(1, (int)height), blur) : null;
    }

    // ---------------------------------------------------------------- Placement

    /// <summary>Top-left corner of a still single mark in a frame.</summary>
    public static (double X, double Y) AnchoredOrigin(WatermarkSettings settings, int frameWidth, int frameHeight, int markWidth, int markHeight)
    {
        var margin = settings.Margin * Math.Min(frameWidth, frameHeight);
        double Along(double unit, double frame, double mark) => margin + (frame - mark - margin * 2) * unit;
        var index = (int)settings.Anchor;
        return (Along(index % 3 / 2.0, frameWidth, markWidth), Along(index / 3 / 2.0, frameHeight, markHeight));
    }

    /// <summary>The top-left corner of a single mark over time.</summary>
    public static (MotionExpr X, MotionExpr Y) PathOf(WatermarkSettings settings, int frameWidth, int frameHeight, int markWidth, int markHeight)
    {
        var margin = settings.Margin * Math.Min(frameWidth, frameHeight);
        MotionExpr m = margin;
        MotionExpr rangeX = Math.Max(frameWidth - markWidth - margin * 2, 0);
        MotionExpr rangeY = Math.Max(frameHeight - markHeight - margin * 2, 0);
        MotionExpr radius = Math.Max(Math.Min(frameWidth - markWidth, frameHeight - markHeight) / 2.0 - margin, 0);
        var period = Math.Max(settings.Period, 1);
        var cycles = MotionExpr.Time / period;
        var angle = cycles * (2 * Math.PI);
        MotionExpr centreX = m + rangeX / 2, centreY = m + rangeY / 2;
        switch (settings.Motion)
        {
            case WatermarkMotion.Dvd:
                return (m + rangeX * MotionExpr.Triangle(cycles), m + rangeY * MotionExpr.Triangle(MotionExpr.Time / (period * Golden)));
            case WatermarkMotion.Rain:
                // From just above the frame to just below it; each pass starts in a new column (golden-ratio steps
                // spread them evenly) and drifts a fifth of the width sideways on the way down.
                var fall = MotionExpr.Mod(cycles, 1);
                var column = MotionExpr.Mod(MotionExpr.Floor(cycles) * (Golden - 1) + 0.5, 1);
                return (m + rangeX * (column * 0.8 + fall * 0.2), (MotionExpr)(-markHeight) + (double)(frameHeight + markHeight) * fall);
            case WatermarkMotion.Circle:
                return (centreX + radius * MotionExpr.Cos(angle), centreY + radius * MotionExpr.Sin(angle));
            case WatermarkMotion.Spiral:
                // Inward over three turns, then out again.
                var turning = radius * MotionExpr.Triangle(cycles / 3);
                return (centreX + turning * MotionExpr.Cos(angle), centreY + turning * MotionExpr.Sin(angle));
            default:
                var (x, y) = AnchoredOrigin(settings, frameWidth, frameHeight, markWidth, markHeight);
                return (x, y);
        }
    }

    /// <summary>
    /// A mosaic: marks every <see cref="StepX"/> across, rows <see cref="StepY"/> apart, every other row shifted by half
    /// a step. It repeats every <see cref="StepX"/> across and every two rows down. Whole pixels, and an even number of
    /// them, so the pattern meets itself exactly when a video shifts it by one period.
    /// </summary>
    public readonly record struct Tiles(int StepX, int StepY, double CentreX, double CentreY)
    {
        public int PeriodX => StepX;
        public int PeriodY => StepY * 2;

        public static Tiles Of(WatermarkSettings settings, int frameWidth, int frameHeight, int markWidth, int markHeight)
        {
            int Step(int mark) => Math.Max((int)Math.Round(mark * (1 + settings.Spacing) / 2) * 2, 2);
            return new Tiles(Step(markWidth), Step(markHeight), (frameWidth - markWidth) / 2.0, (frameHeight - markHeight) / 2.0);
        }

        /// <summary>The top-left corners of every mark touching an area, for a pattern built around an origin.</summary>
        public IEnumerable<(double X, double Y)> Origins(double originX, double originY, int width, int height, int markWidth, int markHeight)
        {
            var firstRow = (int)Math.Floor((-originY - markHeight) / StepY);
            var lastRow = (int)Math.Ceiling((height - originY) / StepY);
            for (var row = firstRow; row <= lastRow; row++)
            {
                var rowX = originX + (row % 2 == 0 ? 0 : StepX / 2);
                var firstColumn = (int)Math.Floor((-rowX - markWidth) / StepX);
                var lastColumn = (int)Math.Ceiling((width - rowX) / StepX);
                for (var column = firstColumn; column <= lastColumn; column++)
                {
                    yield return (rowX + column * (double)StepX, originY + row * (double)StepY);
                }
            }
        }
    }

    /// <summary>How far a moving mosaic has shifted over time, never negative.</summary>
    public static (MotionExpr X, MotionExpr Y) Drift(WatermarkSettings settings, int frameWidth, int frameHeight)
    {
        var period = Math.Max(settings.Period, 1);
        var cycles = MotionExpr.Time / period;
        var angle = cycles * (2 * Math.PI);
        MotionExpr radius = Math.Min(frameWidth, frameHeight) / 6.0;
        switch (settings.Motion)
        {
            case WatermarkMotion.Dvd:
                return ((MotionExpr)(frameWidth / 3.0) * MotionExpr.Triangle(cycles),
                    (MotionExpr)(frameHeight / 3.0) * MotionExpr.Triangle(MotionExpr.Time / (period * Golden)));
            case WatermarkMotion.Rain:
                // A frame's height down per cycle, a quarter of that sideways.
                var down = (MotionExpr)frameHeight * cycles;
                return (down * 0.25, down);
            case WatermarkMotion.Circle:
                return (radius * (1 + MotionExpr.Cos(angle)), radius * (1 + MotionExpr.Sin(angle)));
            case WatermarkMotion.Spiral:
                var turning = radius * MotionExpr.Triangle(cycles / 3);
                return (radius + turning * MotionExpr.Cos(angle), radius + turning * MotionExpr.Sin(angle));
            default:
                return (0, 0);
        }
    }

    // ---------------------------------------------------------------- Drawing

    /// <summary>
    /// Puts the marks on <paramref name="frame"/>; pixels no mark touches stay exactly as they were.
    /// <paramref name="time"/> moves them on a video; null (a photo) keeps them still.
    /// </summary>
    public static void Draw(Bgra frame, Bgra mark, WatermarkSettings settings, double? time = null)
    {
        if (time is null)
        {
            settings = settings with { Motion = WatermarkMotion.None };
        }
        var at = time ?? 0;
        if (settings.Layout == WatermarkLayout.Single)
        {
            var (x, y) = PathOf(settings, frame.Width, frame.Height, mark.Width, mark.Height);
            Blend(frame, mark, (int)Math.Round(x.At(at)), (int)Math.Round(y.At(at)));
            return;
        }
        var tiles = Tiles.Of(settings, frame.Width, frame.Height, mark.Width, mark.Height);
        var (driftX, driftY) = Drift(settings, frame.Width, frame.Height);
        foreach (var (x, y) in tiles.Origins(tiles.CentreX + driftX.At(at), tiles.CentreY + driftY.At(at), frame.Width, frame.Height, mark.Width, mark.Height))
        {
            Blend(frame, mark, (int)Math.Round(x), (int)Math.Round(y));
        }
    }

    /// <summary>Lays <paramref name="top"/> over <paramref name="image"/> with its corner at x, y; what sticks out is cut off.</summary>
    public static void Blend(Bgra image, Bgra top, int x, int y)
    {
        int left = Math.Max(0, -x), right = Math.Min(top.Width, image.Width - x);
        int first = Math.Max(0, -y), last = Math.Min(top.Height, image.Height - y);
        for (var row = first; row < last; row++)
        {
            var s = (row * top.Width + left) * 4;
            var d = ((row + y) * image.Width + left + x) * 4;
            for (var column = left; column < right; column++, s += 4, d += 4)
            {
                int alpha = top.Pixels[s + 3];
                if (alpha == 0)
                {
                    continue;
                }
                int below = image.Pixels[d + 3];
                // "Over" with straight alpha; everything in 1/255 of 1/255.
                var under = below * (255 - alpha);
                var total = alpha * 255 + under;
                for (var c = 0; c < 3; c++)
                {
                    image.Pixels[d + c] = (byte)((top.Pixels[s + c] * alpha * 255L + image.Pixels[d + c] * (long)under + total / 2) / total);
                }
                image.Pixels[d + 3] = (byte)((total + 127) / 255);
            }
        }
    }

    /// <summary>The picture FFmpeg lays over a video, and where its corner is over time.</summary>
    public sealed record Layer(Bgra Image, MotionExpr X, MotionExpr Y)
    {
        /// <summary>FFmpeg's graph for a video of this size with the layer as the second input; the result is labelled [v].</summary>
        public string Graph(int frameWidth, int frameHeight) =>
            $"[0:v][1:v]overlay=x='{X.FFmpeg}':y='{Y.FFmpeg}',{MediaMath.EvenFrame(frameWidth, frameHeight)}format=yuv420p[v]";
    }

    /// <summary>
    /// A still watermark is the whole frame at 0:0; a moving mark is the mark alone following its path; a moving mosaic
    /// is the pattern one period larger than the frame, shifted by the drift within that period (the pattern repeats, so
    /// it looks endless).
    /// </summary>
    public static Layer VideoLayer(Bgra mark, WatermarkSettings settings, int frameWidth, int frameHeight)
    {
        if (settings.Motion == WatermarkMotion.None)
        {
            var overlay = new Bgra(frameWidth, frameHeight);
            Draw(overlay, mark, settings);
            return new Layer(overlay, 0, 0);
        }
        if (settings.Layout == WatermarkLayout.Single)
        {
            var (x, y) = PathOf(settings, frameWidth, frameHeight, mark.Width, mark.Height);
            return new Layer(mark, x, y);
        }
        var tiles = Tiles.Of(settings, frameWidth, frameHeight, mark.Width, mark.Height);
        var pattern = new Bgra(frameWidth + tiles.PeriodX, frameHeight + tiles.PeriodY);
        foreach (var (x, y) in tiles.Origins(tiles.CentreX, tiles.CentreY, pattern.Width, pattern.Height, mark.Width, mark.Height))
        {
            Blend(pattern, mark, (int)Math.Round(x), (int)Math.Round(y));
        }
        var (driftX, driftY) = Drift(settings, frameWidth, frameHeight);
        MotionExpr periodX = tiles.PeriodX, periodY = tiles.PeriodY;
        return new Layer(pattern, MotionExpr.Mod(driftX, periodX) - periodX, MotionExpr.Mod(driftY, periodY) - periodY);
    }
}

using System.Globalization;
using Mangosteen.Core;
using Mangosteen.Core.Imaging;
using Mangosteen.Core.Media;

namespace Mangosteen.Core.Tests;

/// <summary>Where a watermark goes: anchors, the mosaic, every motion and the picture a video gets.</summary>
public class WatermarkTests : TempFolderTest
{
    private static readonly WatermarkSettings Plain = new() { Text = "MANGOSTEEN", Opacity = 1, Shadow = false };

    private static Bgra White(int width, int height) => Bgra.Filled(width, height, 255, 255, 255);
    private static Bgra Black(int width, int height) => Bgra.Filled(width, height, 0, 0, 0);

    /// <summary>Bright pixels per quarter: top-left, top-right, bottom-left, bottom-right.</summary>
    private static int[] Quarters(Bgra image)
    {
        var quarters = new int[4];
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.Pixels[(y * image.Width + x) * 4] > 128)
                {
                    quarters[(y < image.Height / 2 ? 0 : 2) + (x < image.Width / 2 ? 0 : 1)]++;
                }
            }
        }
        return quarters;
    }

    [Fact]
    public void ASingleMarkSitsAtItsAnchor()
    {
        var frame = Black(400, 300);
        Watermark.Draw(frame, White(100, 20), Plain);
        Assert.Equal([0, 0, 0, 2000], Quarters(frame));
        // 3 % of the shorter side is 9 pixels.
        Assert.Equal((9.0, 9.0), Watermark.AnchoredOrigin(Plain with { Anchor = WatermarkAnchor.TopLeft }, 400, 300, 100, 20));
        Assert.Equal((150.0, 140.0), Watermark.AnchoredOrigin(Plain with { Anchor = WatermarkAnchor.Center }, 400, 300, 100, 20));
        Assert.Equal((291.0, 140.0), Watermark.AnchoredOrigin(Plain with { Anchor = WatermarkAnchor.Right }, 400, 300, 100, 20));
    }

    [Fact]
    public void AMosaicCoversTheWholeFrame()
    {
        var frame = Black(400, 300);
        Watermark.Draw(frame, White(60, 20), Plain with { Layout = WatermarkLayout.Tiled });
        Assert.All(Quarters(frame), count => Assert.True(count > 3000));
    }

    [Fact]
    public void PixelsOutsideTheMarkStayAsTheyWere()
    {
        var frame = new Bgra(10, 1, [.. Enumerable.Range(0, 40).Select(i => (byte)(i * 6))]);
        var before = (byte[])frame.Pixels.Clone();
        Watermark.Blend(frame, Bgra.Filled(2, 1, 10, 20, 30, 128), 9, 0);
        Assert.Equal(before[..36], frame.Pixels[..36]);
        Watermark.Blend(frame, White(3, 3), -5, -5);
        Assert.Equal(before[..36], frame.Pixels[..36]);
    }

    [Fact]
    public void BlendingMixesByAlpha()
    {
        var frame = Black(1, 1);
        Watermark.Blend(frame, Bgra.Filled(1, 1, 255, 255, 255, 102), 0, 0);
        Assert.Equal([102, 102, 102, 255], frame.Pixels);
        var clear = new Bgra(1, 1);
        Watermark.Blend(clear, Bgra.Filled(1, 1, 10, 20, 30, 102), 0, 0);
        Assert.Equal([10, 20, 30, 102], clear.Pixels);
    }

    [Fact]
    public void TheMarkHasTheChosenWidth()
    {
        var flat = Watermark.Layout(Plain, 1000, 200, 4000)!.Value;
        Assert.Equal((1000, 200, 0.0), (flat.Width, flat.Height, flat.Blur));
        var upright = Watermark.Layout(Plain with { Rotation = 90 }, 1000, 200, 4000)!.Value;
        Assert.Equal((200, 1000), (upright.Width, upright.Height));
        Assert.True(Watermark.Layout(Plain with { Shadow = true }, 1000, 200, 4000)!.Value.Width > 1000);
        Assert.Null(Watermark.Layout(Plain, 0, 0, 4000));
        Assert.Null(Watermark.Layout(Plain, 1, 1000, 4000));
    }

    [Fact]
    public void EveryMotionStaysInTheFrame()
    {
        var settings = Plain with { Period = 10, Margin = 0.05 };
        (MotionExpr X, MotionExpr Y) Path(WatermarkMotion motion) => Watermark.PathOf(settings with { Motion = motion }, 1000, 500, 200, 50);

        var dvd = Path(WatermarkMotion.Dvd);
        Assert.Equal(775, dvd.X.At(0), 2);
        Assert.Equal(25, dvd.X.At(10), 2);
        Assert.Equal(dvd.X.At(0), dvd.X.At(20), 2);

        var rain = Path(WatermarkMotion.Rain);
        Assert.Equal(-50, rain.Y.At(0), 2);
        Assert.Equal(500, rain.Y.At(9.999), 0);
        Assert.True(rain.X.At(9) > rain.X.At(1));
        Assert.True(Math.Abs(rain.X.At(10) - rain.X.At(0)) > 1);

        var circle = Path(WatermarkMotion.Circle);
        Assert.Equal(circle.X.At(0), circle.X.At(10), 2);
        Assert.True(Math.Abs(circle.Y.At(2.5) - circle.Y.At(7.5)) > 10);

        var spiral = Path(WatermarkMotion.Spiral);
        Assert.Equal(400, spiral.X.At(30), 2);
        Assert.Equal(225, spiral.Y.At(30), 2);

        foreach (var motion in new[] { WatermarkMotion.Dvd, WatermarkMotion.Circle, WatermarkMotion.Spiral })
        {
            var (x, y) = Path(motion);
            for (var time = 0.0; time <= 60; time += 0.7)
            {
                Assert.InRange(x.At(time), 24.99, 775.01);
                Assert.InRange(y.At(time), 24.99, 425.01);
            }
        }
    }

    [Fact]
    public void AMovingMosaicIsEndless()
    {
        var mark = White(30, 10);
        foreach (var motion in Enum.GetValues<WatermarkMotion>().Where(m => m != WatermarkMotion.None))
        {
            var settings = Plain with { Layout = WatermarkLayout.Tiled, Motion = motion, Period = 3 };
            var layer = Watermark.VideoLayer(mark, settings, 320, 240);
            foreach (var time in new[] { 0.0, 1.3, 7.9, 31.4 })
            {
                double x = layer.X.At(time), y = layer.Y.At(time);
                // The pattern covers the frame at every moment.
                Assert.InRange(x, 320 - layer.Image.Width, 0);
                Assert.InRange(y, 240 - layer.Image.Height, 0);
            }
        }
    }

    [Fact]
    public void AStillMarkIsTheWholeFrame()
    {
        var layer = Watermark.VideoLayer(White(50, 10), Plain, 320, 240);
        Assert.Equal((320, 240), (layer.Image.Width, layer.Image.Height));
        Assert.Equal("[0:v][1:v]overlay=x='0.0000':y='0.0000',format=yuv420p[v]", layer.Graph(320, 240));
        Assert.EndsWith(",crop=320:240:0:0,format=yuv420p[v]", layer.Graph(321, 241));
    }

    [Fact]
    public void FormulasUseAPointInEveryLanguage()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("ru-RU");
            Assert.Equal("(t*(-1.5000))", (MotionExpr.Time * -1.5).FFmpeg);
            Assert.Equal("abs((mod((t/2.5000),2.0000)-1.0000))", MotionExpr.Triangle(MotionExpr.Time / 2.5).FFmpeg);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void SettingsAreKeptForTheNextTime()
    {
        var file = PathOf("folder/watermark.json");
        Assert.Null(WatermarkSettings.Load(file));
        var settings = Plain with { Layout = WatermarkLayout.Tiled, Motion = WatermarkMotion.Rain, TextColor = 0xFF336699, LogoPath = "C:\\логотип.png", Text = "© Мангостин" };
        settings.Save(file);
        Assert.Equal(settings, WatermarkSettings.Load(file));
        File.WriteAllText(file, "{ broken");
        Assert.Null(WatermarkSettings.Load(file));
    }
}

public sealed class WatermarkCatalogTests : IDisposable
{
    public void Dispose() => FormatCatalog.MediaAvailable = false;

    [Fact]
    public void PhotosAndVideosTakeAWatermark()
    {
        static IEnumerable<string> Available(params string[] files) =>
            WheelCatalog.Items(WheelKind.Tools, files).Where(i => i.Available).Select(i => i.Id);
        FormatCatalog.MediaAvailable = false;
        Assert.Contains("tool.watermark", Available("a.jpg"));
        Assert.DoesNotContain("tool.watermark", Available("a.jpg", "b.mp4"));
        FormatCatalog.MediaAvailable = true;
        Assert.Contains("tool.watermark", Available("b.mp4"));
        Assert.Contains("tool.watermark", Available("a.jpg", "b.mp4"));
        Assert.DoesNotContain("tool.watermark", Available("a.jpg", "b.pdf"));
        Assert.DoesNotContain("tool.watermark", Available("a.svg"));
        Assert.DoesNotContain("tool.watermark", Available("a.mp3"));
        Assert.Contains(WheelCatalog.AllItems(WheelKind.Tools), i => i.Id == "tool.watermark");
    }
}

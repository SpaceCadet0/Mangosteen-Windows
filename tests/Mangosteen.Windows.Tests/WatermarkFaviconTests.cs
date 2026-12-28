using System.Windows.Media.Imaging;
using Mangosteen.Conversion;
using Mangosteen.Core;
using Mangosteen.Core.Imaging;
using Mangosteen.Core.Media;
using Mangosteen.Media;
using Mangosteen.Tools;

namespace Mangosteen.Windows.Tests;

/// <summary>Watermarks, favicon sets and the media fixes ported from the macOS app 0.10.8, on Windows itself.</summary>
public sealed class WatermarkFaviconTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("mangosteen-watermark").FullName;

    public WatermarkFaviconTests() => FormatCatalog.MediaAvailable = FFmpeg.IsBundled;

    public void Dispose()
    {
        FormatCatalog.MediaAvailable = false;
        TempCleanup.Delete(_dir);
    }

    private string PathOf(string name) => Path.Combine(_dir, name);

    private static readonly WatermarkSettings White = new() { Text = "MANGOSTEEN", Opacity = 1, Shadow = false };

    private string Black(string name, int width = 400, int height = 300)
    {
        var path = PathOf(name);
        File.WriteAllBytes(path, ImageIO.Encode(ImageIO.ToBitmap(Bgra.Filled(width, height, 0, 0, 0)), FileFormat.Png));
        return path;
    }

    /// <summary>Bright pixels per quarter: top-left, top-right, bottom-left, bottom-right.</summary>
    private static int[] Quarters(BitmapSource picture)
    {
        var image = ImageIO.ToBgra(picture);
        var quarters = new int[4];
        for (var i = 0; i < image.Width * image.Height; i++)
        {
            if (image.Pixels[i * 4] > 128)
            {
                quarters[(i / image.Width < image.Height / 2 ? 0 : 2) + (i % image.Width < image.Width / 2 ? 0 : 1)]++;
            }
        }
        return quarters;
    }

    private static string Mark(string input, WatermarkSettings settings) => WatermarkRenderer.Apply(input, settings, _ => { }, CancellationToken.None);

    [Fact]
    public void APhotoGetsOneMarkOrAMosaic()
    {
        var photo = Black("фото.png");
        var output = Mark(photo, White);
        Assert.Equal(PathOf("фото (watermark).png"), output);
        var quarters = Quarters(ImageIO.Load(output));
        Assert.True(quarters[3] > 50);
        Assert.Equal(0, quarters[0] + quarters[1] + quarters[2]);
        Assert.All(Quarters(ImageIO.Load(Mark(photo, White with { Layout = WatermarkLayout.Tiled, Size = 0.2, Rotation = 30 }))), n => Assert.True(n > 50));
        // A 30 % white mark stays below half brightness.
        Assert.Equal(0, Quarters(ImageIO.Load(Mark(photo, White with { Opacity = 0.3 }))).Sum());
    }

    [Fact]
    public void TheLogoIsPartOfTheMark() => Sta.Run(() =>
    {
        var logo = ImageIO.Load(Black("logo.png", 50, 50));
        var both = WatermarkRenderer.Mark(White with { Content = WatermarkContent.Both }, logo, 4000)!;
        var text = WatermarkRenderer.Mark(White, null, 4000)!;
        var alone = WatermarkRenderer.Mark(White with { Content = WatermarkContent.Logo }, logo, 4000)!;
        Assert.InRange(both.Width, text.Width - 2, text.Width + 2);
        // The black square fills the left end from top to bottom; the white text is to its right, and only there.
        var side = both.Height;
        int[] At(int x, int y) => [.. both.Pixels.Skip((y * both.Width + x) * 4).Take(4).Select(b => (int)b)];
        Assert.All(new[] { At(side / 2, 3), At(side / 2, side / 2), At(side / 2, side - 4), At(3, side / 2) }, p => Assert.Equal([0, 0, 0, 255], p));
        bool HasWhite(int from, int to) => Enumerable.Range(0, both.Width * both.Height)
            .Any(i => i % both.Width >= from && i % both.Width < to && both.Pixels[i * 4] > 200 && both.Pixels[i * 4 + 3] > 200);
        Assert.False(HasWhite(0, side));
        Assert.True(HasWhite(side, both.Width));
        Assert.Equal((1000, 1000), (alone.Width, alone.Height));
        return 0;
    });

    [Fact]
    public void AShadowFallsBelowTheMark() => Sta.Run(() =>
    {
        var logo = ImageIO.ToBitmap(Bgra.Filled(50, 50, 255, 255, 255));
        var mark = WatermarkRenderer.Mark(White with { Content = WatermarkContent.Logo, Shadow = true }, logo, 800)!;
        long Dark(int from, int to) => Enumerable.Range(from * mark.Width, (to - from) * mark.Width)
            .Sum(i => mark.Pixels[i * 4] < 100 ? (long)mark.Pixels[i * 4 + 3] : 0);
        Assert.True(Dark(mark.Height / 2, mark.Height) > Dark(0, mark.Height / 2) * 3 / 2);
        return 0;
    });

    [Fact]
    public void TheShadowDoesNotShowThroughAFadedMark() => Sta.Run(() =>
    {
        var logo = ImageIO.ToBitmap(Bgra.Filled(50, 50, 255, 255, 255));
        var mark = WatermarkRenderer.Mark(White with { Content = WatermarkContent.Logo, Shadow = true, Opacity = 0.6 }, logo, 800)!;
        var centre = (mark.Height / 2 * mark.Width + mark.Width / 2) * 4;
        Assert.Equal([255, 255, 255, 153], mark.Pixels[centre..(centre + 4)]);
        return 0;
    });

    [Fact]
    public void AnEmptyMarkIsRefused()
    {
        var photo = Black("photo.png");
        Assert.Throws<ShownException>(() => Mark(photo, White with { Text = "   " }));
        Assert.Throws<ShownException>(() => Mark(photo, White with { Content = WatermarkContent.Logo }));
        Assert.Throws<ShownException>(() => Mark(photo, White with { Content = WatermarkContent.Logo, LogoPath = PathOf("missing.png") }));
        Assert.Single(Directory.GetFiles(_dir));
    }

    [SkippableTheory]
    [InlineData(320, 240, "yuv420p")]
    [InlineData(321, 241, "yuv444p")]
    public void AVideoGetsAStillAndAMovingMark(int width, int height, string pixels)
    {
        Skip.IfNot(FFmpeg.IsBundled, "This build has no FFmpeg.");
        var clip = PathOf("clip.mp4");
        FFmpeg.Encode(["-f", "lavfi", "-i", $"color=c=black:size={width}x{height}:rate=25:duration=3", "-f", "lavfi", "-i", "sine=duration=3",
            "-c:v", "libx264", "-pix_fmt", pixels, "-c:a", "aac"], clip, 3, null, CancellationToken.None);
        var still = Mark(clip, White with { Anchor = WatermarkAnchor.TopLeft });
        Assert.Equal(PathOf("clip (watermark).mp4"), still);
        Assert.True(MediaConverter.Probe(still).HasAudio);
        var quarters = Quarters(MediaTools.Frame(still, 1));
        Assert.True(quarters[0] > 30);
        Assert.Equal(0, quarters[3]);

        var moving = Mark(clip, White with { Motion = WatermarkMotion.Dvd, Period = 4 });
        var (early, late) = (Quarters(MediaTools.Frame(moving, 0.1)), Quarters(MediaTools.Frame(moving, 2.8)));
        Assert.True(early[1] + early[3] > early[0] + early[2], "the mark starts at the right");
        Assert.True(late[0] + late[2] > late[1] + late[3], "and drifts to the left");
    }

    [Fact]
    public void AFaviconSetIsMadeFromAPicture()
    {
        var output = Converter.Convert(Black("logo.png", 300, 200), FileFormat.Favicon)!;
        Assert.Equal(PathOf("logo - favicon.zip"), output);
        using var zip = System.IO.Compression.ZipFile.OpenRead(output);
        foreach (var (name, size) in new[] { ("favicon-16x16.png", 16), ("favicon-32x32.png", 32), ("apple-touch-icon.png", 180),
            ("android-chrome-192x192.png", 192), ("android-chrome-512x512.png", 512), ("android-chrome-maskable-512x512.png", 512) })
        {
            using var data = new MemoryStream();
            using (var entry = zip.GetEntry(name)!.Open())
            {
                entry.CopyTo(data);
            }
            var icon = ImageIO.ToBgra(MediaTools.Decode(data.ToArray()));
            Assert.Equal((size, size), (icon.Width, icon.Height));
            // The picture is wider than tall: the corner is empty, except where a phone needs it opaque.
            Assert.Equal(name.Contains("apple") || name.Contains("maskable") ? 255 : 0, icon.Pixels[3]);
        }
    }

    [SkippableFact]
    public void AHiddenVideoTellsNothingAboutItsPlace()
    {
        Skip.IfNot(FFmpeg.IsBundled, "This build has no FFmpeg.");
        var clip = PathOf("clip.mov");
        FFmpeg.Encode(["-f", "lavfi", "-i", "color=c=white:size=160x120:rate=25:duration=1", "-c:v", "libx264", "-pix_fmt", "yuv420p",
            "-movflags", "use_metadata_tags", "-metadata", "com.apple.quicktime.location.ISO6709=+55.7558+037.6173/", "-metadata", "title=Home"],
            clip, 1, null, CancellationToken.None);
        Assert.Contains("+55.7558", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(clip)));
        var output = MediaTools.RedactVideo(clip, [new MediaMath.VideoRegion(new UnitRect(0, 0, 1, 1), 0, 2)], RedactionStyle.Solid, 0xFF000000,
            _ => { }, CancellationToken.None);
        var bytes = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output));
        Assert.DoesNotContain("+55.7558", bytes);
        Assert.DoesNotContain("Home", bytes);
        Assert.Equal(0, Quarters(MediaTools.Frame(output, 0.5)).Sum());
    }

    [SkippableFact]
    public void VideoTagsAreWrittenWhereOtherAppsLook()
    {
        Skip.IfNot(FFmpeg.IsBundled, "This build has no FFmpeg.");
        var changes = new Dictionary<FileTags.Field, string> { [FileTags.Field.Title] = "Клип" };
        foreach (var name in new[] { "clip.mp4", "clip.mov" })
        {
            var clip = PathOf(name);
            FFmpeg.Encode(["-f", "lavfi", "-i", "testsrc2=size=160x120:rate=25:duration=1", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-metadata", "artist=Somebody"],
                clip, 1, null, CancellationToken.None);
            var output = FileTags.Write(clip, changes, removeAll: false, null, CancellationToken.None);
            var tags = FileTags.Read(output);
            Assert.Equal("Клип", tags[FileTags.Field.Title]);
            Assert.Equal("Somebody", tags[FileTags.Field.Artist]);
            // MP4: the "©nam" atom every player reads; MOV: Apple's own key.
            Assert.Contains(name.EndsWith("mp4") ? "\u00A9nam" : "com.apple.quicktime.title", System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(output)));
            Assert.False(FileTags.Read(FileTags.Write(clip, new Dictionary<FileTags.Field, string>(), removeAll: true, null, CancellationToken.None))
                .ContainsKey(FileTags.Field.Artist));
        }
    }
}

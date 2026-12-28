using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mangosteen.Core;
using Mangosteen.Core.Imaging;
using Mangosteen.Core.Media;
using Mangosteen.Media;
using Mangosteen.Platform;
using SkiaSharp;

namespace Mangosteen.Tools;

/// <summary>Draws the mark of a watermark (text, logo or both) and puts it on photos and videos.</summary>
internal static class WatermarkRenderer
{
    /// <summary>The text is laid out at this size and then scaled, so small marks keep their proportions.</summary>
    private const double FontSize = 200;

    /// <summary>The settings of the last watermark; the first time, the user's name as the text.</summary>
    public static readonly string SettingsFile = Path.Combine(Log.Directory, "watermark.json");

    public static WatermarkSettings Saved() => WatermarkSettings.Load(SettingsFile) ?? new WatermarkSettings { Text = $"© {Environment.UserName}" };

    /// <summary>The chosen logo, or null when the settings use none. Throws when there is none or it cannot be read.</summary>
    public static BitmapSource? LoadLogo(WatermarkSettings settings)
    {
        if (!settings.UsesLogo)
        {
            return null;
        }
        if (settings.LogoPath is not { Length: > 0 } path)
        {
            throw new ShownException(L("No logo chosen."));
        }
        try
        {
            return ImageIO.Load(path, 2048);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            Log.Error("watermark logo", error);
            throw new ShownException(string.Format(L("Couldn’t open the logo “{0}”."), Path.GetFileName(path)));
        }
    }

    /// <summary>The mark for a frame <paramref name="frameWidth"/> pixels wide, turned, with its shadow and opacity; null when it is empty.</summary>
    public static Bgra? Mark(WatermarkSettings settings, BitmapSource? logo, int frameWidth)
    {
        var text = settings.HasText ? Text(settings) : null;
        // Script and italic fonts reach beyond their advance width.
        double textLeft = text is null ? 0 : Math.Max(0, -text.OverhangLeading);
        double textWidth = text is null ? 0 : textLeft + text.Width + Math.Max(0, -text.OverhangTrailing);
        double textHeight = text?.Height ?? 0;
        var logoSize = new Size();
        if (settings.UsesLogo && logo is not null)
        {
            var aspect = (double)logo.PixelWidth / logo.PixelHeight;
            // Beside the text a little taller than it, alone at any size: it is scaled to the chosen width anyway.
            logoSize = text is null ? new Size(1000, 1000 / aspect) : new Size(textHeight * 1.3 * aspect, textHeight * 1.3);
        }
        var gap = text is not null && logoSize.Width > 0 ? textHeight * 0.3 : 0;
        var content = new Size(logoSize.Width + gap + textWidth, Math.Max(logoSize.Height, textHeight));
        if (Watermark.Layout(settings, content.Width, content.Height, frameWidth) is not { } layout)
        {
            return null;
        }

        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var context = visual.RenderOpen())
        {
            context.PushTransform(new TranslateTransform(layout.Width / 2.0, layout.Height / 2.0));
            // The setting counts counter-clockwise, WPF clockwise.
            context.PushTransform(new RotateTransform(-settings.Rotation));
            context.PushTransform(new ScaleTransform(layout.Scale, layout.Scale));
            context.PushTransform(new TranslateTransform(-content.Width / 2, -content.Height / 2));
            if (logoSize.Width > 0)
            {
                context.DrawImage(logo, new Rect(new Point(0, (content.Height - logoSize.Height) / 2), logoSize));
            }
            if (text is not null)
            {
                context.DrawText(text, new Point(logoSize.Width + gap + textLeft, (content.Height - textHeight) / 2));
            }
        }
        var bitmap = new RenderTargetBitmap(layout.Width, layout.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return Finished(bitmap, layout.Blur, settings.Opacity);
    }

    private static FormattedText Text(WatermarkSettings settings)
    {
        var family = settings.FontFamily.Length > 0 ? new FontFamily(settings.FontFamily) : SystemFonts.MessageFontFamily;
        var typeface = new Typeface(family, FontStyles.Normal, settings.Bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        return new FormattedText(settings.Text.Trim(), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, typeface, FontSize,
            new SolidColorBrush(Swatches.ToColor(settings.TextColor)), pixelsPerDip: 1);
    }

    /// <summary>Adds the shadow (below the mark, whatever its turn) and makes the whole mark as transparent as chosen.</summary>
    private static Bgra Finished(BitmapSource drawn, double blur, double opacity)
    {
        var premultiplied = new SKImageInfo(drawn.PixelWidth, drawn.PixelHeight, SKColorType.Bgra8888, SKAlphaType.Premul);
        using var source = new SKBitmap(premultiplied);
        drawn.CopyPixels(Int32Rect.Empty, source.GetPixels(), source.ByteCount, source.RowBytes);
        using var surface = SKSurface.Create(premultiplied) ?? throw new InvalidOperationException("Could not draw the watermark.");
        surface.Canvas.Clear(SKColors.Transparent);
        using var paint = new SKPaint();
        using var shadow = blur > 0
            ? SKImageFilter.CreateDropShadow(0, (float)(blur * 0.4), (float)(blur / 2), (float)(blur / 2), new SKColor(0, 0, 0, 140))
            : null;
        paint.ImageFilter = shadow;
        using var picture = SKImage.FromBitmap(source);
        surface.Canvas.DrawImage(picture, 0, 0, new SKSamplingOptions(SKFilterMode.Nearest), paint);
        surface.Canvas.Flush();

        var result = new Bgra(drawn.PixelWidth, drawn.PixelHeight);
        var handle = GCHandle.Alloc(result.Pixels, GCHandleType.Pinned);
        try
        {
            using var snapshot = surface.Snapshot();
            if (!snapshot.ReadPixels(premultiplied.WithAlphaType(SKAlphaType.Unpremul), handle.AddrOfPinnedObject(), result.Stride, 0, 0))
            {
                throw new InvalidOperationException("Could not draw the watermark.");
            }
        }
        finally
        {
            handle.Free();
        }
        // The mark and its shadow fade together: fading the mark first would let the shadow show through it.
        opacity = Math.Clamp(opacity, 0, 1);
        for (var i = 3; i < result.Pixels.Length; i += 4)
        {
            result.Pixels[i] = (byte)Math.Round(result.Pixels[i] * opacity);
        }
        return result;
    }

    // ---------------------------------------------------------------- Files

    /// <summary>Writes "name (watermark).ext" next to a photo or a video.</summary>
    public static string Apply(string input, WatermarkSettings settings, Action<double> progress, CancellationToken token)
    {
        var logo = LoadLogo(settings);
        if (FileFormats.Detect(input)?.Category() == FormatCategory.Video)
        {
            return MediaTools.WatermarkVideo(input, settings,
                (width, height) => Watermark.VideoLayer(MarkOrFail(settings, logo, width), settings, width, height), progress, token);
        }
        var photo = ImageIO.Load(input);
        var frame = ImageIO.ToBgra(photo);
        Watermark.Draw(frame, MarkOrFail(settings, logo, frame.Width), settings);
        var format = ToolOutput.KeepFormat(input);
        // The result is RGB, so a grey or CMYK profile no longer describes it.
        var keepsColors = photo.Format != PixelFormats.Cmyk32 && photo.Format != PixelFormats.Gray8 && photo.Format != PixelFormats.Gray16;
        var data = ImageIO.Encode(ImageIO.ToBitmap(frame, photo.DpiX, photo.DpiY), format, (OutputLocation.Options.Quality ?? 92) / 100.0,
            ImageIO.ReadMetadata(input), keepsColors ? ImageIO.ReadColorContexts(input) : null);
        return ToolOutput.Write(input, L("watermark"), format, data);
    }

    private static Bgra MarkOrFail(WatermarkSettings settings, BitmapSource? logo, int frameWidth) =>
        Sta.Run(() => Mark(settings, logo, frameWidth)) ?? throw new ShownException(L("The watermark is empty: enter text or choose a logo."));
}

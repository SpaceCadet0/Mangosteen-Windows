using System.IO.Compression;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Mangosteen.Core.Imaging;

/// <summary>
/// A website's icons from one picture, as browsers and phones look for them today:
/// favicon.ico (16, 32 and 48 px) for old browsers and Windows shortcuts; favicon-16x16.png and favicon-32x32.png for
/// the browser tab; apple-touch-icon.png, 180 px and opaque, for an iPhone's home screen (iOS fills transparency with
/// black); android-chrome PNGs of 192 and 512 px, plus a maskable one with room around the picture, since Android crops
/// icons to a circle or a rounded square; site.webmanifest that names them, with relative paths so the set works in any
/// folder; and html-tags.txt with the lines for the page's head. A picture that is not square is centred on a square,
/// never stretched.
/// </summary>
public static class Favicon
{
    /// <summary>
    /// Draws the picture on a square of <paramref name="size"/> pixels and returns it as PNG: <paramref name="padding"/> is
    /// the free room on each side (0…0.5 of the size), <paramref name="background"/> the colour below it, null for none.
    /// </summary>
    public delegate byte[] IconMaker(int size, double padding, uint? background);

    /// <summary>Writes the whole set as a ZIP at <paramref name="output"/>.</summary>
    public static void Write(string output, string name, uint background, IconMaker icon)
    {
        using var zip = ZipFile.Open(output, ZipArchiveMode.Create, Encoding.UTF8);
        void Add(string file, byte[] data)
        {
            using var stream = zip.CreateEntry(file, CompressionLevel.Optimal).Open();
            stream.Write(data);
        }
        Add("favicon.ico", IcoFile.Write(new[] { 16, 32, 48 }.Select(size => (size, icon(size, 0, null))).ToList()));
        Add("favicon-16x16.png", icon(16, 0, null));
        Add("favicon-32x32.png", icon(32, 0, null));
        Add("apple-touch-icon.png", icon(180, 0, background));
        Add("android-chrome-192x192.png", icon(192, 0, null));
        Add("android-chrome-512x512.png", icon(512, 0, null));
        // Android's safe zone is the middle 80 %: a tenth of room on each side, on the background colour.
        Add("android-chrome-maskable-512x512.png", icon(512, 0.1, background));
        var color = $"#{background & 0xFFFFFF:X6}";
        Add("site.webmanifest", Encoding.UTF8.GetBytes(Manifest(name, color)));
        Add("html-tags.txt", Encoding.UTF8.GetBytes(Tags(color)));
    }

    public static string Manifest(string name, string color)
    {
        // JSON's own escaping: a file name may hold quotes and control characters elsewhere than on Windows.
        var quoted = JsonSerializer.Serialize(name, new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        return $$"""
            {
              "name": {{quoted}},
              "short_name": {{quoted}},
              "icons": [
                { "src": "android-chrome-192x192.png", "sizes": "192x192", "type": "image/png" },
                { "src": "android-chrome-512x512.png", "sizes": "512x512", "type": "image/png" },
                { "src": "android-chrome-maskable-512x512.png", "sizes": "512x512", "type": "image/png", "purpose": "maskable" }
              ],
              "theme_color": "{{color}}",
              "background_color": "{{color}}",
              "display": "standalone"
            }

            """.ReplaceLineEndings("\n");
    }

    public static string Tags(string color) => $"""
        Put the files in the site's root folder and these lines in the <head> of every page.
        Разместите файлы в корневой папке сайта, а эти строки — в <head> каждой страницы.

        <link rel="icon" href="/favicon.ico" sizes="48x48">
        <link rel="icon" type="image/png" sizes="32x32" href="/favicon-32x32.png">
        <link rel="icon" type="image/png" sizes="16x16" href="/favicon-16x16.png">
        <link rel="apple-touch-icon" href="/apple-touch-icon.png">
        <link rel="manifest" href="/site.webmanifest">
        <meta name="theme-color" content="{color}">

        """.ReplaceLineEndings("\r\n");

    /// <summary>
    /// The colour behind the icon where it must be opaque (iPhone, Android): the picture's own border colour when the
    /// border is solid, white when it is transparent.
    /// </summary>
    public static uint BackgroundColor(Bgra image)
    {
        long red = 0, green = 0, blue = 0, opaque = 0, border = 0;
        void Look(int x, int y)
        {
            border++;
            var i = (y * image.Width + x) * 4;
            if (image.Pixels[i + 3] >= 230)
            {
                opaque++;
                blue += image.Pixels[i];
                green += image.Pixels[i + 1];
                red += image.Pixels[i + 2];
            }
        }
        for (var x = 0; x < image.Width; x++)
        {
            Look(x, 0);
            Look(x, image.Height - 1);
        }
        for (var y = 0; y < image.Height; y++)
        {
            Look(0, y);
            Look(image.Width - 1, y);
        }
        if (opaque * 2 <= border)
        {
            return 0xFFFFFFFF;
        }
        uint Mean(long sum) => (uint)((sum + opaque / 2) / opaque);
        return 0xFF000000 | Mean(red) << 16 | Mean(green) << 8 | Mean(blue);
    }
}

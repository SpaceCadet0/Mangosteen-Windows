using System.IO.Compression;
using System.Text.Json;
using Mangosteen.Core;
using Mangosteen.Core.Imaging;

namespace Mangosteen.Core.Tests;

public class FaviconTests : TempFolderTest
{
    [Fact]
    public void TheArchiveHoldsTheWholeSet()
    {
        var asked = new List<(int Size, double Padding, uint? Background)>();
        var zip = PathOf("set.zip");
        Favicon.Write(zip, "My \"logo\" \\ имя", 0xFF336699, (size, padding, background) =>
        {
            asked.Add((size, padding, background));
            return [(byte)size];
        });
        using var archive = ZipFile.OpenRead(zip);
        Assert.Equal(["favicon.ico", "favicon-16x16.png", "favicon-32x32.png", "apple-touch-icon.png", "android-chrome-192x192.png",
            "android-chrome-512x512.png", "android-chrome-maskable-512x512.png", "site.webmanifest", "html-tags.txt"], archive.Entries.Select(e => e.FullName));
        // Opaque where a phone would fill transparency itself; room around the maskable one.
        Assert.Equal([(180, 0, 0xFF336699), (512, 0.1, 0xFF336699)], asked.Where(a => a.Background is not null).Select(a => (a.Size, a.Padding, a.Background!.Value)));
        Assert.Equal([16, 32, 48], asked.Take(3).Select(a => a.Size));

        string Text(string name)
        {
            using var reader = new StreamReader(archive.GetEntry(name)!.Open());
            return reader.ReadToEnd();
        }
        using var manifest = JsonDocument.Parse(Text("site.webmanifest"));
        Assert.Equal("My \"logo\" \\ имя", manifest.RootElement.GetProperty("name").GetString());
        Assert.Equal("#336699", manifest.RootElement.GetProperty("theme_color").GetString());
        foreach (var icon in manifest.RootElement.GetProperty("icons").EnumerateArray())
        {
            Assert.NotNull(archive.GetEntry(icon.GetProperty("src").GetString()!));
        }
        var tags = Text("html-tags.txt");
        Assert.Contains("<link rel=\"apple-touch-icon\" href=\"/apple-touch-icon.png\">", tags);
        Assert.Contains("content=\"#336699\"", tags);
    }

    [Fact]
    public void TheBackgroundIsTheBorderColour()
    {
        Assert.Equal(0xFF1E140Au, Favicon.BackgroundColor(Bgra.Filled(20, 10, 10, 20, 30)));
        Assert.Equal(0xFFFFFFFFu, Favicon.BackgroundColor(new Bgra(20, 10)));
    }

    [Fact]
    public void ItIsOfferedForPicturesOnTheBackOfTheWheel()
    {
        var items = WheelCatalog.Items(WheelKind.Convert, ["a.png"]);
        var item = Assert.Single(items, i => i.Id == "convert.favicon");
        Assert.Equal(("Favicon", FileFormat.Favicon), (item.Title, item.Target!.Value));
        Assert.Equal("zip", FileFormat.Favicon.Extension());
        Assert.Contains("convert.favicon", WheelLayout.DefaultBack);
        // A ZIP is an archive, never a favicon set; and a PDF does not offer one.
        Assert.Equal(FileFormat.Zip, FileFormats.Detect("set.zip"));
        Assert.DoesNotContain(FileFormat.Favicon, FormatCatalog.Targets(["a.pdf"]));
        Assert.DoesNotContain(FileFormat.Favicon, FormatCatalog.Targets(["a.zip"]));
    }
}

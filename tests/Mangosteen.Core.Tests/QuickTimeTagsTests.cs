using System.Buffers.Binary;
using System.Text;
using Mangosteen.Core.Media;
using Field = Mangosteen.Core.Media.QuickTimeTags.Field;

namespace Mangosteen.Core.Tests;

/// <summary>Tags in a .mov: what an iPhone wrote stays, and the pictures stay where the header says they are.</summary>
public class QuickTimeTagsTests : TempFolderTest
{
    private static byte[] Atom(string type, params byte[][] parts)
    {
        var content = parts.SelectMany(p => p).ToArray();
        var bytes = new byte[8 + content.Length];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)bytes.Length);
        Encoding.Latin1.GetBytes(type).CopyTo(bytes, 4);
        content.CopyTo(bytes, 8);
        return bytes;
    }

    private static byte[] Number(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Meta(params (string Key, string Value)[] items) => Atom("meta",
        Atom("hdlr", new byte[8], "mdta"u8.ToArray(), new byte[13]),
        Atom("keys", [Number(0), Number((uint)items.Length), .. items.Select(i => Atom("mdta", Encoding.UTF8.GetBytes(i.Key)))]),
        Atom("ilst", [.. items.Select((item, i) => Atom(Encoding.Latin1.GetString(Number((uint)i + 1)), Atom("data", Number(1), Number(0), Encoding.UTF8.GetBytes(item.Value))))]));

    private static readonly byte[] Pixels = [.. Enumerable.Range(0, 200).Select(i => (byte)i)];
    private static readonly (string, string) Place = ("com.apple.quicktime.location.ISO6709", "+55.7558+037.6173/");

    private string Movie(bool headerFirst, params byte[][] header)
    {
        var path = PathOf($"clip-{Guid.NewGuid():N}.mov");
        byte[] start = Atom("ftyp", "qt  "u8.ToArray()), movie = Atom("moov", header), data = Atom("mdat", Pixels);
        File.WriteAllBytes(path, headerFirst ? [.. start, .. movie, .. data] : [.. start, .. data, .. movie]);
        return path;
    }

    private static int Find(byte[] bytes, byte[] part) => bytes.AsSpan().IndexOf(part);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ATagIsSetAndThePlaceStays(bool headerFirst)
    {
        var input = Movie(headerFirst, Atom("mvhd", new byte[100]), Meta(("com.apple.quicktime.title", "Old title"), Place));
        var original = File.ReadAllBytes(input);
        var output = PathOf("out.mov");
        Assert.True(QuickTimeTags.Write(input, output, new Dictionary<Field, string> { [Field.Title] = "Отпуск на море, лето" }));
        var bytes = File.ReadAllBytes(output);
        var text = Encoding.UTF8.GetString(bytes);
        Assert.Contains("Отпуск на море, лето", text);
        Assert.DoesNotContain("Old title", text);
        Assert.Contains(Place.Item2, text);
        // The offsets in the header count from the start of the file.
        Assert.Equal(Find(original, Pixels), Find(bytes, Pixels));
        Assert.Equal(original, File.ReadAllBytes(input));
    }

    [Fact]
    public void AnEmptyValueClearsTheTag()
    {
        var input = Movie(true, Meta(("com.apple.quicktime.artist", "Somebody"), Place), Atom("udta", Atom("\u00A9ART", "Somebody"u8.ToArray()), new byte[4]));
        var output = PathOf("out.mov");
        Assert.True(QuickTimeTags.Write(input, output, new Dictionary<Field, string> { [Field.Artist] = "" }));
        var text = Encoding.UTF8.GetString(File.ReadAllBytes(output));
        Assert.DoesNotContain("Somebody", text);
        Assert.Contains(Place.Item2, text);
    }

    /// <summary>FFmpeg mixes up the keys of two lists in one file, so the one it wrote into the user data moves.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AListInTheUserDataMovesToTheMovie(bool hasOwn)
    {
        byte[] old = Atom("udta", Atom("\u00A9swr", "x"u8.ToArray()), Meta(("title", "Old"), Place, ("encoder", "Lavf")));
        var input = hasOwn ? Movie(true, old, Meta(("com.apple.quicktime.make", "Apple"), ("encoder", "Own"))) : Movie(true, old);
        var output = PathOf("out.mov");
        Assert.True(QuickTimeTags.Write(input, output, new Dictionary<Field, string> { [Field.Title] = "New" }));
        var bytes = File.ReadAllBytes(output);
        var text = Encoding.Latin1.GetString(bytes);
        Assert.Equal(2, text.Split("ilst").Length);
        Assert.Equal(2, text.Split("encoder").Length);
        Assert.Contains(Place.Item2, text);
        Assert.Contains("\u00A9swr", text);
        Assert.DoesNotContain("Old", text);
        Assert.Equal(hasOwn, text.Contains("Own"));
        Assert.Equal(!hasOwn, text.Contains("Lavf"));
    }

    [Fact]
    public void AMovieWithoutTagsGetsThem()
    {
        var input = Movie(false, Atom("mvhd", new byte[100]));
        var output = PathOf("out.mov");
        Assert.True(QuickTimeTags.Write(input, output, new Dictionary<Field, string> { [Field.Comment] = "Note" }));
        Assert.Contains("com.apple.quicktime.comment", Encoding.UTF8.GetString(File.ReadAllBytes(output)));
    }

    [Fact]
    public void UnusualFilesAreLeftToFFmpeg()
    {
        var output = PathOf("out.mov");
        var changes = new Dictionary<Field, string> { [Field.Title] = "x" };
        Assert.False(QuickTimeTags.Write(Movie(true, Atom("cmov", new byte[20])), output, changes));
        var broken = PathOf("broken.mov");
        File.WriteAllBytes(broken, [.. Atom("ftyp", new byte[4]), .. Number(5000), .. "moov"u8]);
        Assert.False(QuickTimeTags.Write(broken, output, changes));
        Assert.False(File.Exists(output));
    }
}

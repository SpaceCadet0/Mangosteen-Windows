using System.Buffers.Binary;
using System.Text;

namespace Mangosteen.Core.Media;

/// <summary>
/// Tags of a QuickTime movie (.mov), changed in a copy of the file. FFmpeg would drop what an iPhone writes (place,
/// camera, date of shooting) or store it where no Apple app looks. Here only the header (the "moov" atom) is written
/// anew; the pictures and the sound stay byte for byte where they were.
/// </summary>
public static class QuickTimeTags
{
    public enum Field
    {
        Title, Artist, Date, Comment,
    }

    private const string Apple = "com.apple.quicktime.";

    /// <summary>Headers larger than this are left to FFmpeg; an hour of video has a few megabytes.</summary>
    private const long MaxHeader = 256L << 20;

    /// <summary>The key a field is written under: the creation date is what Apple's apps show, none of them looks at the year.</summary>
    private static string Key(Field field) => Apple + field switch
    {
        Field.Title => "title",
        Field.Artist => "artist",
        Field.Date => "creationdate",
        _ => "comment",
    };

    /// <summary>Every key that may hold the field; the short ones were written by FFmpeg.</summary>
    private static string[] Keys(Field field) => field switch
    {
        Field.Title => [Apple + "title", "title"],
        Field.Artist => [Apple + "artist", Apple + "author", "artist", "author"],
        Field.Date => [Apple + "creationdate", Apple + "year", "date", "year"],
        _ => [Apple + "comment", Apple + "description", "comment", "description"],
    };

    /// <summary>The four-letter user data atoms (the older way) that may hold the field; © is 0xA9.</summary>
    private static string[] UserData(Field field) => field switch
    {
        Field.Title => ["\u00A9nam"],
        Field.Artist => ["\u00A9ART", "\u00A9aut"],
        Field.Date => ["\u00A9day"],
        _ => ["\u00A9cmt", "\u00A9des"],
    };

    /// <summary>An atom inside a buffer: its type and its content, the header not included.</summary>
    private readonly record struct Atom(string Type, byte[] Content);

    /// <summary>
    /// Copies <paramref name="input"/> to <paramref name="output"/> with <paramref name="changes"/> applied: a value sets
    /// the field, an empty string clears it. False when the file is built in a way this code does not handle
    /// (fragmented, a compressed header); nothing is left at <paramref name="output"/> then.
    /// </summary>
    public static bool Write(string input, string output, IReadOnlyDictionary<Field, string> changes)
    {
        List<(string Type, long Offset, long Size, int Header)> atoms;
        byte[] header;
        using (var source = File.OpenRead(input))
        {
            if (TopLevel(source) is not { } found)
            {
                return false;
            }
            atoms = found;
            var movies = atoms.Where(a => a.Type == "moov").ToList();
            if (movies.Count != 1 || movies[0].Size > MaxHeader || atoms.Any(a => a.Type == "moof"))
            {
                return false;
            }
            header = new byte[movies[0].Size - movies[0].Header];
            source.Position = movies[0].Offset + movies[0].Header;
            source.ReadExactly(header);
        }
        if (Edited(header, changes) is not { } edited)
        {
            return false;
        }

        File.Copy(input, output, overwrite: true);
        // The copy of a read-only original must still be writable.
        File.SetAttributes(output, FileAttributes.Normal);
        using var file = new FileStream(output, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        var index = atoms.FindIndex(a => a.Type == "moov");
        var old = atoms[index];
        var movie = Bytes("moov", edited);
        if (index == atoms.Count - 1)
        {
            file.SetLength(old.Offset);
            file.Position = old.Offset;
            file.Write(movie);
        }
        else if (movie.Length == old.Size || movie.Length <= old.Size - 8)
        {
            // It fits where the old one was; the rest becomes free space.
            file.Position = old.Offset;
            file.Write(movie);
            if (movie.Length < old.Size)
            {
                Free(file, file.Position, old.Size - movie.Length);
            }
        }
        else
        {
            var last = atoms[^1];
            if (last.Header == 8 && OpenEnded(file, last.Offset))
            {
                // An atom that runs "to the end of the file" would swallow what is added after it: give it its size.
                if (last.Size > uint.MaxValue)
                {
                    file.Dispose();
                    File.Delete(output);
                    return false;
                }
                Span<byte> size = stackalloc byte[4];
                BinaryPrimitives.WriteUInt32BigEndian(size, (uint)last.Size);
                file.Position = last.Offset;
                file.Write(size);
            }
            // The offsets of the pictures and the sound count from the start of the file, so nothing before the end
            // may move: the new header goes to the end, and the old one becomes free space.
            Free(file, old.Offset, old.Size);
            file.Position = file.Length;
            file.Write(movie);
        }
        // Free space may hold an older header with older tags in it.
        foreach (var atom in atoms.Where(a => a.Type is "free" or "skip"))
        {
            Zero(file, atom.Offset + atom.Header, atom.Size - atom.Header);
        }
        return true;
    }

    // ---------------------------------------------------------------- The file

    /// <summary>The atoms of the file in order, or null when their sizes do not add up.</summary>
    private static List<(string Type, long Offset, long Size, int Header)>? TopLevel(Stream file)
    {
        var atoms = new List<(string, long, long, int)>();
        long offset = 0;
        Span<byte> head = stackalloc byte[16];
        while (offset < file.Length)
        {
            file.Position = offset;
            var read = file.ReadAtLeast(head, 16, throwOnEndOfStream: false);
            if (read < 8)
            {
                return null;
            }
            long size = BinaryPrimitives.ReadUInt32BigEndian(head);
            var header = 8;
            if (size == 1 && read == 16)
            {
                size = BinaryPrimitives.ReadInt64BigEndian(head[8..]);
                header = 16;
            }
            else if (size == 0)
            {
                size = file.Length - offset;
            }
            if (size < header || size > file.Length - offset)
            {
                return null;
            }
            atoms.Add((Encoding.Latin1.GetString(head.Slice(4, 4)), offset, size, header));
            offset += size;
        }
        return atoms;
    }

    private static bool OpenEnded(Stream file, long offset)
    {
        Span<byte> size = stackalloc byte[4];
        file.Position = offset;
        file.ReadExactly(size);
        return BinaryPrimitives.ReadUInt32BigEndian(size) == 0;
    }

    /// <summary>Turns a stretch of the file, at least 8 bytes and at most <see cref="MaxHeader"/>, into an empty "free" atom.</summary>
    private static void Free(Stream file, long offset, long size)
    {
        Span<byte> head = stackalloc byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(head, (uint)size);
        Encoding.Latin1.GetBytes("free", head[4..]);
        file.Position = offset;
        file.Write(head);
        Zero(file, offset + 8, size - 8);
    }

    private static void Zero(Stream file, long offset, long length)
    {
        file.Position = offset;
        var zeros = new byte[Math.Min(length, 1 << 20)];
        while (length > 0)
        {
            var chunk = (int)Math.Min(length, zeros.Length);
            file.Write(zeros, 0, chunk);
            length -= chunk;
        }
    }

    // ---------------------------------------------------------------- The header

    private static byte[]? Edited(byte[] movie, IReadOnlyDictionary<Field, string> changes)
    {
        if (Children(movie, 0, out _) is not { } atoms || atoms.Any(a => a.Type == "cmov"))
        {
            return null;
        }
        var keys = changes.Keys.SelectMany(Keys).ToHashSet(StringComparer.Ordinal);
        var letters = changes.Keys.SelectMany(UserData).ToHashSet(StringComparer.Ordinal);
        var added = changes.Where(c => c.Value.Length > 0).OrderBy(c => c.Key).Select(c => (Key(c.Key), c.Value)).ToList();

        // FFmpeg (and Mangosteen before 1.3.6) puts a list with keys into the user data, where Apple's apps do not name its
        // entries; and with two such lists in one file FFmpeg mixes up their keys. What it holds moves to the movie's own list.
        var moved = new List<Entry>();
        for (var i = 0; i < atoms.Count; i++)
        {
            if (atoms[i].Type == "udta")
            {
                if (EditedUserData(atoms[i].Content, keys, letters, moved) is not { } userData)
                {
                    return null;
                }
                atoms[i] = new Atom("udta", userData);
            }
        }

        var result = new List<Atom>();
        var placed = false;
        foreach (var atom in atoms)
        {
            switch (atom.Type)
            {
                case "meta" when !placed:
                    if (EditedMeta(atom.Content, keys, letters, moved, added) is not { } meta)
                    {
                        return null;
                    }
                    result.Add(new Atom("meta", meta));
                    placed = true;
                    break;
                default:
                    result.Add(atom);
                    break;
            }
        }
        if (!placed && added.Count + moved.Count > 0)
        {
            result.Add(new Atom("meta", Join([new Atom("hdlr", Handler), .. KeysAndValues(moved, added)])));
        }
        return Join(result);
    }

    /// <summary>The user data without the given tags; the entries of a list with keys go to <paramref name="moved"/>.</summary>
    private static byte[]? EditedUserData(byte[] content, HashSet<string> keys, HashSet<string> letters, List<Entry> moved)
    {
        // A user data list may end with four zero bytes.
        if (Children(content, 0, out var rest) is not { } atoms)
        {
            return null;
        }
        var result = new List<Atom>();
        foreach (var atom in atoms.Where(a => !letters.Contains(a.Type)))
        {
            if (atom.Type != "meta")
            {
                result.Add(atom);
            }
            else if (Parts(atom.Content) is { Kind: "mdta" } parts)
            {
                if (Entries(parts.Atoms, keys) is not { } entries)
                {
                    return null;
                }
                moved.AddRange(entries);
            }
            else if (EditedMeta(atom.Content, keys, letters, [], []) is { } meta)
            {
                result.Add(new Atom("meta", meta));
            }
            else
            {
                return null;
            }
        }
        return [.. Join(result), .. rest];
    }

    /// <summary>One key of a list with its values, as they are in the file.</summary>
    private readonly record struct Entry(Atom Name, List<byte[]> Values);

    /// <summary>The atoms of a "meta" atom, where they start and what kind of list its handler announces.</summary>
    private static (int Start, List<Atom> Atoms, string Kind)? Parts(byte[] content)
    {
        // QuickTime's own has its atoms at once; the MPEG-4 kind starts with four bytes of version and flags.
        var start = content.Length >= 12 && Encoding.Latin1.GetString(content, 8, 4) == "hdlr" ? 4 : 0;
        if (Children(content, start, out _) is not { } atoms)
        {
            return null;
        }
        var handler = atoms.FirstOrDefault(a => a.Type == "hdlr").Content;
        return (start, atoms, handler is { Length: >= 12 } ? Encoding.Latin1.GetString(handler, 8, 4) : "");
    }

    /// <summary>The entries of a list with keys, without those in <paramref name="keys"/>; null when it cannot be read.</summary>
    private static List<Entry>? Entries(List<Atom> atoms, HashSet<string> keys)
    {
        var names = atoms.FirstOrDefault(a => a.Type == "keys").Content ?? new byte[8];
        if (names.Length < 8 || Children(names, 8, out _) is not { } known
            || Children(atoms.FirstOrDefault(a => a.Type == "ilst").Content ?? [], 0, out _) is not { } values)
        {
            return null;
        }
        var entries = new List<Entry>();
        for (var i = 0; i < known.Count; i++)
        {
            if (known[i].Type == "mdta" && keys.Contains(Encoding.UTF8.GetString(known[i].Content)))
            {
                continue;
            }
            // Values point to their key by number.
            var number = Encoding.Latin1.GetString(Number((uint)i + 1));
            entries.Add(new Entry(known[i], values.Where(v => v.Type == number).Select(v => v.Content).ToList()));
        }
        return entries;
    }

    /// <summary>
    /// A "meta" atom without the given keys, with the <paramref name="moved"/> entries it does not have yet and with
    /// <paramref name="added"/>; null when it cannot be read.
    /// </summary>
    private static byte[]? EditedMeta(byte[] content, HashSet<string> keys, HashSet<string> letters, List<Entry> moved, List<(string Key, string Value)> added)
    {
        if (Parts(content) is not { } parts)
        {
            return null;
        }
        var (start, atoms, kind) = parts;
        if (kind != "mdta")
        {
            // iTunes' list (©nam and the like). New values belong into a list with keys, so a header that has only this
            // kind in its own "meta" is left to FFmpeg.
            if (added.Count + moved.Count > 0 || Children(atoms.FirstOrDefault(a => a.Type == "ilst").Content ?? [], 0, out _) is not { } values)
            {
                return null;
            }
            var kept = Join(values.Where(v => !letters.Contains(v.Type)).ToList());
            return [.. content[..start], .. Join(atoms.Select(a => a.Type == "ilst" ? new Atom("ilst", kept) : a).ToList())];
        }
        if (Entries(atoms, keys) is not { } entries)
        {
            return null;
        }
        entries.AddRange(moved.Where(m => !entries.Any(e => e.Name.Content.AsSpan().SequenceEqual(m.Name.Content))).ToList());
        return [.. content[..start], .. Join([.. atoms.Where(a => a.Type is not ("keys" or "ilst")), .. KeysAndValues(entries, added)])];
    }

    private static List<Atom> KeysAndValues(List<Entry> known, List<(string Key, string Value)> added)
    {
        var names = new List<Atom>();
        var values = new List<Atom>();
        void Put(Atom name, IEnumerable<byte[]> contents)
        {
            names.Add(name);
            var number = Encoding.Latin1.GetString(Number((uint)names.Count));
            values.AddRange(contents.Select(c => new Atom(number, c)));
        }
        foreach (var (name, contents) in known)
        {
            Put(name, contents);
        }
        foreach (var (key, value) in added)
        {
            // Type 1 is UTF-8 text; the locale is zero, any.
            byte[] data = [.. Number(1), .. Number(0), .. Encoding.UTF8.GetBytes(value)];
            Put(new Atom("mdta", Encoding.UTF8.GetBytes(key)), [Bytes("data", data)]);
        }
        return [new Atom("keys", [.. Number(0), .. Number((uint)names.Count), .. Join(names)]), new Atom("ilst", Join(values))];
    }

    /// <summary>The content of a "hdlr" atom that says: a list of keys and values.</summary>
    private static readonly byte[] Handler = [.. new byte[8], .. "mdta"u8, .. new byte[13]];

    /// <summary>
    /// The atoms in <paramref name="content"/> from <paramref name="start"/>; fewer than 8 bytes left over go to
    /// <paramref name="rest"/>. Null when the sizes do not add up.
    /// </summary>
    private static List<Atom>? Children(byte[] content, int start, out byte[] rest)
    {
        var atoms = new List<Atom>();
        var offset = start;
        rest = [];
        while (content.Length - offset >= 8)
        {
            var size = BinaryPrimitives.ReadUInt32BigEndian(content.AsSpan(offset));
            if (size < 8 || size > content.Length - offset)
            {
                return null;
            }
            atoms.Add(new Atom(Encoding.Latin1.GetString(content, offset + 4, 4), content[(offset + 8)..(offset + (int)size)]));
            offset += (int)size;
        }
        rest = content[Math.Min(offset, content.Length)..];
        return atoms;
    }

    private static byte[] Number(uint value)
    {
        var bytes = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        return bytes;
    }

    private static byte[] Bytes(string type, byte[] content) => [.. Number((uint)content.Length + 8), .. Encoding.Latin1.GetBytes(type), .. content];

    private static byte[] Join(IReadOnlyList<Atom> atoms)
    {
        using var stream = new MemoryStream();
        foreach (var atom in atoms)
        {
            stream.Write(Number((uint)atom.Content.Length + 8));
            stream.Write(Encoding.Latin1.GetBytes(atom.Type));
            stream.Write(atom.Content);
        }
        return stream.ToArray();
    }
}

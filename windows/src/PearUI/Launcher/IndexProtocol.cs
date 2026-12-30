using System.IO;
using System.Text;

namespace PearUI.Launcher;

/// <summary>
/// What PearUI and the drive index service say to each other over the pipe: one question and one answer for each connection, both with their length
/// in front. Used on both sides; the service trusts nothing it reads. Plain C# so the tests can link it.
/// </summary>
internal static class IndexProtocol
{
    /// <summary>Goes up when an older service would not understand PearUI, or the other way round.</summary>
    public const int Version = 1;
    public const string Service = "PearUIDriveIndex";
    /// <summary>Only administrators and Windows itself can make a pipe with this beginning, so no other program can pretend to be the service.</summary>
    public const string Pipe = @"ProtectedPrefix\Administrators\PearUI.DriveIndex";

    public const int LongestQuestion = 2 << 20, LongestAnswer = 32 << 20;
    public const int MostWords = 6, LongestWord = 260, MostHits = 500, MostFolders = 5000, LongestPath = 32_767;

    public enum Ask : byte { Status = 1, Search = 2, Sizes = 3 }

    public sealed record Question(Ask Ask, bool Wait = false, string Drive = null, string[] Words = null, int Most = 0, string[] Folders = null);

    /// <param name="Root">"C:\"</param>
    public readonly record struct Drive(string Root, bool Ready, int Names);

    public readonly record struct Size(long Bytes, long Online, bool Partial);

    // ---------------------------------------------------------------- questions
    public static byte[] Write(Question q) => Frame(w =>
    {
        w.Write((byte)q.Ask);
        switch (q.Ask)
        {
            case Ask.Status: w.Write(q.Wait); break;
            case Ask.Search:
                w.Write(q.Drive);
                w.Write((byte)q.Words.Length);
                foreach (string word in q.Words) w.Write(word);
                w.Write(q.Most);
                break;
            case Ask.Sizes:
                w.Write(q.Folders.Length);
                foreach (string f in q.Folders) w.Write(f);
                break;
        }
    });

    /// <exception cref="InvalidDataException">It is not a question.</exception>
    public static Question ReadQuestion(byte[] body) => Parse(body, r =>
    {
        var ask = (Ask)r.ReadByte();
        switch (ask)
        {
            case Ask.Status: return new Question(ask, Wait: r.ReadBoolean());
            case Ask.Search:
            {
                string drive = Text(r, 3);
                if (drive.Length != 3 || !char.IsAsciiLetterUpper(drive[0]) || drive[1..] != @":\") throw new InvalidDataException();
                var words = new string[Within(r.ReadByte(), 1, MostWords)];
                for (int i = 0; i < words.Length; i++) if ((words[i] = Text(r, LongestWord)).Length == 0) throw new InvalidDataException();
                return new Question(ask, Drive: drive, Words: words, Most: Within(r.ReadInt32(), 1, MostHits));
            }
            case Ask.Sizes:
            {
                var folders = new string[Within(r.ReadInt32(), 0, MostFolders)];
                for (int i = 0; i < folders.Length; i++) folders[i] = Text(r, LongestPath);
                return new Question(ask, Folders: folders);
            }
            default: throw new InvalidDataException();
        }
    });

    // ---------------------------------------------------------------- answers
    public static byte[] WriteStatus(IReadOnlyList<Drive> drives) => Frame(w =>
    {
        w.Write(Version);
        w.Write(drives.Count);
        foreach (var d in drives) { w.Write(d.Root); w.Write(d.Ready); w.Write(d.Names); }
    });

    /// <summary>The drives, or null when the service speaks another version.</summary>
    public static Drive[] ReadStatus(byte[] body) => Parse(body, r =>
    {
        if (r.ReadInt32() != Version) return null;
        var drives = new Drive[Within(r.ReadInt32(), 0, 26)];
        for (int i = 0; i < drives.Length; i++) drives[i] = new Drive(Text(r, 3), r.ReadBoolean(), r.ReadInt32());
        return drives;
    }, all: false);

    public static byte[] WriteHits(IReadOnlyList<FileHit> hits) => Frame(w =>
    {
        w.Write(hits.Count);
        foreach (var h in hits) { w.Write(h.Path); w.Write(h.Folder); w.Write(h.Score); }
    });

    public static List<FileHit> ReadHits(byte[] body) => Parse(body, r =>
    {
        int count = Within(r.ReadInt32(), 0, MostHits);
        var hits = new List<FileHit>(count);
        for (int i = 0; i < count; i++) hits.Add(new FileHit(Text(r, LongestPath), r.ReadBoolean(), r.ReadDouble()));
        return hits;
    });

    /// <param name="sizes">In the order of the question; null for a folder it can't say.</param>
    public static byte[] WriteSizes(IReadOnlyList<Size?> sizes) => Frame(w =>
    {
        w.Write(sizes.Count);
        foreach (var s in sizes)
        {
            w.Write(s != null);
            if (s is not { } n) continue;
            w.Write(n.Bytes);
            w.Write(n.Online);
            w.Write(n.Partial);
        }
    });

    public static Size?[] ReadSizes(byte[] body) => Parse(body, r =>
    {
        var sizes = new Size?[Within(r.ReadInt32(), 0, MostFolders)];
        for (int i = 0; i < sizes.Length; i++) if (r.ReadBoolean()) sizes[i] = new Size(r.ReadInt64(), r.ReadInt64(), r.ReadBoolean());
        return sizes;
    });

    // ---------------------------------------------------------------- the pipe
    public static async Task<byte[]> Receive(Stream from, int longest, CancellationToken stop)
    {
        var size = new byte[4];
        await from.ReadExactlyAsync(size, stop).ConfigureAwait(false);
        var body = new byte[Within(BitConverter.ToInt32(size), 1, longest)];
        await from.ReadExactlyAsync(body, stop).ConfigureAwait(false);
        return body;
    }

    // ---------------------------------------------------------------- parts
    private static byte[] Frame(Action<BinaryWriter> write)
    {
        var all = new MemoryStream();
        using var w = new BinaryWriter(all, Encoding.UTF8);
        w.Write(0);
        write(w);
        w.Flush();
        all.Position = 0;
        w.Write((int)all.Length - 4);
        w.Flush();
        return all.ToArray();
    }

    private static T Parse<T>(byte[] body, Func<BinaryReader, T> read, bool all = true)
    {
        using var r = new BinaryReader(new MemoryStream(body, writable: false), Encoding.UTF8);
        try
        {
            var value = read(r);
            return all && r.BaseStream.Position != body.Length ? throw new InvalidDataException() : value;
        }
        catch (Exception ex) when (ex is EndOfStreamException or FormatException or ArgumentException or IOException) { throw new InvalidDataException(null, ex); }
    }

    private static int Within(int n, int from, int to) => n >= from && n <= to ? n : throw new InvalidDataException();
    private static string Text(BinaryReader r, int longest) => r.ReadString() is var s && s.Length <= longest && !s.Contains('\0') ? s : throw new InvalidDataException();
}

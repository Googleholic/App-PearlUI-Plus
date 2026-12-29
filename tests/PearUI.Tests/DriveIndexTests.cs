using System.Buffers.Binary;
using System.Text;
using PearUI.Index;
using PearUI.Launcher;
using Xunit;

namespace PearUI.Tests;

/// <summary>What the drive index service makes of a file table, of changes, and of what is said to it over the pipe.</summary>
public class DriveIndexTests
{
    // ---------------------------------------------------------------- a record, byte by byte
    private static byte[] Attribute(uint type, byte[] value)
    {
        var a = new byte[(24 + value.Length + 7) & ~7];
        BinaryPrimitives.WriteUInt32LittleEndian(a, type);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(4), a.Length);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(16), value.Length);
        a[20] = 24;
        value.CopyTo(a, 24);
        return a;
    }

    private static byte[] Name(uint parent, string name, byte kind = 1)
    {
        var v = new byte[66 + name.Length * 2];
        BinaryPrimitives.WriteUInt32LittleEndian(v, parent);
        v[6] = 3;   // how often the folder's number was used before
        v[64] = (byte)name.Length;
        v[65] = kind;
        Encoding.Unicode.GetBytes(name).CopyTo(v, 66);
        return Attribute(0x30, v);
    }

    private static byte[] Standard(uint attributes)
    {
        var v = new byte[48];
        BinaryPrimitives.WriteInt64LittleEndian(v.AsSpan(8), new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc());
        BinaryPrimitives.WriteUInt32LittleEndian(v.AsSpan(32), attributes);
        return Attribute(0x10, v);
    }

    private static byte[] FarData(long size, byte[] runs)
    {
        var a = new byte[(64 + runs.Length + 7) & ~7];
        BinaryPrimitives.WriteUInt32LittleEndian(a, 0x80);
        BinaryPrimitives.WriteInt32LittleEndian(a.AsSpan(4), a.Length);
        a[8] = 1;
        a[32] = 64;
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(40), (size + 4095) & ~4095L);
        BinaryPrimitives.WriteInt64LittleEndian(a.AsSpan(48), size);
        runs.CopyTo(a, 64);
        return a;
    }

    /// <summary>As it is on the disk: the last two bytes of every 512 kept elsewhere.</summary>
    private static byte[] Record(bool folder, params byte[][] attributes)
    {
        var r = new byte[1024];
        "FILE"u8.CopyTo(r);
        r[4] = 48;
        r[6] = 3;
        r[16] = 7;
        r[20] = 56;
        r[22] = (byte)(folder ? 3 : 1);
        int at = 56;
        foreach (var a in attributes) { a.CopyTo(r, at); at += a.Length; }
        BinaryPrimitives.WriteUInt32LittleEndian(r.AsSpan(at), 0xFFFFFFFF);
        BinaryPrimitives.WriteInt32LittleEndian(r.AsSpan(24), at + 8);
        r[48] = 0xAB;
        for (int i = 1; i <= 2; i++)
        {
            r.AsSpan(i * 512 - 2, 2).CopyTo(r.AsSpan(48 + i * 2));
            r[i * 512 - 2] = 0xAB;
            r[i * 512 - 1] = 0;
        }
        return r;
    }

    [Fact]
    public void A_record_is_read()
    {
        var r = Record(false, Standard(0x20), Name(40, "LONGNA~1.TXT", 2), Name(40, "Long name.txt"), Name(41, "Other name.txt"), FarData(5_000_000_000, new byte[] { 0x21, 0x10, 0x00, 0x10, 0x11, 0x08, 0xF0, 0 }));
        Assert.True(MftRecord.Mend(r));
        var e = new MftEntry();
        e.Clear(100);
        MftRecord.Read(r, e);
        Assert.Equal(new[] { (40u, "Long name.txt"), (41u, "Other name.txt") }, e.Names);
        Assert.Equal((5_000_000_000, false, false, (ushort)7), (e.Size, e.Folder, e.Online, e.Sequence));
        Assert.Equal(new DateTime(2026, 5, 1), DateTime.FromFileTimeUtc(e.Modified));
        var runs = new List<(long, long, long)>();
        MftRecord.Runs(r, 0x80, runs);
        Assert.Equal(new[] { (0L, 0x1000L, 16L), (16L, 0x0FF0L, 8L) }, runs);   // the second is 16 before the first
    }

    [Fact]
    public void Links_and_the_cloud_are_told_apart()
    {
        MftEntry Of(bool folder, uint attributes, uint tag)
        {
            var r = Record(folder, Standard(attributes), Name(5, "x"), Attribute(0xC0, BitConverter.GetBytes(tag)));
            Assert.True(MftRecord.Mend(r));
            var e = new MftEntry();
            e.Clear(100);
            MftRecord.Read(r, e);
            return e;
        }
        Assert.True(Of(true, 0x400, 0xA0000003).IsLink);
        Assert.False(Of(true, 0x400, 0x9000301A).IsLink);
        Assert.True(Of(true, 0x40400, 0x9000301A).Far);
        Assert.True(Of(false, 0x400400, 0x9000301A).Online);
        Assert.True(Of(false, 6, 0).Secret);
    }

    [Fact]
    public void Nonsense_is_never_more_than_nonsense()
    {
        var good = Record(false, Standard(0x20), Attribute(0x20, new byte[64]), Name(40, "Long name.txt"), FarData(5_000_000, new byte[] { 0x21, 0x10, 0x00, 0x10, 0 }));
        var random = new Random(4);
        for (int i = 0; i < 50_000; i++)
        {
            var r = (byte[])good.Clone();
            for (int n = random.Next(1, 12); n > 0; n--) r[random.Next(4, random.Next(2) == 0 ? 400 : 1024)] = (byte)random.Next(256);
            MftRecord.Mend(r);   // whatever it says: what comes from Windows itself is not mended
            var e = new MftEntry();
            e.Clear(100);
            MftRecord.Read(r, e);
            MftRecord.Runs(r, 0x80, new());
        }
        var torn = Record(false, Standard(0));
        torn[1022] ^= 1;
        Assert.False(MftRecord.Mend(torn));
    }

    // ---------------------------------------------------------------- a drive that is made up
    private sealed class Pretend : IRecords
    {
        public readonly Dictionary<uint, MftEntry> All = new();
        public MftEntry Read(uint record) => All.GetValueOrDefault(record);
        public IReadOnlyList<uint> Inside(uint folder) => All.Values.Where(e => e.Names.Any(n => n.Parent == folder)).Select(e => e.Record).ToList();

        public MftEntry Put(uint record, bool folder, long size, params (uint, string)[] names)
        {
            var e = new MftEntry();
            e.Clear(record);
            (e.Folder, e.Size, e.HasSize, e.Modified) = (folder, size, !folder, DateTime.UtcNow.ToFileTimeUtc());
            e.Names.AddRange(names);
            return All[record] = e;
        }

        public DriveIndex Index()
        {
            var look = new FirstLook(64);
            var root = new MftEntry();
            root.Clear(5);
            root.Folder = true;
            root.Names.Add((5, "."));
            look.Add(5, true, root);
            foreach (var e in All.Values) look.Add(e.Record, true, e);
            return new DriveIndex(@"Q:\", look, this);
        }

        public IEnumerable<string> Paths()
        {
            IEnumerable<string> Of(uint r) => r == 5 ? new[] { "Q:" } : All.TryGetValue(r, out var e) ? e.Names.SelectMany(n => Of(n.Parent).Select(p => p + "\\" + n.Name)) : Array.Empty<string>();
            return All.Keys.SelectMany(Of);
        }

        public long SizeOf(uint folder) => All.Values.Where(e => !e.Folder).Sum(e => e.Names.Sum(n => Under(n.Parent, folder) ? e.Size : 0));
        public bool Under(uint r, uint folder)
        {
            for (; ; r = All[r].Names[0].Parent) { if (r == folder) return true; if (r == 5 || !All.ContainsKey(r)) return false; }
        }
    }

    private static string[] Find(DriveIndex i, string word) => i.Search(new[] { word }, 100_000, default).Select(h => h.Path).Order(StringComparer.Ordinal).ToArray();

    [Fact]
    public void Names_and_sizes_come_from_the_table()
    {
        var d = new Pretend();
        d.Put(30, true, 0, (5, "Plans"));
        d.Put(31, true, 0, (30, "Deep"));
        d.Put(32, false, 100, (31, "plan a.pdf"));
        d.Put(33, false, 7, (30, "plan b.pdf"), (31, "plan b again.pdf"));
        d.Put(34, true, 0, (5, "node_modules"));
        d.Put(35, false, 1000, (34, "plan hidden.js"));
        var i = d.Index();
        Assert.Equal(new[] { @"Q:\Plans", @"Q:\Plans\Deep\plan a.pdf", @"Q:\Plans\Deep\plan b again.pdf", @"Q:\Plans\plan b.pdf" }, Find(i, "plan"));
        Assert.Equal(114, i.In(30).Value.Size);
        Assert.Equal(107, i.In(31).Value.Size);
        Assert.Equal(1000, i.In(34).Value.Size);   // not searched, but it takes up room
        Assert.Equal(1114, i.In(5).Value.Size);
        Assert.Null(i.In(32));
        Assert.Null(i.In(9999));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void After_any_changes_it_is_as_if_read_anew(int seed)
    {
        var random = new Random(seed);
        var d = new Pretend();
        uint next = 30;
        var changes = new List<Change>();
        uint Folder() { var f = d.All.Values.Where(e => e.Folder).Select(e => e.Record).Append(5u).ToList(); return f[random.Next(f.Count)]; }
        void Step()
        {
            var some = d.All.Values.Skip(random.Next(Math.Max(1, d.All.Count))).FirstOrDefault();
            switch (random.Next(some == null ? 1 : 7))
            {
                case 0 or 1 or 2:
                {
                    uint r = random.Next(5) == 0 && Enumerable.Range(24, 200).Select(n => (uint)n).FirstOrDefault(n => !d.All.ContainsKey(n)) is var free and > 0 ? free : next++ + 200;   // numbers are used again
                    var (to, name) = (Folder(), $"plan {random.Next(100_000)}");
                    d.Put(r, random.Next(3) == 0, random.Next(1000), (to, name));
                    changes.Add(new(r, to, Change.Created, name));
                    break;
                }
                case 3:   // into another folder, or only another name
                {
                    var (from, name) = some.Names[0];
                    uint to = Folder();
                    if (some.Folder && d.Under(to, some.Record)) return;
                    string called = $"plan {random.Next(100_000)}";
                    some.Names[0] = (to, called);
                    changes.Add(new(some.Record, from, Change.OldName, name));
                    changes.Add(new(some.Record, to, Change.NewName, called));
                    break;
                }
                case 4:
                    if (some.Folder) return;
                    some.Size = random.Next(5000);
                    changes.Add(new(some.Record, some.Names[0].Parent, Change.Extended | Change.Closed, some.Names[0].Name));
                    break;
                case 5:   // a second name, or one less
                    if (some.Folder) return;
                    if (some.Names.Count > 1)
                    {
                        var (from, name) = some.Names[1];
                        some.Names.RemoveAt(1);
                        changes.Add(new(some.Record, from, Change.HardLink, name));
                    }
                    else
                    {
                        some.Names.Add((Folder(), $"plan {random.Next(100_000)}"));
                        changes.Add(new(some.Record, some.Names[1].Parent, Change.HardLink, some.Names[1].Name));
                    }
                    break;
                case 6:
                    if (d.Inside(some.Record).Count > 0) return;
                    d.All.Remove(some.Record);
                    foreach (var (from, name) in some.Names) changes.Add(new(some.Record, from, Change.Deleted | Change.Closed, name));
                    break;
            }
        }
        for (int n = 0; n < 300; n++) Step();
        changes.Clear();
        var index = d.Index();
        for (int round = 0; round < 60; round++)
        {
            for (int n = random.Next(1, 40); n > 0; n--) Step();
            index.Apply(changes);
            if (random.Next(4) == 0) index.Apply(changes);   // told twice
            changes.Clear();
            Assert.Equal(d.Paths().Order(StringComparer.Ordinal), Find(index, "plan"));
            foreach (var f in d.All.Values.Where(e => e.Folder)) Assert.Equal(d.SizeOf(f.Record), index.In(f.Record).Value.Size);
            Assert.Equal(d.SizeOf(5), index.In(5).Value.Size);
        }
    }

    // ---------------------------------------------------------------- the pipe
    private static byte[] Body(byte[] framed)
    {
        Assert.Equal(framed.Length - 4, BitConverter.ToInt32(framed));
        return IndexProtocol.Receive(new MemoryStream(framed), 1 << 20, default).Result;
    }

    [Fact]
    public void Questions_and_answers_come_across()
    {
        var q = IndexProtocol.ReadQuestion(Body(IndexProtocol.Write(new(IndexProtocol.Ask.Search, Drive: @"C:\", Words: new[] { "één", "b" }, Most: 9))));
        Assert.Equal((@"C:\", 9, "één b"), (q.Drive, q.Most, string.Join(' ', q.Words)));
        Assert.True(IndexProtocol.ReadQuestion(Body(IndexProtocol.Write(new(IndexProtocol.Ask.Status, Wait: true)))).Wait);
        Assert.Equal(new[] { @"C:\a", @"D:\" }, IndexProtocol.ReadQuestion(Body(IndexProtocol.Write(new(IndexProtocol.Ask.Sizes, Folders: new[] { @"C:\a", @"D:\" })))).Folders);

        var drives = new[] { new IndexProtocol.Drive(@"C:\", true, 5), new IndexProtocol.Drive(@"D:\", false, 0) };
        Assert.Equal(drives, IndexProtocol.ReadStatus(Body(IndexProtocol.WriteStatus(drives))));
        var hits = new List<FileHit> { new(@"C:\x", true, 1.5) };
        Assert.Equal(hits, IndexProtocol.ReadHits(Body(IndexProtocol.WriteHits(hits))));
        var sizes = new IndexProtocol.Size?[] { null, new(1, 2, true) };
        Assert.Equal(sizes, IndexProtocol.ReadSizes(Body(IndexProtocol.WriteSizes(sizes))));
    }

    [Fact]
    public void What_is_no_question_is_refused()
    {
        void Refused(byte[] body) => Assert.Throws<InvalidDataException>(() => IndexProtocol.ReadQuestion(body));
        Refused(Array.Empty<byte>());
        Refused(new byte[] { 9 });
        Refused(new byte[] { 1, 0, 0 });                              // more than a question
        Refused(new byte[] { 3, 0xFF, 0xFF, 0xFF, 0x7F });            // two thousand million folders
        Refused(new byte[] { 3, 1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0x7F }); // a path that long
        foreach (string drive in new[] { @"\\s", "c:\\", "C:/", "" })
            Refused(IndexProtocol.Write(new(IndexProtocol.Ask.Search, Drive: drive, Words: new[] { "a" }, Most: 1))[4..]);
        Refused(IndexProtocol.Write(new(IndexProtocol.Ask.Search, Drive: @"C:\", Words: Array.Empty<string>(), Most: 1))[4..]);
        Refused(IndexProtocol.Write(new(IndexProtocol.Ask.Search, Drive: @"C:\", Words: new[] { "a" }, Most: 100_000))[4..]);
        Assert.Throws<InvalidDataException>(() => IndexProtocol.Receive(new MemoryStream(new byte[] { 0xFF, 0xFF, 0xFF, 0x7F, 1 }), IndexProtocol.LongestQuestion, default).GetAwaiter().GetResult());
        var random = new Random(5);
        for (int i = 0; i < 20_000; i++)
        {
            var body = new byte[random.Next(1, 60)];
            random.NextBytes(body);
            body[0] = (byte)random.Next(1, 4);
            try { IndexProtocol.ReadQuestion(body); } catch (InvalidDataException) { }
        }
    }
}

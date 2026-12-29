using System.Text;
using PearUI.Launcher;

namespace PearUI.Index;

/// <summary>Reads single records of a drive as they are now, and what is in a folder. The tests have one of their own.</summary>
internal interface IRecords
{
    /// <summary>Null when there is no file with this number (any more).</summary>
    MftEntry Read(uint record);
    /// <summary>The numbers of what is in a folder.</summary>
    IReadOnlyList<uint> Inside(uint folder);
}

/// <summary>Everything read from the file table, before it is put in order. Only there while a drive is gone through.</summary>
internal sealed class FirstLook(int records)
{
    private const int Page = 1 << 22;

    [Flags] private enum Is : byte { There = 1, Folder = 2, Link = 4, Secret = 8, Online = 16, Far = 32 }

    private Is[] _is = new Is[records];
    private ushort[] _day = new ushort[records];
    private long[] _size = new long[records];
    private readonly List<uint> _record = new(records), _parent = new(records);
    private readonly List<int> _at = new(records);   // in 1/1 bytes, page after page
    private readonly List<byte[]> _text = new();
    private int _used = Page;

    private static readonly DateTime DayZero = new(1990, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <param name="own">The number of the file; <paramref name="first"/>: this is its own record, not one that adds to it.</param>
    public void Add(uint own, bool first, MftEntry e)
    {
        if (own >= _is.Length)
        {
            int more = checked((int)(own + own / 8L + 1024));
            Array.Resize(ref _is, more);
            Array.Resize(ref _day, more);
            Array.Resize(ref _size, more);
        }
        if (first)
        {
            _is[own] |= Is.There | (e.Folder ? Is.Folder : 0) | (e.IsLink ? Is.Link : 0) | (e.Secret ? Is.Secret : 0) | (e.Far ? Is.Far : 0);
            _day[own] = Day(e.Modified);
        }
        if (e.HasSize)
        {
            _size[own] = e.Size;
            if (e.Online) _is[own] |= Is.Online;
        }
        foreach (var (parent, name) in e.Names)
        {
            int most = name.Length * 3 + 1;
            if (_used + most > Page) { _text.Add(new byte[Page]); _used = 0; }
            var page = _text[^1];
            _record.Add(own);
            _parent.Add(parent);
            _at.Add((_text.Count - 1) * Page + _used);
            _used += Encoding.UTF8.GetBytes(name, page.AsSpan(_used));
            page[_used++] = 0;
        }
    }

    public static ushort Day(long fileTime)
    {
        try { return (ushort)Math.Clamp((DateTime.FromFileTimeUtc(fileTime) - DayZero).TotalDays, 0, ushort.MaxValue); } catch (ArgumentOutOfRangeException) { return 0; }
    }

    private string Name(int entry)
    {
        var from = _text[_at[entry] / Page].AsSpan(_at[entry] % Page);
        return Encoding.UTF8.GetString(from[..from.IndexOf((byte)0)]);
    }

    /// <summary>The entries of every folder behind each other: those of folder f are Order[Start[f]..Start[f + 1]].</summary>
    private (int[] Start, int[] Order) ByFolder()
    {
        var start = new int[_is.Length + 1];
        foreach (uint p in _parent) if (p < _is.Length) start[p + 1]++;
        for (int i = 1; i < start.Length; i++) start[i] += start[i - 1];
        var next = start.AsSpan(0, start.Length - 1).ToArray();
        var order = new int[start[^1]];
        for (int e = 0; e < _parent.Count; e++) if (_parent[e] < _is.Length) order[next[_parent[e]]++] = e;
        return (start, order);
    }

    public SizeTree Sizes()
    {
        var tree = new SizeTree(_is.Length);
        // Which entries are of one file: nearly always one, one after the other in the table.
        var several = new Dictionary<uint, List<uint>>();
        var one = new uint[_is.Length];
        for (int e = 0; e < _record.Count; e++)
        {
            uint r = _record[e];
            if (one[r] == 0) one[r] = _parent[e];
            else if (several.TryGetValue(r, out var more)) more.Add(_parent[e]);
            else several[r] = new List<uint> { one[r], _parent[e] };
        }
        for (uint r = SizeTree.Root; r < _is.Length; r++)
        {
            if ((_is[r] & Is.There) == 0 || r != SizeTree.Root && r < DriveIndex.FirstFile) continue;
            var parents = several.TryGetValue(r, out var all) ? System.Runtime.InteropServices.CollectionsMarshal.AsSpan(all) : one[r] == 0 ? default : one.AsSpan((int)r, 1);
            tree.Put(r, (_is[r] & Is.Folder) != 0, _size[r], (_is[r] & Is.Online) != 0, (_is[r] & Is.Far) != 0, parents);
        }
        tree.AddUp();
        return tree;
    }

    public (FileIndexStore Store, Dictionary<uint, int> Folders) Names(string root, int most)
    {
        var store = new FileIndexStore(root, most);
        var folders = new Dictionary<uint, int> { [SizeTree.Root] = 0 };
        var (start, order) = ByFolder();
        var open = new Queue<(uint Record, int Id, string Name)>();
        open.Enqueue((SizeTree.Root, 0, ""));
        while (!store.Full && open.TryDequeue(out var here))
        {
            var inside = order.AsSpan(start[here.Record], start[here.Record + 1] - start[here.Record]).ToArray();
            var names = Array.ConvertAll(inside, Name);
            if (names.Contains("CACHEDIR.TAG")) continue;
            HashSet<string> beside = null;
            bool Beside(string name) => (beside ??= names.ToHashSet(StringComparer.OrdinalIgnoreCase)).Contains(name);
            var items = new List<(string Name, bool Folder, DateTime Changed, bool Closed, bool Unseen)>(names.Length);
            var of = new List<uint>(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                uint r = _record[inside[i]];
                var about = _is[r];
                if ((about & Is.There) == 0 || r < DriveIndex.FirstFile) continue;
                bool folder = (about & Is.Folder) != 0;
                if (FileNoise.Judge(names[i], folder, (about & Is.Secret) != 0, here.Name, Beside) is not { } look) continue;
                items.Add((names[i], folder, DayZero.AddDays(_day[r]), look.Closed || (about & (Is.Link | Is.Far)) != 0, look.Unseen));
                of.Add(r);
            }
            var ids = store.Add(here.Id, items);
            for (int i = 0; i < ids.Length; i++)
                if (ids[i] >= 0 && items[i].Folder && !items[i].Closed && folders.TryAdd(of[i], ids[i])) open.Enqueue((of[i], ids[i], items[i].Name));
        }
        store.Trim();
        return (store, folders);
    }
}

/// <summary>One change, as the drive's journal tells it.</summary>
internal readonly record struct Change(uint File, uint Folder, uint Reason, string Name)
{
    public const uint Extended = 0x2, Truncated = 0x4, Created = 0x100, Deleted = 0x200, OldName = 0x1000, NewName = 0x2000, Basics = 0x8000, HardLink = 0x10000, Reparse = 0x100000, Closed = 0x80000000;
    /// <summary>What Windows is asked to tell about.</summary>
    public const uint Wanted = Extended | Truncated | Created | Deleted | OldName | NewName | HardLink | Reparse | Closed;
    public const uint Moves = Created | Deleted | OldName | NewName | HardLink;
    /// <summary>It says something new about a size or a place. (Basics: an attribute; only looked at once the file is closed.)</summary>
    public bool Matters => (Reason & (Wanted & ~Closed | Basics)) != 0;
}

/// <summary>
/// What is known of one drive: its names, for search, and how much is in each folder. Changes come from one thread; questions from any.
/// Pure, so the tests can link it.
/// </summary>
internal sealed class DriveIndex
{
    /// <summary>The first records belong to NTFS itself.</summary>
    public const uint FirstFile = 24;
    private const int MostNames = 6_000_000, MostGone = 300_000;

    private readonly IRecords _records;
    private readonly SizeTree _sizes;
    private readonly FileIndexStore _names;
    private readonly Dictionary<uint, int> _folders;   // the folders search knows, by record

    public DriveIndex(string root, FirstLook first, IRecords records)
    {
        _records = records;
        _sizes = first.Sizes();
        (_names, _folders) = first.Names(root, MostNames);
    }

    public int Names => _names.Count;
    /// <summary>So much came and went that going through the drive again is better.</summary>
    public bool Worn => _names.Gone > MostGone;

    public List<FileHit> Search(IReadOnlyList<string> words, int most, CancellationToken stop) => _names.Search(words, most, DateTime.UtcNow, stop);
    public SizeTree.Sum? In(uint folder) { lock (_sizes) return _sizes.In(folder); }

    /// <summary>
    /// Takes in changes. A change only says where to look: what counts is what the drive says now, so it does no harm when one is told twice or late.
    /// </summary>
    public void Apply(IReadOnlyList<Change> changes)
    {
        var now = new Dictionary<uint, MftEntry>();
        MftEntry Now(uint record) => now.TryGetValue(record, out var e) ? e : now[record] = record < FirstFile ? null : _records.Read(record);

        foreach (var c in changes) if (c.File >= FirstFile && c.Matters) Now(c.File);
        lock (_sizes)
            foreach (var (record, e) in now)
            {
                if (e == null) { _sizes.Remove(record); continue; }
                var parents = new uint[e.Names.Count];
                for (int i = 0; i < parents.Length; i++) parents[i] = e.Names[i].Parent;
                _sizes.Set(record, e.Folder, e.Size, e.Online, e.Far, parents);
            }

        foreach (var c in changes)
        {
            if (c.File < FirstFile || (c.Reason & Change.Moves) == 0 || !_folders.TryGetValue(c.Folder, out int folder)) continue;
            var e = Now(c.File);
            bool there = e != null && (e.Names.Contains((c.Folder, c.Name)) || e.MoreIsFar && (c.Reason & (Change.Created | Change.NewName)) != 0 && (c.Reason & Change.Deleted) == 0);
            if (there) Here(c.File, e, folder, c.Name, moved: (c.Reason & Change.NewName) != 0);
            else Gone(c.File, folder, c.Name);
        }

        void Gone(uint record, int folder, string name)
        {
            int id = _names.FindIn(folder, name);
            if (id <= 0) return;
            _names.Remove(id);
            if (_folders.TryGetValue(record, out int known) && known == id) _folders.Remove(record);
        }

        void Here(uint record, MftEntry e, int folder, string name, bool moved)
        {
            int was = _names.FindIn(folder, name);
            if (was > 0)
            {
                if (!e.Folder || _folders.TryGetValue(record, out int known) && known == was) return;
                _names.Remove(was);
            }
            int id = Put(record, e, folder, name);
            if (id <= 0 || !moved) return;
            // A folder that came from elsewhere brings everything in it.
            var open = new Queue<uint>();
            open.Enqueue(record);
            while (open.TryDequeue(out uint at))
            {
                if (!_folders.TryGetValue(at, out int into)) continue;
                foreach (uint child in _records.Inside(at))
                {
                    if (Now(child) is not { } c) continue;
                    foreach (var (parent, called) in c.Names)
                        if (parent == at && _names.FindIn(into, called) <= 0 && Put(child, c, into, called) > 0) open.Enqueue(child);
                }
            }
        }

        // Its number when it is a folder to go into; otherwise 0.
        int Put(uint record, MftEntry e, int folder, string name)
        {
            if (FileNoise.Judge(name, e.Folder, e.Secret, _names.NameOf(folder), n => _names.FindIn(folder, n) > 0) is not { } look) return 0;
            bool closed = look.Closed || e.IsLink || e.Far;
            int id = _names.Add(folder, new[] { (name, e.Folder, DateTime.UtcNow, closed, look.Unseen) })[0];
            if (id <= 0 || !e.Folder || closed) return 0;
            _folders[record] = id;
            return id;
        }
    }
}

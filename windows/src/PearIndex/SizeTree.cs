using System.Runtime.InteropServices;

namespace PearUI.Index;

/// <summary>
/// How much is in every folder of a drive, always up to date. Per record of the file table it keeps where the file is and how big, which is all it
/// takes to put a change right in the folders above. Not safe for several threads at once. Pure, so the tests can link it.
/// </summary>
internal sealed class SizeTree
{
    /// <param name="Online">The part of <paramref name="Size"/> that is only in the cloud. <paramref name="Far"/>: folders whose list is.</param>
    public readonly record struct Sum(long Size, long Online, int Far)
    {
        public static Sum operator +(Sum a, Sum b) => new(a.Size + b.Size, a.Online + b.Online, a.Far + b.Far);
        public static Sum operator -(Sum a) => new(-a.Size, -a.Online, -a.Far);
    }

    [Flags]
    private enum Is : byte { There = 1, Folder = 2, Online = 4, Far = 8, Many = 16 }

    public const uint Root = 5;   // the drive itself
    private const int Deepest = 4096;

    private uint[] _parent;
    private long[] _size;
    private Is[] _is;
    private readonly Dictionary<uint, uint[]> _also = new();   // hard links: every folder the file is in
    private readonly Dictionary<uint, Sum> _sums = new();      // what is in a folder; also of one that is not known yet, or not any more

    public SizeTree(int records) => (_parent, _size, _is) = (new uint[records], new long[records], new Is[records]);

    public int Records => _parent.Length;
    public bool IsFolder(uint record) => record < _is.Length && (_is[record] & (Is.There | Is.Folder)) == (Is.There | Is.Folder);
    public Sum? In(uint folder) => IsFolder(folder) ? _sums.GetValueOrDefault(folder) : null;

    // ---------------------------------------------------------------- all at once
    /// <summary>Puts a record in without counting it. When all are in: <see cref="AddUp"/>.</summary>
    public void Put(uint record, bool folder, long size, bool online, bool far, ReadOnlySpan<uint> parents)
    {
        Room(record);
        Is about = Is.There | (folder ? Is.Folder : 0) | (online ? Is.Online : 0) | (far ? Is.Far : 0);
        _size[record] = folder ? 0 : size;
        _parent[record] = parents.Length > 0 ? parents[0] : 0;
        if (parents.Length > 1) { about |= Is.Many; _also[record] = parents.ToArray(); } else _also.Remove(record);
        _is[record] = about;
    }

    /// <summary>Works out every folder: from the ones with no folders in them upwards.</summary>
    public void AddUp()
    {
        _sums.Clear();
        var open = new int[_parent.Length];   // folders in it that are not counted yet
        for (uint r = 0; r < _parent.Length; r++)
        {
            if ((_is[r] & Is.There) == 0) continue;
            if ((_is[r] & Is.Folder) != 0)
            {
                if (r != Root && _parent[r] < open.Length) open[_parent[r]]++;
                Own(r, new Sum(0, 0, (_is[r] & Is.Far) != 0 ? 1 : 0));
            }
            else foreach (uint p in ParentsOf(r)) Own(p, OfFile(r));
        }
        var ready = new Stack<uint>();
        for (uint r = 0; r < _parent.Length; r++) if (IsFolder(r) && open[r] == 0) ready.Push(r);
        while (ready.TryPop(out uint r))
        {
            if (r == Root) continue;
            uint p = _parent[r];
            Own(p, _sums.GetValueOrDefault(r));
            if (p < open.Length && --open[p] == 0 && IsFolder(p)) ready.Push(p);
        }
    }

    // ---------------------------------------------------------------- one change
    /// <summary>What a record says now, whatever it said before.</summary>
    public void Set(uint record, bool folder, long size, bool online, bool far, ReadOnlySpan<uint> parents)
    {
        if (record == Root) return;
        // A folder cannot be in itself. While one change is seen before another it can look as if: then it is nowhere, until the other comes.
        if (folder && parents.Length > 0 && Inside(parents[0], record)) parents = default;
        if (record < _is.Length && (_is[record] & Is.There) != 0)
        {
            bool same = (_is[record] & Is.Folder) != 0 == folder && (_is[record] & Is.Online) != 0 == online && (_is[record] & Is.Far) != 0 == far
                        && (folder || _size[record] == size) && ParentsOf(record).SequenceEqual(parents);
            if (same) return;
            Remove(record);
        }
        Put(record, folder, size, online, far, parents);
        if (folder)
        {
            if (far) Own(record, new Sum(0, 0, 1));
            if (parents.Length > 0) Up(parents[0], _sums.GetValueOrDefault(record));
        }
        else foreach (uint p in parents) Up(p, OfFile(record));
    }

    public void Remove(uint record)
    {
        if (record == Root || record >= _is.Length || (_is[record] & Is.There) == 0) return;
        if ((_is[record] & Is.Folder) != 0)
        {
            Up(_parent[record], -_sums.GetValueOrDefault(record));
            if ((_is[record] & Is.Far) != 0) Own(record, new Sum(0, 0, -1));   // what is still in it stays, for the folder's return under another name
        }
        else foreach (uint p in ParentsOf(record)) Up(p, -OfFile(record));
        _also.Remove(record);
        _is[record] = 0;
        _size[record] = 0;
        _parent[record] = 0;
    }

    // ---------------------------------------------------------------- parts
    private Sum OfFile(uint record) => new(_size[record], (_is[record] & Is.Online) != 0 ? _size[record] : 0, 0);

    private ReadOnlySpan<uint> ParentsOf(uint record) =>
        (_is[record] & Is.Many) != 0 ? _also[record] : _parent[record] != 0 ? new ReadOnlySpan<uint>(in _parent[record]) : default;

    private void Own(uint folder, Sum change)
    {
        if (change == default) return;
        ref var sum = ref CollectionsMarshal.GetValueRefOrAddDefault(_sums, folder, out _);
        sum += change;
        if (sum == default) _sums.Remove(folder);
    }

    private void Up(uint folder, Sum change)
    {
        if (change == default) return;
        for (int i = 0; i < Deepest; i++)
        {
            Own(folder, change);
            if (folder == Root || !IsFolder(folder) || _parent[folder] == 0) return;
            folder = _parent[folder];
        }
    }

    private bool Inside(uint folder, uint of)
    {
        for (int i = 0; i < Deepest && folder != 0; i++)
        {
            if (folder == of) return true;
            if (folder == Root || !IsFolder(folder)) return false;
            folder = _parent[folder];
        }
        return false;
    }

    private void Room(uint record)
    {
        if (record < _parent.Length) return;
        int more = checked((int)Math.Max(record + 1L, _parent.Length + _parent.Length / 8L + 1024));
        Array.Resize(ref _parent, more);
        Array.Resize(ref _size, more);
        Array.Resize(ref _is, more);
    }
}

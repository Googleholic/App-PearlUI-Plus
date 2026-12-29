using System.Buffers.Binary;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace PearUI.Index;

/// <summary>An NTFS drive, opened to read its file table and its journal. Nothing here writes to a file.</summary>
internal sealed unsafe class Volume : IRecords, IDisposable
{
    private const uint GetVolumeData = 0x90064, GetFileRecord = 0x90068, QueryJournal = 0x900F4, ReadJournal = 0x900BB, CreateJournal = 0x900E7, StorageQuery = 0x2D1400;
    private const int NotActive = 1179, Deleted = 1181, DeleteInProgress = 1178;
    private const int Chunk = 4 << 20;
    /// <summary>What Windows had not written to the table yet when it was read, it told about shortly before: that much of the journal is read again.</summary>
    private const long Before = 8 << 20;

    private readonly SafeFileHandle _drive;
    private readonly int _record, _cluster;
    private readonly long _tableLength, _tableAt;
    private readonly byte[] _answer;

    public string Root { get; }
    /// <summary>\\?\GLOBALROOT\Device\HarddiskVolume3\ : the drive itself, whatever a user has made its letter mean.</summary>
    public string Device { get; }
    public uint Serial { get; }

    private Volume(string root, string device, SafeFileHandle drive)
    {
        (Root, Device, _drive) = (root, device, drive);
        var data = new byte[96];
        if (Control(_drive, GetVolumeData, default, data) < 96) throw new IOException();
        Serial = BinaryPrimitives.ReadUInt32LittleEndian(data);
        _cluster = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(44));
        _record = BinaryPrimitives.ReadInt32LittleEndian(data.AsSpan(48));
        _tableLength = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(56));
        _tableAt = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(64));
        if (_record is < 512 or > 65536 || _cluster is < 512 or > 2 << 20) throw new IOException();
        _answer = new byte[_record + 16];
    }

    /// <summary>The drives that are always there. One on USB is not: holding it open would keep it from being ejected.</summary>
    public static List<string> Fixed()
    {
        var roots = new List<string>();
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                if (d.DriveType != DriveType.Fixed || !d.IsReady || d.DriveFormat != "NTFS") continue;
                using var h = Open(@"\\.\" + d.Name[..2], 0);
                var about = new byte[1024];
                if (Control(h, StorageQuery, new byte[12], about) < 32 || about[10] != 0) continue;
                if (BinaryPrimitives.ReadInt32LittleEndian(about.AsSpan(28)) is 4 or 7 or 9 or 12 or 13 or 14 or 15) continue;   // FireWire, USB, iSCSI, SD, MMC, virtual
                roots.Add(d.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception) { }
        }
        return roots;
    }

    public static Volume Of(string root)
    {
        var name = new char[1024];
        uint n;
        fixed (char* p = name) n = QueryDosDeviceW(root[..2], p, (uint)name.Length);
        if (n == 0) throw new Win32Exception();
        string device = @"\\?\GLOBALROOT" + new string(name, 0, Array.IndexOf(name, '\0')) + "\\";
        var h = Open(@"\\.\" + root[..2], 0x80000000);
        try { return new Volume(root, device, h); } catch { h.Dispose(); throw; }
    }

    // ---------------------------------------------------------------- the whole table
    public FirstLook ReadTable(CancellationToken stop)
    {
        var first = Buffer(_record);
        ReadAt(_tableAt * _cluster, first);
        if (!MftRecord.Mend(first)) throw new IOException();
        var runs = new List<(long First, long At, long Count)>();
        MftRecord.Runs(first, 0x80, runs);
        var own = new MftEntry();
        own.Clear(0);
        MftRecord.Read(first, own);
        if (own.MoreIsFar) FarParts(first, own);
        foreach (uint more in own.More) if (Raw(more) is { } r) MftRecord.Runs(r, 0x80, runs);
        runs.Sort();
        long next = 0;
        foreach (var r in runs) { if (r.First != next) throw new IOException(); next += r.Count; }
        long records = _tableLength / _record;
        if (next * _cluster < _tableLength || records > int.MaxValue) throw new IOException();

        var look = new FirstLook((int)records);
        var e = new MftEntry();
        var buffer = Buffer(Chunk);
        int left = 0;   // of a record that is cut in two by the end of a part
        uint record = 0;
        foreach (var (_, at, count) in runs)
            for (long done = 0, all = count * _cluster; done < all && record < records;)
            {
                stop.ThrowIfCancellationRequested();
                int now = (int)Math.Min(all - done, (Chunk - left) / _cluster * (long)_cluster);
                ReadAt(at * _cluster + done, buffer.AsSpan(left, now));
                done += now;
                int have = left + now, used = 0;
                for (; used + _record <= have && record < records; used += _record, record++)
                {
                    var one = buffer.AsSpan(used, _record);
                    if (!MftRecord.InUse(one) || !MftRecord.Mend(one)) continue;
                    e.Clear(record);
                    MftRecord.Read(one, e);
                    uint of = MftRecord.BaseOf(one);
                    look.Add(of == 0 ? record : of, of == 0, e);
                }
                left = have - used;
                buffer.AsSpan(used, left).CopyTo(buffer);
            }
        return look;
    }

    // ---------------------------------------------------------------- one record
    public MftEntry Read(uint record)
    {
        if (Raw(record) is not { } raw || MftRecord.BaseOf(raw) != 0) return null;
        var e = new MftEntry();
        e.Clear(record);
        MftRecord.Read(raw, e);
        if (e.More.Count == 0 && !e.MoreIsFar) return e;
        // It goes on in other records, which can't be relied on to be told one by one: Windows puts it together. (Not for folders: they have one name.)
        if (!e.Folder && Whole(_drive, record | (ulong)e.Sequence << 48, e)) return e;
        if (e.MoreIsFar) try { FarParts(raw, e); } catch (IOException) { }
        foreach (uint more in e.More) if (Raw(more) is { } r && MftRecord.BaseOf(r) == record) MftRecord.Read(r, e);
        return e;
    }

    /// <summary>Asks Windows for all names and the size of a file. False when it can't be opened; then nothing has changed.</summary>
    /// <param name="hint">Anything open on the drive.</param>
    internal static bool Whole(SafeFileHandle hint, ulong id, MftEntry e)
    {
        var which = stackalloc ulong[3] { 24, id, 0 };
        using var h = OpenFileById(hint, which, 0x80 /* only what is said about it */, 7, 0, 0x02000000 | 0x00200000);
        var size = stackalloc long[3];   // allocated, size, then the number of links and two marks
        if (h.IsInvalid || !GetFileInformationByHandleEx(h, 1 /* FileStandardInfo */, size, 24)) return false;
        for (int room = 16 << 10; room <= 4 << 20; room *= 4)
        {
            var buffer = new byte[room];
            var status = stackalloc nint[2];
            int result;
            fixed (byte* p = buffer) result = NtQueryInformationFile(h, status, p, (uint)room, 46 /* FileHardLinkInformation */);
            if (result is unchecked((int)0x80000005) or unchecked((int)0xC0000023) or unchecked((int)0xC0000004)) continue;   // more room
            if (result != 0) return false;
            var names = new List<(uint Parent, string Name)>();
            int count = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(4));
            for (int at = 8; count > 0 && at + 20 <= room; count--)
            {
                int letters = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at + 16));
                if (letters < 0 || letters > (room - at - 20) / 2) return false;
                names.Add((BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(at + 8)), new string(MemoryMarshal.Cast<byte, char>(buffer.AsSpan(at + 20, letters * 2)))));
                int step = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at));
                if (step <= 0) break;
                at += step;
            }
            if (names.Count == 0) return false;
            e.Names.Clear();
            e.Names.AddRange(names);
            (e.Size, e.Allocated, e.HasSize, e.Sparse) = (size[1], size[0], true, (e.Attributes & 0x200) != 0);
            return true;
        }
        return false;
    }

    /// <summary>As Windows has it now, with what is not on the disk yet. Null when it is not in use.</summary>
    private byte[] Raw(uint record)
    {
        var ask = new byte[8];
        BinaryPrimitives.WriteUInt32LittleEndian(ask, record);
        int n;
        try { n = Control(_drive, GetFileRecord, ask, _answer); } catch (Win32Exception) { return null; }
        // Asked for one that is not in use, it gives the one before.
        if (n < 12 + 48 || (BinaryPrimitives.ReadUInt64LittleEndian(_answer) & 0xFFFFFFFFFFFF) != record) return null;
        int length = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(_answer.AsSpan(8)), (uint)Math.Min(_record, n - 12));
        var raw = _answer.AsSpan(12, length).ToArray();
        return raw.Length >= 48 && MftRecord.InUse(raw) ? raw : null;
    }

    private void FarParts(byte[] raw, MftEntry e)
    {
        var runs = new List<(long First, long At, long Count)>();
        MftRecord.Runs(raw, 0x20, runs);
        foreach (var (_, at, count) in runs)
        {
            if (count * _cluster > 1 << 20) return;   // Windows' own limit is a quarter of that
            var list = Buffer((int)(count * _cluster));
            ReadAt(at * _cluster, list);
            MftRecord.Parts(list, e);
        }
    }

    public IReadOnlyList<uint> Inside(uint folder)
    {
        var inside = new List<uint>();
        // FILE_ID_DESCRIPTOR: the number with how often it was used before, which has to be right.
        if (Raw(folder) is not { } raw) return inside;
        ulong id = folder | (ulong)BinaryPrimitives.ReadUInt16LittleEndian(raw.AsSpan(16)) << 48;
        var which = stackalloc ulong[3] { 24, id, 0 };
        using var h = OpenFileById(_drive, which, 1 /* list */, 7, 0, 0x02000000 | 0x00200000 /* folders; the folder itself if it is a link */);
        if (h.IsInvalid) return inside;
        var buffer = new byte[64 << 10];
        fixed (byte* p = buffer)
            while (GetFileInformationByHandleEx(h, 10 /* FileIdBothDirectoryInfo */, p, (uint)buffer.Length))
                for (int at = 0; at >= 0 && at + 104 <= buffer.Length;)
                {
                    int letters = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at + 60)) / 2;
                    bool self = letters is 1 or 2 && p[at + 104] == '.' && (letters == 1 || p[at + 106] == '.');
                    if (!self) inside.Add(BinaryPrimitives.ReadUInt32LittleEndian(buffer.AsSpan(at + 96)));
                    int step = BinaryPrimitives.ReadInt32LittleEndian(buffer.AsSpan(at));
                    at = step == 0 ? -1 : at + step;
                }
        return inside;
    }

    // ---------------------------------------------------------------- the journal
    /// <summary>Where to read on from, taken before the table is read.</summary>
    public (ulong Journal, long Next) JournalNow()
    {
        var about = new byte[80];
        try { Control(_drive, QueryJournal, default, about); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == NotActive)
        {
            Control(_drive, CreateJournal, new byte[16], default);   // of the size Windows thinks right
            Control(_drive, QueryJournal, default, about);
        }
        long first = BinaryPrimitives.ReadInt64LittleEndian(about.AsSpan(8)), next = BinaryPrimitives.ReadInt64LittleEndian(about.AsSpan(16));
        ulong journal = BinaryPrimitives.ReadUInt64LittleEndian(about);
        // Only the start of a record is taken, and there is one at the start of every 4 KB.
        long before = Math.Max(first, next - Before & ~4095L);
        try { Control(_drive, ReadJournal, Question(journal, before, wait: false), new byte[8192]); return (journal, before); }
        catch (Win32Exception) { return (journal, next); }
    }

    private static byte[] Question(ulong journal, long from, bool wait)
    {
        var ask = new byte[40];
        BinaryPrimitives.WriteInt64LittleEndian(ask, from);
        BinaryPrimitives.WriteUInt32LittleEndian(ask.AsSpan(8), Change.Wanted | Change.Basics);
        BinaryPrimitives.WriteUInt64LittleEndian(ask.AsSpan(24), wait ? 1UL : 0);   // for the first byte, for as long as it takes
        BinaryPrimitives.WriteUInt64LittleEndian(ask.AsSpan(32), journal);
        return ask;
    }

    /// <summary>
    /// What happened since. When nothing has, Windows lets this wait until something does: there is no asking again and again. Null: too much was missed, and
    /// the table has to be read again.
    /// </summary>
    /// <param name="more">There was so much that some of it is still waiting.</param>
    public List<Change> Changes(ulong journal, ref long next, byte[] buffer, out bool more)
    {
        more = false;
        int n;
        try { n = Control(_drive, ReadJournal, Question(journal, next, wait: true), buffer); }
        catch (Win32Exception ex) when (ex.NativeErrorCode is NotActive or Deleted or DeleteInProgress or 87) { return null; }
        if (n < 8) return null;
        next = BinaryPrimitives.ReadInt64LittleEndian(buffer);
        more = n > buffer.Length / 2;
        var changes = new List<Change>();
        for (int at = 8; at + 60 <= n;)
        {
            var r = buffer.AsSpan(at, n - at);
            int length = BinaryPrimitives.ReadInt32LittleEndian(r);
            if (length < 60 || length > r.Length) break;
            int letters = BinaryPrimitives.ReadUInt16LittleEndian(r[56..]), from = BinaryPrimitives.ReadUInt16LittleEndian(r[58..]);
            if (BinaryPrimitives.ReadUInt16LittleEndian(r[4..]) == 2 && from + letters <= length)
                changes.Add(new Change(BinaryPrimitives.ReadUInt32LittleEndian(r[8..]), BinaryPrimitives.ReadUInt32LittleEndian(r[16..]), BinaryPrimitives.ReadUInt32LittleEndian(r[40..]),
                    new string(MemoryMarshal.Cast<byte, char>(r.Slice(from, letters)))));
            at += length;
        }
        return changes;
    }

    // ---------------------------------------------------------------- parts
    private static byte[] Buffer(int size) => GC.AllocateUninitializedArray<byte>(size, pinned: true);

    private void ReadAt(long at, Span<byte> into)
    {
        while (into.Length > 0)
        {
            int n = RandomAccess.Read(_drive, into, at);
            if (n <= 0) throw new IOException();
            at += n;
            into = into[n..];
        }
    }

    private static SafeFileHandle Open(string path, uint access)
    {
        var h = CreateFileW(path, access, 3, 0, 3, 0, 0);
        return h.IsInvalid ? throw new Win32Exception() : h;
    }

    private static int Control(SafeFileHandle h, uint code, ReadOnlySpan<byte> ask, Span<byte> answer)
    {
        fixed (byte* a = ask, b = answer)
            return DeviceIoControl(h, code, a, (uint)ask.Length, b, (uint)answer.Length, out uint n, 0) ? (int)n : throw new Win32Exception(Marshal.GetLastPInvokeError());
    }

    public void Dispose() => _drive.Dispose();

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationFile(SafeFileHandle h, nint* status, void* into, uint size, int what);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, nint security, uint how, uint flags, nint like);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(SafeFileHandle h, uint code, byte* ask, uint askSize, byte* answer, uint answerSize, out uint n, nint overlapped);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint QueryDosDeviceW(string name, char* into, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern SafeFileHandle OpenFileById(SafeFileHandle drive, void* id, uint access, uint share, nint security, uint flags);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle h, int what, void* into, uint size);
}

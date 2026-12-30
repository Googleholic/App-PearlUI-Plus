using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace PearUI.Index;

/// <summary>What one record of the file table says about a file or folder. Records that go on in others are put together in one of these.</summary>
internal sealed class MftEntry
{
    public uint Record;
    public ushort Sequence;
    public bool Folder, HasSize, IsReparse, Sparse;
    public uint Attributes, Tag;
    public long Size, Allocated = -1, Modified;
    /// <summary>Where it is, and under which name there. A file can have several (hard links). Short DOS names are left out.</summary>
    public readonly List<(uint Parent, string Name)> Names = new();
    /// <summary>The other records it goes on in.</summary>
    public readonly List<uint> More = new();
    /// <summary>The list of those is itself somewhere else on the drive.</summary>
    public bool MoreIsFar;

    public void Clear(uint record)
    {
        (Record, Sequence, Folder, HasSize, IsReparse, Sparse, Attributes, Tag, Size, Allocated, Modified, MoreIsFar) = (record, 0, false, false, false, false, 0, 0, 0, -1, 0, false);
        Names.Clear();
        More.Clear();
    }

    private const uint Offline = 0x1000 | 0x40000 | 0x400000;

    /// <summary>IO_REPARSE_TAG_CLOUD and its fifteen variants: a cloud service's own mark, not a link.</summary>
    private bool IsCloud => IsReparse && (Tag & 0xFFFF0FFF) == 0x9000001A;
    /// <summary>What is in it is somewhere else.</summary>
    public bool IsLink => Folder && IsReparse && !IsCloud;
    /// <summary>The contents are only in the cloud.</summary>
    public bool Online => !Folder && ((Attributes & Offline) != 0 || IsCloud && Sparse && Allocated == 0 && Size > 0);
    /// <summary>Looking into this folder would fetch the list of what is in it.</summary>
    public bool Far => Folder && (Attributes & 0x40000) != 0;
    /// <summary>One of Windows' own: neither shown nor searched.</summary>
    public bool Secret => (Attributes & 6) == 6;
}

/// <summary>Reads records of NTFS's Master File Table. Everything in them is checked before it is used: this runs with high rights. Pure, so the tests can link it.</summary>
internal static class MftRecord
{
    private const uint File = 0x454C4946;   // "FILE"

    /// <summary>
    /// The last two bytes of every 512 are kept elsewhere in a record as it is on the disk, to show whether all of it was written. Puts them back. False: it can't be used.
    /// </summary>
    public static bool Mend(Span<byte> record)
    {
        if (record.Length < 512 || U32(record, 0) != File) return false;
        int at = U16(record, 4), count = U16(record, 6);
        if (count < 2 || (count - 1) * 512 > record.Length || at + count * 2 > record.Length) return false;
        ushort mark = U16(record, at);
        for (int i = 1; i < count; i++)
        {
            int end = i * 512 - 2;
            if (U16(record, end) != mark) return false;
            record.Slice(at + i * 2, 2).CopyTo(record[end..]);
        }
        return true;
    }

    public static bool InUse(ReadOnlySpan<byte> record) => record.Length >= 48 && U32(record, 0) == File && (U16(record, 22) & 1) != 0;

    /// <summary>The record this one only adds to, or 0 when it is a file's own.</summary>
    public static uint BaseOf(ReadOnlySpan<byte> record) => (uint)(BinaryPrimitives.ReadUInt64LittleEndian(record[32..]) & 0xFFFFFFFF);

    /// <summary>Adds what a (mended) record says to <paramref name="into"/>.</summary>
    public static void Read(ReadOnlySpan<byte> record, MftEntry into)
    {
        if (!InUse(record)) return;
        if (BaseOf(record) == 0)
        {
            into.Sequence = U16(record, 16);
            into.Folder = (U16(record, 22) & 2) != 0;
        }
        int used = (int)Math.Min(U32(record, 24), (uint)record.Length);
        for (int at = U16(record, 20); at >= 0 && at + 16 <= used;)
        {
            uint type = U32(record, at);
            uint length = U32(record, at + 4);
            if (type == 0xFFFFFFFF || length < 16 || length > (uint)(used - at)) return;
            var a = record.Slice(at, (int)length);
            at += (int)length;
            bool resident = a[8] == 0, unnamed = a[9] == 0;
            ReadOnlySpan<byte> value = default;
            if (resident)
            {
                if (a.Length < 24) continue;
                uint size = U32(a, 16);
                int from = U16(a, 20);
                if (from > a.Length || size > (uint)(a.Length - from)) continue;
                value = a.Slice(from, (int)size);
            }
            switch (type)
            {
                case 0x10 when value.Length >= 36:   // standard information
                    into.Modified = BinaryPrimitives.ReadInt64LittleEndian(value[8..]);
                    into.Attributes = U32(value, 32);
                    break;
                case 0x20 when resident: Parts(value, into); break;
                case 0x20: into.MoreIsFar = true; break;
                case 0x30 when value.Length >= 66:   // a name
                {
                    int letters = value[64];
                    if (value[65] == 2 || letters == 0 || value.Length < 66 + letters * 2) break;   // 2: only the short DOS name
                    into.Names.Add((U32(value, 0), new string(MemoryMarshal.Cast<byte, char>(value.Slice(66, letters * 2)))));
                    break;
                }
                case 0x80 when unnamed && resident: (into.Size, into.HasSize) = (value.Length, true); break;
                case 0x80 when unnamed && a.Length >= 64 && BinaryPrimitives.ReadInt64LittleEndian(a[16..]) == 0:   // what is in the file; the first part says how long all of it is
                {
                    into.Size = Math.Max(0, BinaryPrimitives.ReadInt64LittleEndian(a[48..]));
                    into.HasSize = true;
                    into.Sparse = (U16(a, 12) & 0x8000) != 0;
                    into.Allocated = (U16(a, 12) & 0x80FF) != 0 && a.Length >= 72 ? BinaryPrimitives.ReadInt64LittleEndian(a[64..]) : BinaryPrimitives.ReadInt64LittleEndian(a[40..]);
                    break;
                }
                case 0xC0:   // a link or another mark
                    into.IsReparse = true;
                    if (value.Length >= 4) into.Tag = U32(value, 0);
                    break;
            }
        }
    }

    /// <summary>The list of all records a file goes on in.</summary>
    public static void Parts(ReadOnlySpan<byte> list, MftEntry into)
    {
        for (int p = 0; p + 26 <= list.Length;)
        {
            int step = U16(list, p + 4);
            if (step < 26) break;
            uint other = U32(list, p + 16);
            if (other != into.Record && !into.More.Contains(other)) into.More.Add(other);
            p += step;
        }
    }

    /// <summary>Where the parts of an attribute without a name are on the drive (in clusters), when this record has some of them. For the table itself.</summary>
    public static void Runs(ReadOnlySpan<byte> record, uint wanted, List<(long First, long At, long Count)> into)
    {
        int used = (int)Math.Min(U32(record, 24), (uint)record.Length);
        for (int at = U16(record, 20); at >= 0 && at + 16 <= used;)
        {
            uint type = U32(record, at), length = U32(record, at + 4);
            if (type == 0xFFFFFFFF || length < 16 || length > (uint)(used - at)) return;
            var a = record.Slice(at, (int)length);
            at += (int)length;
            if (type != wanted || a[8] == 0 || a[9] != 0 || a.Length < 64) continue;
            long vcn = BinaryPrimitives.ReadInt64LittleEndian(a[16..]), lcn = 0;
            for (int p = U16(a, 32); p < a.Length && a[p] != 0;)
            {
                int sizes = a[p++], n = sizes & 15, o = sizes >> 4;
                if (n is 0 or > 8 || o > 8 || p + n + o > a.Length) return;
                long count = Whole(a.Slice(p, n));
                if (count <= 0) return;
                p += n;
                if (o > 0) { lcn += Whole(a.Slice(p, o)); p += o; into.Add((vcn, lcn, count)); }
                vcn += count;
            }
        }
    }

    /// <summary>A whole number of one to eight bytes, that can be below zero.</summary>
    private static long Whole(ReadOnlySpan<byte> bytes)
    {
        long n = (sbyte)bytes[^1];
        for (int i = bytes.Length - 2; i >= 0; i--) n = n << 8 | bytes[i];
        return n;
    }

    private static ushort U16(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt16LittleEndian(b[at..]);
    private static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
}

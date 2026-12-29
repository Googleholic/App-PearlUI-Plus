using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PearUI.Launcher;

/// <summary>Keeping the names in a file, so that search has them right after a start. The file ends with a checksum: one that is cut short or damaged is not used.</summary>
internal sealed partial class FileIndexStore
{
    private const uint Magic = 0x31584950;   // PIX1

    /// <param name="about">What it was made for (which drive, which rules). It is only read back for the same.</param>
    public void Save(Stream into, string about)
    {
        // Names never change once they are there, so only the marks and the lists are copied while search waits.
        List<(int First, int Count, int Bytes, byte[] Names, ushort[] Starts, ushort[] Day, Is[] Is)> pages;
        int count, gone, inOrder;
        int[] starts, parents, late, before;
        byte[] depths;
        lock (_gate)
        {
            pages = _pages.Select((p, i) => i < _pages.Count - 1
                ? (p.First, p.Count, p.Bytes, p.Names, p.Starts, p.Day, (Is[])p.Is.Clone())
                : (p.First, p.Count, p.Bytes, (byte[])p.Names.Clone(), (ushort[])p.Starts.Clone(), (ushort[])p.Day.Clone(), (Is[])p.Is.Clone())).ToList();
            (count, gone, inOrder) = (_count, _gone, _inOrder);
            (starts, parents, depths) = (_runStart.ToArray(), _runParent.ToArray(), _runDepth.ToArray());
            late = _late.SelectMany(l => new[] { l.Key, l.Value }).ToArray();
            before = _before.SelectMany(l => new[] { l.Key, l.Value }).ToArray();
        }

        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Bytes(ReadOnlySpan<byte> some) { sum.AppendData(some); into.Write(some); }
        void Number(int n) => Bytes(MemoryMarshal.AsBytes(new ReadOnlySpan<int>(in n)));
        void Numbers(int[] some) { Number(some.Length); Bytes(MemoryMarshal.AsBytes<int>(some)); }

        Number(unchecked((int)Magic));
        var text = Encoding.UTF8.GetBytes(about);
        Number(text.Length);
        Bytes(text);
        foreach (int n in new[] { count, gone, inOrder, pages.Count }) Number(n);
        foreach (var p in pages)
        {
            Number(p.First);
            Number(p.Count);
            Number(p.Bytes);
            Bytes(p.Names.AsSpan(0, p.Bytes));
            Bytes(MemoryMarshal.AsBytes(p.Starts.AsSpan(0, (p.Count + Step - 1) / Step)));
            Bytes(MemoryMarshal.AsBytes(p.Day.AsSpan(0, p.Count)));
            Bytes(MemoryMarshal.AsBytes(p.Is.AsSpan(0, p.Count)));
        }
        Numbers(starts);
        Numbers(parents);
        Bytes(depths);
        Numbers(late);
        Numbers(before);
        into.Write(sum.GetHashAndReset());
    }

    /// <summary>What <see cref="Save"/> wrote, or null when it is for something else or can't be used.</summary>
    public static FileIndexStore Load(Stream from, string about, string root, int most = 1_000_000)
    {
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Bytes(Span<byte> some) { from.ReadExactly(some); sum.AppendData(some); }
        int Number() { int n = 0; Bytes(MemoryMarshal.AsBytes(new Span<int>(ref n))); return n; }
        int Within(int n, long to) => n >= 0 && n <= to ? n : throw new InvalidDataException();
        int[] Numbers(long to) { var some = new int[Within(Number(), to)]; Bytes(MemoryMarshal.AsBytes(some.AsSpan())); return some; }

        try
        {
            if (unchecked((uint)Number()) != Magic) return null;
            var text = new byte[Within(Number(), 1 << 20)];
            Bytes(text);
            if (Encoding.UTF8.GetString(text) != about) return null;

            var s = new FileIndexStore(root, most);
            s._count = Within(Number(), most + 1L);
            s._gone = Within(Number(), s._count);
            s._inOrder = Within(Number(), s._count);
            int pages = Within(Number(), s._count), next = 1;
            for (int i = 0; i < pages; i++)
            {
                var p = new Page { First = Number(), Count = Within(Number(), PageBytes), Bytes = Within(Number(), PageBytes) };
                if (p.First != next || p.Count == 0) return null;
                next += p.Count;
                Bytes(p.Names = new byte[p.Bytes]);
                Bytes(MemoryMarshal.AsBytes((p.Starts = new ushort[(p.Count + Step - 1) / Step]).AsSpan()));
                Bytes(MemoryMarshal.AsBytes((p.Day = new ushort[p.Count]).AsSpan()));
                Bytes(MemoryMarshal.AsBytes((p.Is = new Is[p.Count]).AsSpan()));
                s._pages.Add(p);
            }
            if (next != s._count) return null;
            s._runStart.AddRange(Numbers(s._count));
            s._runParent.AddRange(Numbers(s._count));
            if (s._runParent.Count != s._runStart.Count) return null;
            var depths = new byte[s._runStart.Count];
            Bytes(depths);
            s._runDepth.AddRange(depths);
            s._outOfOrder = s._inOrder < s._runStart.Count;
            foreach (var into in new[] { s._late, s._before })
            {
                var pairs = Numbers(s._count * 2L);
                for (int i = 0; i + 1 < pairs.Length; i += 2) into[pairs[i]] = pairs[i + 1];
            }
            // The rest is only looked at when every byte is as it was written.
            var written = new byte[32];
            from.ReadExactly(written);
            return written.AsSpan().SequenceEqual(sum.GetHashAndReset()) ? s : null;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException) { return null; }
    }
}

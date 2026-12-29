using PearUI.Launcher;
using Xunit;

namespace PearUI.Tests;

/// <summary>The index of names between two starts.</summary>
public class IndexFileTests
{
    private static (string, bool, DateTime, bool, bool) Item(string name, bool folder = false) => (name, folder, DateTime.UtcNow, false, false);
    private static void Until(Func<bool> so) => Assert.True(SpinWait.SpinUntil(so, 15_000));
    private static string[] Find(FileIndexStore s, string word) => s.Search(new[] { word }, 100_000, DateTime.UtcNow, default).Select(h => h.Path).Order(StringComparer.Ordinal).ToArray();

    private static (FileIndexStore Store, List<string> Paths) Some(int seed)
    {
        var random = new Random(seed);
        var s = new FileIndexStore(@"F:\");
        var folders = new List<(int Id, string Path)> { (0, "F:") };
        var paths = new List<string>();
        for (int step = 0; step < 3000; step++)
        {
            var (id, path) = folders[random.Next(folders.Count)];
            string name = $"plan é {step}";
            bool folder = random.Next(4) == 0;
            int made = s.Add(id, new[] { Item(name, folder) })[0];
            paths.Add(path + "\\" + name);
            if (folder) folders.Add((made, path + "\\" + name));
        }
        foreach (string p in paths.Where((_, i) => i % 50 == 7).ToList())
        {
            if (s.Find(p, out _) is var id and > 0) s.Remove(id);
            paths.RemoveAll(q => q == p || q.StartsWith(p + "\\"));
        }
        return (s, paths);
    }

    [Fact]
    public void Comes_back_as_it_was_and_goes_on_changing()
    {
        var (s, paths) = Some(1);
        var file = new MemoryStream();
        s.Save(file, "F");
        file.Position = 0;
        var back = FileIndexStore.Load(file, "F", @"F:\");
        Assert.NotNull(back);
        Assert.Equal((s.Count, s.Gone), (back.Count, back.Gone));
        Assert.Equal(paths.Order(StringComparer.Ordinal), Find(back, "plan"));
        foreach (string p in paths) Assert.True(back.Find(p, out _) > 0, p);

        int folder = back.Add(0, new[] { Item("new", true) })[0];
        back.Add(folder, new[] { Item("later.txt") });
        Assert.Equal(new[] { @"F:\new\later.txt" }, Find(back, "later"));
        back.Remove(folder);
        Assert.Empty(Find(back, "later"));
    }

    [Fact]
    public void An_empty_one_works_too()
    {
        var file = new MemoryStream();
        new FileIndexStore(@"F:\").Save(file, "F");
        file.Position = 0;
        Assert.Equal(0, FileIndexStore.Load(file, "F", @"F:\").Count);
    }

    [Fact]
    public void A_file_for_something_else_or_a_damaged_one_is_not_used()
    {
        var file = new MemoryStream();
        Some(2).Store.Save(file, "F");
        var bytes = file.ToArray();
        Assert.Null(FileIndexStore.Load(new MemoryStream(bytes), "G", @"F:\"));
        Assert.Null(FileIndexStore.Load(new MemoryStream(bytes[..^1]), "F", @"F:\"));
        Assert.Null(FileIndexStore.Load(new MemoryStream(), "F", @"F:\"));
        var random = new Random(3);
        for (int i = 0; i < 300; i++)
        {
            var broken = (byte[])bytes.Clone();
            broken[random.Next(broken.Length)] ^= (byte)random.Next(1, 256);
            Assert.Null(FileIndexStore.Load(new MemoryStream(broken), "F", @"F:\"));
        }
    }

    [Fact]
    public void After_a_start_it_is_there_at_once_and_then_put_right()
    {
        string dir = Directory.CreateTempSubdirectory("pearui-kept").FullName, kept = Directory.CreateTempSubdirectory("pearui-names").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "stays.txt"), "");
            File.WriteAllText(Path.Combine(dir, "goes.txt"), "");
            IndexFile At(params string[] alone) => new(kept, dir, alone);
            using (var first = new FileIndex(dir, Array.Empty<string>(), pause: 50, file: At()))
            {
                first.Refresh();
                Until(() => first.Ready && !first.Building && File.Exists(At().Name));
                Assert.False(first.Unsure);
            }
            // While nobody is looking.
            File.Delete(Path.Combine(dir, "goes.txt"));
            File.WriteAllText(Path.Combine(dir, "comes.txt"), "");

            using var second = new FileIndex(dir, Array.Empty<string>(), pause: 50, file: At(), recheck: 1500);
            string[] Hits(string word) => second.Search(new[] { word }, 10, default).Select(h => Path.GetFileName(h.Path)).ToArray();
            second.Refresh();
            Until(() => second.Ready);
            Assert.True(second.Unsure);
            Assert.Equal(new[] { "stays.txt" }, Hits("stays"));
            Assert.Empty(Hits("goes"));   // still in the file, but not shown
            Until(() => !second.Building);
            File.WriteAllText(Path.Combine(dir, "now.txt"), "");
            Until(() => Hits("now").Length == 1);   // followed from the start
            Until(() => !second.Unsure && !second.Building);
            Assert.Equal(new[] { "comes.txt" }, Hits("comes"));
            Assert.Equal(3, second.Count);

            Assert.Null(At(@"C:\other").Load());   // other folders are left alone now
            At().Drop();
            Assert.Empty(Directory.GetFiles(kept));
        }
        finally { Directory.Delete(dir, true); Directory.Delete(kept, true); }
    }
}

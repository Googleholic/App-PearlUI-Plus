namespace PearUI.Widgets;

/// <summary>Which picture comes next: all of them in a random order before any comes again, like a deck of cards. Plain C# so the tests can link it.</summary>
internal sealed class PhotoDeck(Random random)
{
    /// <summary>What Windows can show. One it has no decoder for (HEIC on some PCs) is passed over when its turn comes.</summary>
    private static readonly HashSet<string> Types = new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".jfif", ".png", ".bmp", ".gif", ".tif", ".tiff", ".webp", ".heic", ".heif" };

    private readonly List<string> _all = new();
    private readonly List<string> _left = new();

    public string Current { get; private set; }
    public int Count => _all.Count;

    public static bool IsPicture(string path) => Types.Contains(System.IO.Path.GetExtension(path ?? ""));

    /// <summary>The folder was read again: new pictures join the ones still to come, and those that are gone leave.</summary>
    public void Fill(IEnumerable<string> files)
    {
        var now = files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var here = new HashSet<string>(now, StringComparer.OrdinalIgnoreCase);
        var known = new HashSet<string>(_all, StringComparer.OrdinalIgnoreCase);
        _left.RemoveAll(f => !here.Contains(f));
        foreach (string f in now) if (!known.Contains(f)) _left.Insert(random.Next(_left.Count + 1), f);
        _all.Clear();
        _all.AddRange(now);
        if (Current != null && !here.Contains(Current)) Current = null;
    }

    /// <summary>Null when there are none.</summary>
    public string Next()
    {
        if (_all.Count == 0) return Current = null;
        if (_left.Count == 0)
        {
            foreach (string f in _all) _left.Insert(random.Next(_left.Count + 1), f);
            // Not the one that is showing again at once.
            if (_left.Count > 1 && _left[^1] == Current) (_left[0], _left[^1]) = (_left[^1], _left[0]);
        }
        Current = _left[^1];
        _left.RemoveAt(_left.Count - 1);
        return Current;
    }

    /// <summary>It can't be shown: not again until the folder is read again.</summary>
    public void Drop(string file) { _all.Remove(file); _left.Remove(file); if (Current == file) Current = null; }

    /// <summary>The width to decode at, so that a picture of this size just covers the box (both in pixels). Never more than it has.</summary>
    public static int DecodeWidth(int width, int height, int boxWidth, int boxHeight)
    {
        if (width <= 0 || height <= 0) return Math.Max(1, boxWidth);
        double scale = Math.Max((double)boxWidth / width, (double)boxHeight / height);
        return Math.Clamp((int)Math.Ceiling(width * scale), 1, width);
    }
}

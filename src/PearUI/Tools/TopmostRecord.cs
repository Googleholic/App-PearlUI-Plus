namespace PearUI.Tools;

/// <summary>Which windows were put on top (or taken from there) and what they were before, so that all of it can be undone.</summary>
internal sealed class TopmostRecord
{
    private readonly record struct Entry(uint Thread, bool Was, bool Now);
    private readonly Dictionary<long, Entry> _windows = new();

    public int Count => _windows.Count;

    /// <param name="thread">The window's thread: Windows gives the number of a window that is gone to another one.</param>
    public void Changed(long window, uint thread, bool was, bool now)
    {
        if (_windows.TryGetValue(window, out var before) && before.Thread == thread) was = before.Was;
        if (was == now) _windows.Remove(window); else _windows[window] = new(thread, was, now);
    }

    /// <summary>Forgets the windows that are gone.</summary>
    /// <param name="look">How a window is now; null when there is none.</param>
    public void Tidy(Func<long, (uint Thread, bool Topmost)?> look)
    {
        foreach (var (window, entry) in _windows.ToList())
            if (look(window)?.Thread != entry.Thread) _windows.Remove(window);
    }

    /// <summary>The windows to put back, and how they were. One that its own program has changed since is left as it is. The record is empty afterwards.</summary>
    public List<(long Window, bool Topmost)> Undo(Func<long, (uint Thread, bool Topmost)?> look)
    {
        var back = _windows.Where(w => look(w.Key) is { } now && now.Thread == w.Value.Thread && now.Topmost == w.Value.Now)
            .Select(w => (w.Key, w.Value.Was)).ToList();
        _windows.Clear();
        return back;
    }
}

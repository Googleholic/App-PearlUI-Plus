using System.IO;

namespace PearUI.Finder;

/// <summary>
/// Folders read before they are asked for: the one the pointer rests on, the one that is selected, and the first one of a new window. What was
/// read is used once, and only while it is still true: for a moment, and as long as the folder's own date (every file that comes, goes or gets
/// another name changes it) is what it was before the reading began. Otherwise it is let go of. Plain C# so the tests can link it.
/// </summary>
internal sealed class ReadAhead<T> where T : class
{
    private enum State { Waiting, Reading, Done, Dropped }

    private sealed class Entry
    {
        public volatile State State;
        public DateTime Stamp;
        public T List;
        public long At = Environment.TickCount64;
    }

    private readonly object _gate = new();
    private readonly Dictionary<string, Entry> _known = new(StringComparer.OrdinalIgnoreCase);
    private readonly Func<string, DateTime> _stamp;
    private readonly int _fresh, _most;

    /// <param name="fresh">How long a listing is good for, in milliseconds. A file that only grows does not change its folder's date.</param>
    /// <param name="stamp">A folder's own date.</param>
    public ReadAhead(int fresh = 2000, int most = 4, Func<string, DateTime> stamp = null) => (_fresh, _most, _stamp) = (fresh, most, stamp ?? Directory.GetLastWriteTimeUtc);

    public int Count { get { lock (_gate) return _known.Count; } }

    /// <summary>Has a folder read in the background. Returns at once, and does nothing when it has just been read.</summary>
    /// <param name="read">Asks the disk; gets a question to stop for: false once nobody wants it. Null: not to be read ahead.</param>
    public void Begin(string path, bool hidden, Func<Func<bool>, T> read)
    {
        string key = Key(path, hidden);
        var e = new Entry();
        lock (_gate)
        {
            if (_known.TryGetValue(key, out var was) && Environment.TickCount64 - was.At < _fresh) return;
            // The pointer has moved on: what it passed over is not wanted, unless it is being read already.
            foreach (var (other, o) in _known.ToList())
                lock (o) if (o.State == State.Waiting) { o.State = State.Dropped; _known.Remove(other); }
            _known.Remove(key);
            while (_known.Count >= _most)
            {
                string oldest = _known.MinBy(k => k.Value.At).Key;
                Drop(_known[oldest]);
                _known.Remove(oldest);
            }
            _known[key] = e;
        }
        _ = Run(path, key, e, read);
    }

    private async Task Run(string path, string key, Entry e, Func<Func<bool>, T> read)
    {
        try
        {
            await Disk.Ask(path, () =>
            {
                lock (e) { if (e.State != State.Waiting) return false; e.State = State.Reading; }
                T list = null;
                DateTime stamp = default;
                try { stamp = _stamp(path); list = read(() => e.State == State.Reading); } catch { }   // the window asks again, and says what is wrong
                lock (e)
                {
                    if (e.State == State.Reading) (e.State, e.Stamp, e.List, e.At) = (State.Done, stamp, list, Environment.TickCount64);
                    Monitor.PulseAll(e);
                }
                return true;
            }, () => e.State == State.Waiting).ConfigureAwait(false);
            await Task.Delay(_fresh).ConfigureAwait(false);
        }
        catch { }
        // Too old to be used by now: it does not take up memory.
        lock (_gate) if (_known.TryGetValue(key, out var now) && now == e) _known.Remove(key);
    }

    /// <summary>What was read ahead of this folder, if it is still true; null otherwise. Asks the disk, and waits for a reading that has begun: not for the UI thread.</summary>
    public T Take(string path, bool hidden)
    {
        Entry e;
        lock (_gate) if (!_known.Remove(Key(path, hidden), out e)) return null;
        lock (e)
        {
            // Not its turn yet, perhaps because this very question is in front of it: then it is quicker to read it here.
            if (e.State == State.Waiting) { e.State = State.Dropped; return null; }
            while (e.State == State.Reading) Monitor.Wait(e);
            if (e.State != State.Done || e.List == null || Environment.TickCount64 - e.At >= _fresh) return null;
        }
        try { return _stamp(path) == e.Stamp ? e.List : null; } catch { return null; }
    }

    private static void Drop(Entry e)
    {
        lock (e) { if (e.State != State.Done) e.State = State.Dropped; Monitor.PulseAll(e); }
    }

    private static string Key(string path, bool hidden) => (hidden ? "+" : "-") + path.TrimEnd('\\');
}

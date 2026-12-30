using System.IO;
using PearUI.Core;

namespace PearUI.Widgets;

/// <summary>One note while PearUI runs. The widget's window comes and goes (another size, another theme); this stays.</summary>
internal sealed class Note(string path)
{
    private readonly LaterSave _save = new(text => { Directory.CreateDirectory(Path.GetDirectoryName(path)); SafeFile.Write(path, text); }, ex => ErrorLog.Note(ex), delayMs: 700);

    public string Text { get; private set; } = "";

    /// <summary>What was in the file.</summary>
    internal void Was(string text) => Text = NoteText.Clean(text);

    public void Write(string text)
    {
        text = NoteText.Clean(text);
        if (text == Text) return;
        Text = text;
        _save.Save(text);
    }

    public void Flush() => _save.Flush();
}

/// <summary>The notes on the desktop: a plain text file for each widget, in PearUI's own folder. Taking a widget away keeps its file, and the next new Notes widget goes on with it. UI thread.</summary>
internal static class NoteStore
{
    private static readonly Dictionary<string, Task<Note>> Open = new();

    private static string Folder => Path.Combine(SettingsStore.Folder, "notes");

    static NoteStore() => AppDomain.CurrentDomain.ProcessExit += (_, _) => { foreach (var t in Open.Values) if (t.IsCompletedSuccessfully) t.Result?.Flush(); };

    /// <summary>The note of a widget. Null when its file can't be read now: then it must not be written either; ask again later.</summary>
    public static async Task<Note> Get(string id)
    {
        if (!NoteText.IsSafeId(id)) return null;
        if (!Open.TryGetValue(id, out var task))
        {
            // A note belongs to a widget that is there, or to one that has it open.
            var used = (SettingsStore.Current.Widgets ?? new()).Where(w => w.Kind == "Notes").Select(w => w.Id).ToHashSet();
            Open[id] = task = Task.Run(() => Load(id, used));
        }
        Note note = null;
        try { note = await task; } catch (Exception quiet) { ErrorLog.Note(quiet); }
        if (note == null) Open.Remove(id);
        return note;
    }

    /// <summary>One at a time: two new widgets must not both take the same left note.</summary>
    private static readonly object Gate = new();

    private static Note Load(string id, HashSet<string> used)
    {
        lock (Gate)
        {
            string path = Path.Combine(Folder, id + ".txt");
            if (!File.Exists(path) && Directory.Exists(Folder))
            {
                var files = new DirectoryInfo(Folder).GetFiles("*.txt").Select(f => (Path.GetFileNameWithoutExtension(f.Name), f.LastWriteTimeUtc));
                if (NoteText.Left(files, used) is { } left)
                {
                    Note open = null;
                    Application(() => { if (Open.Remove(left, out var t) && t.IsCompletedSuccessfully) open = t.Result; });
                    open?.Flush();
                    File.Move(Path.Combine(Folder, left + ".txt"), path);
                }
            }
            string text = SafeFile.Read(path, t => t, out var state);
            if (state == SafeFileState.Locked) return null;
            var note = new Note(path);
            note.Was(text);
            return note;
        }
    }

    private static void Application(Action act) => System.Windows.Application.Current?.Dispatcher.Invoke(act);
}

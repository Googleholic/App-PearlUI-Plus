namespace PearUI.Widgets;

/// <summary>One line of a note. Done is null for plain text, otherwise whether it is ticked off.</summary>
internal readonly record struct NoteLine(string Text, bool? Done);

/// <summary>A note is plain text; a line that starts with "[ ] " or "[x] " can be ticked off. Plain C# so the tests can link it.</summary>
internal static class NoteText
{
    public const string Open = "[ ] ", Ticked = "[x] ";

    /// <summary>One kind of line end, whatever the file or the clipboard had.</summary>
    public static string Clean(string text) => (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n').Replace("\0", "");

    public static List<NoteLine> Lines(string text) => Clean(text).Split('\n').Select(Line).ToList();

    private static NoteLine Line(string line) => Mark(line) is { } m ? new(line[m.Length..], m.Done) : new(line, null);

    /// <summary>How long the box at the start of a line is, with the spaces before it: "[ ]", "[]", "[x]", also after a dash as other programs write it.</summary>
    private static (int Length, bool Done)? Mark(string line)
    {
        int at = 0;
        while (at < line.Length && line[at] == ' ') at++;
        if (at + 1 < line.Length && line[at] is '-' or '*' && line[at + 1] == ' ') at += 2;
        if (at >= line.Length || line[at] != '[') return null;
        at++;
        bool done = false;
        if (at < line.Length && line[at] is ' ' or 'x' or 'X') { done = line[at] != ' '; at++; }
        if (at >= line.Length || line[at] != ']') return null;
        at++;
        if (at == line.Length) return (at, done);
        return line[at] == ' ' ? (at + 1, done) : null;   // "[x]y" is just text
    }

    /// <summary>Ticks a line off, or not any more. The text is given back as it was when that line has no box.</summary>
    public static string Toggle(string text, int line)
    {
        var lines = Clean(text).Split('\n');
        if (line < 0 || line >= lines.Length || Mark(lines[line]) is not { } m) return Clean(text);
        lines[line] = (m.Done ? Open : Ticked) + lines[line][m.Length..];
        return string.Join('\n', lines);
    }

    /// <summary>Without the lines that are ticked off.</summary>
    public static string WithoutTicked(string text) => string.Join('\n', Clean(text).Split('\n').Where(l => Mark(l) is not { Done: true }));

    /// <summary>With a new line to tick off at the end.</summary>
    public static string WithNewLine(string text)
    {
        text = Clean(text).TrimEnd('\n');
        return (text.Length == 0 ? "" : text + "\n") + Open;
    }

    /// <summary>
    /// Enter was pressed at <paramref name="caret"/>. After a line with a box comes another one; on an empty one the box goes and the list is over.
    /// Null: an ordinary Enter.
    /// </summary>
    public static (string Text, int Caret)? Enter(string text, int caret)
    {
        text = Clean(text);
        caret = Math.Clamp(caret, 0, text.Length);
        int start = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        int end = text.IndexOf('\n', caret);
        if (end < 0) end = text.Length;
        if (Mark(text[start..end]) is not { } m || caret < start + m.Length) return null;
        if (string.IsNullOrWhiteSpace(text[(start + m.Length)..end])) return (text[..start] + text[end..], start);
        return (text[..caret] + "\n" + Open + text[caret..], caret + 1 + Open.Length);
    }

    /// <summary>
    /// The file of a note whose widget was taken away, for a new Notes widget to go on with: the newest that no widget has. Null: start an empty one.
    /// </summary>
    public static string Left(IEnumerable<(string Id, DateTime Written)> files, IReadOnlyCollection<string> used) =>
        files.Where(f => !used.Contains(f.Id)).OrderByDescending(f => f.Written).Select(f => f.Id).FirstOrDefault();

    /// <summary>A widget's id is part of a file name, and settings.json can hold anything.</summary>
    public static bool IsSafeId(string id) => id is { Length: > 0 and <= 64 } && id.All(char.IsAsciiLetterOrDigit);
}

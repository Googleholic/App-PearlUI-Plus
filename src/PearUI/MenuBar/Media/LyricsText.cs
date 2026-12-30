using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace PearUI.MenuBar;

/// <summary>One line of a song and when it is sung.</summary>
public sealed record LyricLine(TimeSpan At, string Text);

/// <summary>Reads timed lyrics (the LRC format) and gets a song's name ready to look them up. No WPF and no network, so the tests can compile it.</summary>
public static class LyricsText
{
    private static readonly Regex Stamp = new(@"\G\s*\[(\d{1,3}):(\d{1,2})(?:[.:](\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex Offset = new(@"^\s*\[offset:\s*([+-]?\d+)\s*\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex WordStamp = new(@"<\d{1,3}:\d{1,2}(?:[.:]\d{1,3})?>", RegexOptions.Compiled);
    private static readonly Regex Extra = new(@"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|visuali[sz]er|hd|hq|4k|remaster(ed)?|feat\.?|ft\.?)\b[^\)\]]*[\)\]]", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static List<LyricLine> Parse(string lrc)
    {
        var lines = new List<LyricLine>();
        var shift = TimeSpan.Zero;
        foreach (string raw in (lrc ?? "").Split('\n'))
        {
            if (Offset.Match(raw) is { Success: true } o) { shift = TimeSpan.FromMilliseconds(int.Parse(o.Groups[1].Value, CultureInfo.InvariantCulture)); continue; }
            var times = new List<TimeSpan>();
            int at = 0;
            for (var m = Stamp.Match(raw); m.Success; m = Stamp.Match(raw, at))   // a chorus can carry several times
            {
                string part = m.Groups[3].Value;
                double fraction = part.Length == 0 ? 0 : int.Parse(part, CultureInfo.InvariantCulture) / Math.Pow(10, part.Length);
                times.Add(TimeSpan.FromSeconds(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) * 60 + int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture) + fraction));
                at = m.Index + m.Length;
            }
            string text = WordStamp.Replace(raw[at..], "").Trim();
            // A positive offset means that the words come sooner.
            foreach (var t in times) lines.Add(new(t - shift < TimeSpan.Zero ? TimeSpan.Zero : t - shift, text));
        }
        return lines.OrderBy(l => l.At).ToList();
    }

    /// <summary>The line being sung, or -1 before the first.</summary>
    public static int IndexAt(IReadOnlyList<LyricLine> lines, TimeSpan now)
    {
        int low = 0, high = lines.Count - 1, found = -1;
        while (low <= high)
        {
            int mid = (low + high) / 2;
            if (lines[mid].At <= now) { found = mid; low = mid + 1; } else high = mid - 1;
        }
        return found;
    }

    /// <summary>A browser gives a video's title: "Artist - Song (Official Video)" by the name of a channel.</summary>
    public static (string Title, string Artist) Clean(string title, string artist)
    {
        string t = Extra.Replace(title ?? "", "").Trim(), a = (artist ?? "").Trim();
        if (a.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase)) return (t, a[..^8].Trim());
        int dash = t.IndexOf(" - ", StringComparison.Ordinal);
        if (dash > 0)
        {
            string before = t[..dash].Trim(), after = t[(dash + 3)..].Trim();
            // "Song - Live" by the artist itself stays as it is: only a name that is, or stands in for, the artist's goes.
            string plain = a.Replace(" ", ""), first = before.Replace(" ", "");
            if (after.Length > 0 && (a.Length == 0 || plain.Contains(first, StringComparison.OrdinalIgnoreCase) || first.Contains(plain, StringComparison.OrdinalIgnoreCase))) return (after, before);
        }
        return (t, a);
    }
}

using System;
using System.Linq;

namespace PearUI.Settings;

/// <summary>How well a setting fits what is typed in the search box of Settings. No WPF, so the tests can compile it.</summary>
public static class SettingsMatch
{
    /// <summary>0: not at all. Every word typed has to be somewhere; a setting's own name counts for more than its explanation, and that for more than the page it is on.</summary>
    public static int Score(string typed, string name, string more, string place)
    {
        var words = (typed ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return 0;
        int all = 0;
        foreach (string word in words)
        {
            int best = Math.Max(In(name, word) * 10, Math.Max(In(more, word) * 3, In(place, word) * 2));
            if (best == 0) return 0;
            all += best;
        }
        if (name != null && name.StartsWith(typed.Trim(), StringComparison.CurrentCultureIgnoreCase)) all += 40;
        return all / words.Length;
    }

    /// <summary>3: a word starts with it. 1: it is inside of one. A single letter only counts at the start of a word.</summary>
    private static int In(string text, string word)
    {
        if (string.IsNullOrEmpty(text)) return 0;
        bool inside = false;
        for (int i = text.IndexOf(word, StringComparison.CurrentCultureIgnoreCase); i >= 0; i = i + 1 < text.Length ? text.IndexOf(word, i + 1, StringComparison.CurrentCultureIgnoreCase) : -1)
        {
            if (i == 0 || !char.IsLetterOrDigit(text[i - 1])) return 3;
            inside = true;
        }
        return inside && word.Length > 1 ? 1 : 0;
    }
}

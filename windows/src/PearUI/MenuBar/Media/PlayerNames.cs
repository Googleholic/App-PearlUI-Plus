using System;
using System.IO;
using System.Text;

namespace PearUI.MenuBar;

/// <summary>What Windows calls a player ("Spotify.exe", "SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify", "MSEdge"), as a name to show and to find its sound by.</summary>
public static class PlayerNames
{
    /// <summary>A readable name, for a player that is not among the installed apps.</summary>
    public static string Readable(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return "";
        string s = Core(appId);
        switch (s.ToLowerInvariant())
        {
            case "308046b0af4a39cb": case "firefox": return "Firefox";
            case "msedge": return "Microsoft Edge";
            case "chrome": return "Google Chrome";
            case "brave": return "Brave";
            case "vlc": return "VLC";
            case "zunemusic": return "Media Player";
        }
        return s.Length == 0 ? appId : char.ToUpperInvariant(s[0]) + s[1..];
    }

    /// <summary>Whether a program with sound (its file and its name in the volume mixer) is this player.</summary>
    public static bool IsSame(string appId, string exePath, string mixerName)
    {
        if (string.IsNullOrWhiteSpace(appId)) return false;
        // A Store app runs from a folder that starts with the first part of its id.
        int cut = appId.IndexOf('_');
        if (cut > 0 && appId.Contains('!') && !string.IsNullOrEmpty(exePath) && exePath.Contains("\\" + appId[..cut] + "_", StringComparison.OrdinalIgnoreCase)) return true;

        string player = Plain(Readable(appId)), id = Plain(Core(appId));
        string exe = Plain(Path.GetFileNameWithoutExtension(exePath ?? "")), mixer = Plain(mixerName);
        if (id.Length == 0) return false;
        return exe == id || exe == player || mixer == player || mixer == id;
    }

    /// <summary>The part that names the app: after the "!", else after the last "\", without ".exe" and without the maker before a dot.</summary>
    private static string Core(string appId)
    {
        string s = appId.Trim();
        int bang = s.LastIndexOf('!');
        if (bang >= 0 && bang < s.Length - 1)
        {
            string app = s[(bang + 1)..];
            s = app.Equals("App", StringComparison.OrdinalIgnoreCase) ? s[..bang].Split('_')[0] : app;
        }
        s = s[(s.LastIndexOf('\\') + 1)..];
        if (s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) s = s[..^4];
        // "Brave.ABC123", as a browser profile is called, is Brave; "Microsoft.ZuneMusic" is ZuneMusic.
        int dot = s.IndexOf('.');
        if (dot > 0 && dot < s.Length - 1)
        {
            string first = s[..dot], last = s[(s.LastIndexOf('.') + 1)..];
            s = first.ToLowerInvariant() is "brave" or "chrome" or "msedge" or "firefox" or "vivaldi" or "opera" ? first : last;
        }
        return s;
    }

    private static string Plain(string s)
    {
        var b = new StringBuilder();
        foreach (char c in s ?? "") if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
        return b.ToString();
    }
}

using System.Net;
using System.Net.Http;
using System.Text.Json;
using PearUI.Core;

namespace PearUI.MenuBar;

/// <summary>
/// Timed lyrics from LRCLIB (lrclib.net): free, no account and no key. Off until switched on in Settings → Menu Bar, because the song's title,
/// artist, album and length go there. The last songs are remembered until PearUI quits. See PRIVACY.md.
/// </summary>
internal static class LyricsService
{
    private static readonly HttpClient Http = CreateClient();
    private static readonly Dictionary<string, List<LyricLine>> Known = new();   // UI thread only

    private static HttpClient CreateClient()
    {
        var c = new HttpClient { Timeout = TimeSpan.FromSeconds(12) };
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PearUI");
        return c;
    }

    /// <summary>The song's lines, or none when there are no timed lyrics for it.</summary>
    public static async Task<List<LyricLine>> FindAsync(string title, string artist, string album, TimeSpan length)
    {
        var none = new List<LyricLine>();
        if (!SettingsStore.Current.MediaLyrics) return none;
        var (song, by) = LyricsText.Clean(title, artist);
        if (song.Length == 0 || by.Length == 0) return none;
        string key = song + "\n" + by + "\n" + (int)length.TotalSeconds;
        if (Known.TryGetValue(key, out var known)) return known;
        try
        {
            string who = "track_name=" + Uri.EscapeDataString(song) + "&artist_name=" + Uri.EscapeDataString(by);
            string text = null;
            if (length > TimeSpan.Zero)
                text = Synced(await GetAsync("get?" + who + "&album_name=" + Uri.EscapeDataString(album ?? "") + "&duration=" + (int)Math.Round(length.TotalSeconds)), length);
            text ??= Synced(await GetAsync("search?" + who), length);
            var lines = LyricsText.Parse(text);
            if (Known.Count > 60) Known.Clear();
            return Known[key] = lines;
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); return none; }   // not remembered: the next look may have a connection
    }

    private static async Task<string> GetAsync(string what)
    {
        using var answer = await Http.GetAsync("https://lrclib.net/api/" + what);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        answer.EnsureSuccessStatusCode();
        return await answer.Content.ReadAsStringAsync();
    }

    /// <summary>The timed lyrics in an answer (one song or a list) whose length is the song's: another version would run out of step.</summary>
    private static string Synced(string json, TimeSpan length)
    {
        if (json == null) return null;
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        foreach (var song in root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : new[] { root })
        {
            if (!song.TryGetProperty("syncedLyrics", out var words) || words.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(words.GetString())) continue;
            if (length > TimeSpan.Zero && song.TryGetProperty("duration", out var d) && d.ValueKind == JsonValueKind.Number && Math.Abs(d.GetDouble() - length.TotalSeconds) > 4) continue;
            return words.GetString();
        }
        return null;
    }
}

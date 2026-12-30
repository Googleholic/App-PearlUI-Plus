using Windows.Media;
using Windows.Media.Control;

namespace PearUI.Core;

/// <summary>A program that Windows knows as a player.</summary>
public sealed record PlayerApp(string AppId, bool Playing);

/// <summary>Shuffle and repeat of the player in use, where it has them.</summary>
public sealed record MediaModes(string AppId, bool CanShuffle, bool Shuffle, bool CanRepeat, MediaPlaybackAutoRepeatMode Repeat);

/// <summary>Several players at once: which there are, and the one the user picked.</summary>
public static partial class SystemStatus
{
    /// <summary>The player picked in the now-playing popup while it is open. Null: whichever is playing.</summary>
    public static string ChosenPlayer { get; set; }

    private static GlobalSystemMediaTransportControlsSession ChosenSession()
    {
        string chosen = ChosenPlayer;
        return chosen == null ? null : _mediaManager.GetSessions().FirstOrDefault(s => s.SourceAppUserModelId == chosen);
    }

    /// <summary>Every player, one per program.</summary>
    public static async Task<List<PlayerApp>> GetPlayersAsync()
    {
        try
        {
            await InitMediaAsync();
            if (_mediaManager == null) return new();
            return _mediaManager.GetSessions().Where(s => !string.IsNullOrEmpty(s.SourceAppUserModelId)).GroupBy(s => s.SourceAppUserModelId)
                .Select(g => new PlayerApp(g.Key, g.Any(s => s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing))).ToList();
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); return new(); }
    }

    public static async Task<MediaModes> GetMediaModesAsync()
    {
        try
        {
            var s = await GetMediaSessionAsync();
            var info = s?.GetPlaybackInfo();
            if (info == null) return null;
            return new(s.SourceAppUserModelId, info.Controls?.IsShuffleEnabled ?? false, info.IsShuffleActive ?? false,
                info.Controls?.IsRepeatEnabled ?? false, info.AutoRepeatMode ?? MediaPlaybackAutoRepeatMode.None);
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); return null; }
    }

    public static async Task MediaRepeatAsync(MediaPlaybackAutoRepeatMode mode)
    {
        var s = await GetMediaSessionAsync();
        if (s != null) await s.TryChangeAutoRepeatModeAsync(mode);
    }
}

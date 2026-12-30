using System.Windows;
using PearUI.Core;

namespace PearUI.MenuBar;

/// <summary>The player's and the weather's parts of Settings → Menu Bar.</summary>
internal static class MediaPanel
{
    private static AppSettings S => SettingsStore.Current;

    public static FrameworkElement Player() => PanelParts.Section("NOW PLAYING",
        PanelParts.Check("Previous, play and next in the menu bar", S.MenuBarMediaControls, on => S.MenuBarMediaControls = on, first: true),
        PanelParts.Hint("Beside the song's name, while there is room for them."),
        PanelParts.Check("Move with the music", S.MediaBars, on => S.MediaBars = on),
        PanelParts.Hint("Bars and light on the edge of the glass, while the player is open. Your PC's sound is measured for it, never the microphone, and nothing is kept."),
        PanelParts.Check("Show lyrics in the player", S.MediaLyrics, on => S.MediaLyrics = on),
        PanelParts.Hint("Off by default: the song's title, artist, album and length are sent to lrclib.net to find them."));

    public static FrameworkElement Places() => PanelParts.Section("LEFT, MIDDLE AND RIGHT",
        PanelParts.Hint("Drag any item of the menu bar to the left side, the middle or the right side, or right-click it and choose where it goes. Items in the middle move to the right while there is no room for them."),
        PanelParts.Check("Weather", S.MenuBarShowWeather, on => S.MenuBarShowWeather = on),
        PanelParts.Field("City", S.WeatherCity, city => S.WeatherCity = city),
        PanelParts.Hint("The same city as the Weather widget's. Asked from open-meteo.com once an hour while this is on."));
}

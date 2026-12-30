using System;
using System.Collections.Generic;
using System.Reflection;

namespace PearUI.Settings;

/// <summary>
/// Which settings "Reset" on a page puts back. Only how things look and behave: never what the user made or typed in (pinned apps, folders,
/// notification rules, the city), and never whether the bar or the Dock is there at all.
/// </summary>
public static class SectionDefaults
{
    public static readonly IReadOnlyDictionary<string, string[]> Pages = new Dictionary<string, string[]>
    {
        ["MenuBar"] = new[]
        {
            "MenuBarAllDisplays", "MenuBarAutoHide", "MenuBarRevealDelayMs", "MenuBarCornerIgnoreWidth", "ClockShowSeconds", "ClockShowDate", "Clock24Hour",
            "ClockFormat", "ClockCentered", "ShowBatteryPercent", "MenuBarShowBrightness", "MenuBarShowDisks", "MenuBarShowInputSource", "MenuBarShowPrivacy",
            "MenuBarShowNotifications", "MenuBarOrder", "MenuBarHidden", "MenuBarZones", "MenuBarMediaControls", "MenuBarShowWeather", "MediaBars", "MediaLyrics",
        },
        ["Dock"] = new[]
        {
            "DockAllDisplays", "DockIconSize", "DockCornerRadius", "DockMagnification", "DockMagnifiedSize", "DockAutoHide", "DockShowRunningApps",
            "DockBadges", "DockMinimizedWindows", "DockShowMissionControl", "DockVolumeWheel",
        },
    };

    /// <summary>Copies the page's settings from a fresh set.</summary>
    public static void Reset<T>(string page, T settings) where T : new()
    {
        if (!Pages.TryGetValue(page, out var names)) return;
        var fresh = new T();
        foreach (string name in names)
        {
            var p = typeof(T).GetProperty(name, BindingFlags.Public | BindingFlags.Instance) ?? throw new InvalidOperationException("No setting is called " + name);
            p.SetValue(settings, p.GetValue(fresh));
        }
    }
}

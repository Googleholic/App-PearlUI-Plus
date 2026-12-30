using System.Windows;
using System.Windows.Controls;
using PearUI.Actions;
using PearUI.Core;
using PearUI.Themes;

namespace PearUI.MenuBar;

/// <summary>The Settings sections of the focus timer, the light and dark schedule and the Dock's volume wheel.</summary>
internal static class MorePanels
{
    private static AppSettings S => SettingsStore.Current;

    public static FrameworkElement DockVolume() => PanelParts.Section("VOLUME",
        PanelParts.Check("Scroll over an app to change its volume", S.DockVolumeWheel, on => S.DockVolumeWheel = on, first: true),
        PanelParts.Hint("For running apps that play sound. The level shows above the icon."));

    public static FrameworkElement FocusTimer() => PanelParts.Section("FOCUS TIMER",
        PanelParts.Hint("Work, then a break. Type “focus” in search, or give it a key in Shortcuts. It counts down in the menu bar."),
        Choice("Work", new[] { 15, 20, 25, 30, 45, 50, 60, 90 }.Append(S.FocusWorkMinutes).Distinct().OrderBy(m => m).Select(m => (m, Loc.F("{0} min", m))), S.FocusWorkMinutes, m => S.FocusWorkMinutes = m),
        Choice("Break", new[] { 3, 5, 10, 15, 20, 30 }.Append(S.FocusBreakMinutes).Distinct().OrderBy(m => m).Select(m => (m, Loc.F("{0} min", m))), S.FocusBreakMinutes, m => S.FocusBreakMinutes = m),
        PanelParts.Check("Start the next round after the break", S.FocusRepeat, on => S.FocusRepeat = on),
        PanelParts.Check("Turn on Do Not Disturb while working", S.FocusQuiet, on => S.FocusQuiet = on));

    public static FrameworkElement Look()
    {
        var light = Time("Light at", S.LookLightAt, t => S.LookLightAt = t);
        var dark = Time("Dark at", S.LookDarkAt, t => S.LookDarkAt = t);
        var city = PanelParts.Field("City", S.WeatherCity, c => S.WeatherCity = c);
        var where = PanelParts.Hint("The same city as the weather's. Its position is asked from open-meteo.com once; sunrise and sunset are then worked out on this PC.");
        void Show()
        {
            light.Visibility = dark.Visibility = S.LookSchedule == "Times" ? Visibility.Visible : Visibility.Collapsed;
            city.Visibility = where.Visibility = S.LookSchedule == "Sun" ? Visibility.Visible : Visibility.Collapsed;
        }
        var when = Choice("Light and dark", new[] { ("Off", Loc.T("Off")), ("Times", Loc.T("At set times")), ("Sun", Loc.T("Sunset to sunrise")) }, S.LookSchedule, v => { S.LookSchedule = v; Show(); });
        Show();
        return PanelParts.Section("LIGHT AND DARK ON A SCHEDULE", when, light, dark, city, where,
            PanelParts.Check("Change Windows and its apps too", S.LookScheduleWindows, on => S.LookScheduleWindows = on),
            PanelParts.Hint("If you change it yourself in between, that stays until the next change."));
    }

    /// <summary>A time of day; anything else that is typed is put back.</summary>
    private static Grid Time(string name, string value, Action<string> set)
    {
        TextBox box = null;
        string good = value;
        var line = PanelParts.Field(name, value, text =>
        {
            if (LookSchedule.TryTime(text, out var t)) set(good = t.ToString(@"hh\:mm"));
            box.Text = good;
        });
        box = line.Children.OfType<TextBox>().First();
        return line;
    }

    private static Grid Choice<T>(string name, IEnumerable<(T Value, string Text)> items, T chosen, Action<T> set)
    {
        var line = new Grid { Margin = new Thickness(0, 8, 0, 4) };
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0) });
        var box = Automation.PanelParts.Combo(Loc.T(name), items, chosen, v => { set(v); SettingsStore.Save(); });
        box.MinWidth = 150;
        Grid.SetColumn(box, 1);
        line.Children.Add(box);
        return line;
    }
}

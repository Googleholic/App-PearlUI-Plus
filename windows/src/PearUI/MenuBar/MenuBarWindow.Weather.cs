using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PearUI.Core;
using PearUI.Widgets;

namespace PearUI.MenuBar;

/// <summary>The weather for every bar, asked for once an hour while the item is on.</summary>
internal static class WeatherFeed
{
    private static readonly TimeSpan Every = TimeSpan.FromHours(1), AfterFailure = TimeSpan.FromMinutes(10);
    private static DateTime _next = DateTime.MinValue;
    private static string _for;
    private static bool _asking;

    public static WeatherReport Latest { get; private set; }
    public static event Action Changed;

    /// <summary>Called with every look at the status; does nothing until it is time. UI thread only.</summary>
    public static async void Look()
    {
        string city = (SettingsStore.Current.WeatherCity ?? "").Trim();
        bool f = WeatherService.UseFahrenheit();
        string what = city + "\n" + f;
        if (_asking || city.Length == 0 || what == _for && DateTime.UtcNow < _next) return;
        _asking = true;
        if (what != _for) { _for = what; Latest = null; Changed?.Invoke(); }
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            Latest = await WeatherService.FetchAsync(city, f, limit.Token);
            _next = DateTime.UtcNow + Every;
        }
        catch { _next = DateTime.UtcNow + AfterFailure; }   // no connection, or no such city: the item keeps what it had
        finally { _asking = false; }
        Changed?.Invoke();
    }
}

/// <summary>The weather item: a sign and the temperature. Off until it is switched on in Settings → Menu Bar.</summary>
public partial class MenuBarWindow
{
    private Button _weatherButton;
    private TextBlock _weatherSign, _weatherTemp;

    private Button MakeWeatherButton()
    {
        _weatherSign = new TextBlock { FontSize = 13, FontFamily = new FontFamily("Segoe UI Emoji, Segoe UI Symbol"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) };
        _weatherTemp = new TextBlock { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
        var line = new StackPanel { Orientation = Orientation.Horizontal };
        line.Children.Add(_weatherSign);
        line.Children.Add(_weatherTemp);
        _weatherButton = new Button { Style = (Style)FindResource("BarButton"), Content = line, Visibility = Visibility.Collapsed };
        _weatherButton.Click += Weather_Click;
        WeatherFeed.Changed += ShowWeather;
        Closed += (_, _) => WeatherFeed.Changed -= ShowWeather;
        return _weatherButton;
    }

    private void Weather_Click(object sender, RoutedEventArgs e) { if (WeatherFeed.Latest is { } now) ToggleBarPopup(_weatherButton, () => new WeatherPopup(now)); }

    private void UpdateWeather()
    {
        if (S.MenuBarShowWeather) WeatherFeed.Look();
        ShowWeather();
    }

    private void ShowWeather()
    {
        var now = S.MenuBarShowWeather ? WeatherFeed.Latest : null;
        _weatherButton.Visibility = now == null ? Visibility.Collapsed : Visibility.Visible;
        if (now == null) return;
        _weatherSign.Text = WeatherService.Symbol(now.Code, now.IsDay);
        _weatherTemp.Text = WeatherPopup.Degrees(now.Temp);
        _weatherButton.ToolTip = now.Place + ", " + WeatherService.Describe(now.Code);
    }
}

/// <summary>Now and the next days, under the weather item.</summary>
internal sealed class WeatherPopup : BarPopup
{
    public static string Degrees(double t) => Math.Round(t).ToString("0", CultureInfo.CurrentCulture) + "°";

    public WeatherPopup(WeatherReport now) : base(280)
    {
        var sign = new FontFamily("Segoe UI Emoji, Segoe UI Symbol");
        var root = new StackPanel { Margin = new Thickness(18, 14, 18, 14) };
        root.Children.Add(new TextBlock { Text = now.Place, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        var big = new DockPanel { Margin = new Thickness(0, 2, 0, 8) };
        var large = new TextBlock { Text = WeatherService.Symbol(now.Code, now.IsDay), FontSize = 34, FontFamily = sign, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(large, System.Windows.Controls.Dock.Right);
        big.Children.Add(large);
        var words = new StackPanel();
        words.Children.Add(new TextBlock { Text = Degrees(now.Temp), FontSize = 38, FontWeight = FontWeights.SemiBold });
        words.Children.Add(new TextBlock { Text = WeatherService.Describe(now.Code), FontSize = 13, Opacity = 0.75 });
        big.Children.Add(words);
        root.Children.Add(big);
        foreach (var day in now.Days)
        {
            var row = new Grid { Margin = new Thickness(0, 5, 0, 0) };
            foreach (var width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(36), new GridLength(42), new GridLength(42) }) row.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            void Cell(int column, string text, double opacity = 1, FontFamily font = null)
            {
                var cell = new TextBlock { Text = text, FontSize = 13, Opacity = opacity, TextAlignment = column == 0 ? TextAlignment.Left : TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
                if (font != null) cell.FontFamily = font;
                Grid.SetColumn(cell, column);
                row.Children.Add(cell);
            }
            Cell(0, day.Date.Date == DateTime.Today ? Loc.T("Today") : day.Date.ToString("dddd", CultureInfo.CurrentCulture));
            Cell(1, WeatherService.Symbol(day.Code), font: sign);
            Cell(2, Degrees(day.High));
            Cell(3, Degrees(day.Low), 0.55);
            root.Children.Add(row);
        }
        Content = root;
    }
}

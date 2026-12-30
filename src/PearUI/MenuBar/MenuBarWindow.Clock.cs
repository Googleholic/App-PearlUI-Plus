using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using PearUI.Core;

namespace PearUI.MenuBar;

/// <summary>The clock: its text, the room it keeps and its place in the bar.</summary>
public partial class MenuBarWindow
{
    // ===================== clock & status =====================
    private string _clockTemplate;
    private string _widestDigit;

    private void UpdateClock()
    {
        var s = SettingsStore.Current;
        var now = DateTime.Now;
        ClockText.Text = FormatClock(s, now, reserveWidth: false);
        ReserveClockWidth(s, now);
        PlaceClock(s);
        _clockMinute = now.Minute;
        _clockTimer.Interval = ClockPace.Wait(now, ClockPace.HasSeconds(s.ClockFormat, s.ClockShowSeconds));
        _clockTimer.Start();
    }

    private int _clockMinute = -1;
    private bool _placingClock;

    /// <summary>With every look at the status: the PC slept, or its clock was set, while the timer waited for the minute to turn.</summary>
    private void CheckClock() { if (_clockMinute != DateTime.Now.Minute) UpdateClock(); }

    private void OnClockSettings() => Dispatcher.BeginInvoke(() => { if (IsVisible) UpdateClock(); });

    /// <summary>The items next to the clock, or its own text, take another width: once that is laid out, it may belong somewhere else.</summary>
    private void PlaceClockSoon()
    {
        if (_placingClock) return;
        _placingClock = true;
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { _placingClock = false; PlaceClock(SettingsStore.Current); });
    }

    private static string FormatClock(AppSettings settings, DateTime now, bool reserveWidth)
    {
        var culture = CultureInfo.CurrentCulture;
        string custom = settings.ClockFormat?.Trim();
        if (!string.IsNullOrEmpty(custom))
        {
            try { return now.ToString(custom.Length == 1 ? "%" + custom : custom, culture); }
            catch (FormatException) { }   // an invalid format falls back to the options below
        }
        string hourFormat = settings.Clock24Hour ? "HH" : reserveWidth ? "hh" : "h";
        string minuteFormat = settings.ClockShowSeconds ? ":mm:ss" : ":mm";
        string designatorFormat = settings.Clock24Hour ? "" : " tt";
        string time = now.ToString(hourFormat + minuteFormat + designatorFormat, culture);

        // Give the time a left-to-right context so a Hebrew date cannot separate the digits from AM/PM.
        if (culture.TextInfo.IsRightToLeft) time = "\u200E" + time;
        if (!settings.ClockShowDate) return time;

        string date = now.ToString(reserveWidth ? "ddd dd MMM" : "ddd d MMM", culture);
        return date + "   " + time;
    }

    /// <summary>The clock's width in the middle of the bar (its text plus 6 DIPs of padding each side), used in both
    /// places so the fit check gives the same answer before and after the clock moves.</summary>
    private double CenteredClockWidth => ClockText.ActualWidth + 12;

    private bool _centerFits;   // there is room for what belongs in the middle

    /// <summary>
    /// What belongs in the middle of the bar (the clock with ClockCentered on, as in elementary OS, and the status items moved there) sits there
    /// while the items on the right leave it room, and the app menus are clipped a gap before it. While they don't, all of it is on the right.
    /// Runs when one of them or the room around them changes, and moves them only when their place changes.
    /// </summary>
    private void PlaceClock(AppSettings s)
    {
        if (_statusItems == null || ClockText.ActualWidth <= 0) return;
        var w = BarWidths();
        bool fits = w.Center > 0 && ClockPlacement.FitsCentered(ActualWidth, w.Right, w.Center);
        bool clockThere = CenterHost.Children.Contains(ClockButton);
        if (fits != _centerFits || clockThere != (fits && s.ClockCentered))
        {
            _centerFits = fits;
            ApplyItemLayout();
        }

        double limit = fits ? ClockPlacement.LeftLimit(ActualWidth, w.Center, LeftPanel.Margin.Left) : double.PositiveInfinity;
        if (LeftPanel.MaxWidth != limit)
        {
            LeftPanel.MaxWidth = limit;
            // a capped panel left on Stretch would sit centred in its column
            LeftPanel.HorizontalAlignment = fits ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
        }
    }

    /// <summary>The clock looks a little different in the middle than at the right end.</summary>
    private void DressClock(bool center)
    {
        ClockButton.Padding = center ? new Thickness(6, 0, 6, 0) : new Thickness(0, 0, 6, 0);
        ClockButton.Margin = center ? new Thickness(0, 3, 0, 3) : new Thickness(0, 3, 1, 3);
        ClockText.TextAlignment = center ? TextAlignment.Center : TextAlignment.Right;
    }

    /// <summary>
    /// How wide everything is that belongs on the left, in the middle and on the right, wherever it is at the moment, so that the answer is the same
    /// before and after something moves. <paramref name="without"/> is left out.
    /// </summary>
    private (double Left, double Center, double Right) BarWidths(UIElement without = null)
    {
        var inf = new Size(double.PositiveInfinity, double.PositiveInfinity);
        double Of(UIElement e)
        {
            if (e == without || e.Visibility == Visibility.Collapsed) return 0;
            e.Measure(inf);
            return e.DesiredSize.Width;
        }

        double left = LeftPanel.Margin.Left, center = 0, right = RightPanel.Margin.Left + RightPanel.Margin.Right;
        foreach (UIElement e in LeftPanel.Children) if (e != LeftItems) left += Of(e);
        foreach (UIElement e in LeftItems.Children) left += Of(e);
        var middle = _statusItems.Where(i => ZoneOf(i) == BarZone.Center).Select(i => (UIElement)i.Button).ToHashSet();
        foreach (UIElement e in RightPanel.Children.Cast<UIElement>().Concat(CenterHost.Children.Cast<UIElement>()))
        {
            if (e == ClockButton && S.ClockCentered) center += CenteredClockWidth;
            else if (middle.Contains(e)) center += Of(e);
            else right += Of(e);
        }
        return (left, center, right);
    }

    /// <summary>
    /// Digits differ in width, so a ticking clock would nudge every item to its left on each change. Reserve the
    /// width of the widest possible reading (two-digit day and hour, widest digit everywhere) and right-align the text.
    /// </summary>
    private void ReserveClockWidth(AppSettings s, DateTime now)
    {
        string text = FormatClock(s, now, reserveWidth: true);

        _widestDigit ??= WidestDigit();
        string template = System.Text.RegularExpressions.Regex.Replace(text, "[0-9]", _widestDigit);
        if (template == _clockTemplate) return;
        _clockTemplate = template;

        var ft = new FormattedText(template, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(ClockText.FontFamily, ClockText.FontStyle, ClockText.FontWeight, ClockText.FontStretch),
            ClockText.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        ClockText.MinWidth = Math.Ceiling(ft.WidthIncludingTrailingWhitespace) + 1;
    }

    private string WidestDigit()
    {
        string best = "0";
        double bestWidth = 0;
        for (char c = '0'; c <= '9'; c++)
        {
            var ft = new FormattedText(new string(c, 8), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(ClockText.FontFamily, ClockText.FontStyle, ClockText.FontWeight, ClockText.FontStretch),
                ClockText.FontSize, Brushes.Black, VisualTreeHelper.GetDpi(this).PixelsPerDip);
            if (ft.WidthIncludingTrailingWhitespace > bestWidth) { bestWidth = ft.WidthIncludingTrailingWhitespace; best = c.ToString(); }
        }
        return best;
    }
}

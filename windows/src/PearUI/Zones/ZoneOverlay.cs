using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.Zones;

/// <summary>
/// The zones of one display as sheets of glass, under the window that is being dragged. Not a layered window: as large as the display, that
/// would be copied from the graphics card and back for every step of a fade, and the drag would stutter.
/// </summary>
internal sealed class ZoneOverlay : OverlayWindow
{
    private readonly Canvas _canvas = new();
    private readonly List<(Border Sheet, Border Light)> _sheets = new();
    private string _shown;
    private bool _leaving;

    public ZoneOverlay() : base(SurfaceKind.Clear, noActivate: true)
    {
        GlassBehind = GlassStill = true;
        Topmost = false;
        WrapContent = false;
        Content = _canvas;
        Opacity = 0;
    }

    private static string Name(SnapZones.Screen screen, ZoneLayout layout) =>
        screen.Id + "|" + screen.Work + "|" + layout.Id + "|" + layout.Gap + "|" + string.Join(";", layout.Zones);

    /// <summary>Makes the window and its sheets before they are needed, so that the first drag does not wait for them.</summary>
    public void Prepare(SnapZones.Screen screen, ZoneLayout layout)
    {
        new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
        if (IsVisible || Name(screen, layout) == _shown) return;
        Fill(screen, layout);
        _shown = Name(screen, layout);
    }

    public void Over(SnapZones.Screen screen, ZoneLayout layout, List<int> chosen, IntPtr dragged)
    {
        string what = Name(screen, layout);
        if (what != _shown || !IsVisible || _leaving)
        {
            _leaving = false;
            if (what != _shown) Fill(screen, layout);
            _shown = what;
            LeaveOut(dragged);
            if (!IsVisible) Show();
            // Right under the window in hand, over all others.
            Win32.SetWindowPos(Handle, dragged, screen.Work.X, screen.Work.Y, screen.Work.W, screen.Work.H, Win32.SWP_NOACTIVATE | Win32.SWP_SHOWWINDOW);
            BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(80)));
        }
        for (int i = 0; i < _sheets.Count; i++)
        {
            double to = chosen.Contains(i) ? 1 : 0;
            if ((double)_sheets[i].Light.Tag == to) continue;
            _sheets[i].Light.Tag = to;
            _sheets[i].Light.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(60)));
        }
    }

    /// <summary>The window in hand lies over the glass. Seen through it as well there would be two of it, and all the glass would be drawn anew for every step.</summary>
    private void LeaveOut(IntPtr dragged)
    {
        if (dragged == IntPtr.Zero || (GlassWithout.Count > 0 && GlassWithout[0] == dragged)) return;
        var all = new List<IntPtr> { dragged };
        Win32.EnumWindows((h, _) => { if (Win32.GetWindow(h, 4 /* GW_OWNER */) == dragged) all.Add(h); return true; }, IntPtr.Zero);   // its dialogs, and our buttons on it
        GlassWithout = all;
        if (IsVisible) LiquidGlass.Refresh(Handle);
    }

    private void Fill(SnapZones.Screen screen, ZoneLayout layout)
    {
        _canvas.Children.Clear();
        _sheets.Clear();
        var area = new Tiling.TileRect(0, 0, screen.Work.W, screen.Work.H);
        for (int i = 0; i < layout.Zones.Count; i++)
        {
            // Zones without a gap still show as separate sheets.
            var r = ZoneMath.On(layout.Zones[i], area, Math.Max(layout.Gap, 6));
            var (sheet, light) = Sheet(r.W / screen.Scale, r.H / screen.Scale, i + 1);
            Canvas.SetLeft(sheet, r.X / screen.Scale);
            Canvas.SetTop(sheet, r.Y / screen.Scale);
            _canvas.Children.Add(sheet);
            _sheets.Add((sheet, light));
        }
    }

    /// <summary>One sheet of glass with its number, and the light that comes on when it is chosen.</summary>
    internal static (Border Sheet, Border Light) Sheet(double w, double h, int number)
    {
        const double radius = 16;
        var light = new Border { CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(2), BorderBrush = new SolidColorBrush(Color.FromArgb(0xE6, 255, 255, 255)), Opacity = 0, Tag = 0.0 };
        light.SetResourceReference(Border.BackgroundProperty, "Brush.Pressed");
        var label = new TextBlock { Text = number.ToString(), FontSize = 34, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        label.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        var inside = new Grid();
        inside.Children.Add(light);
        inside.Children.Add(label);
        var sheet = new Border { Width = Math.Max(1, w), Height = Math.Max(1, h), CornerRadius = new CornerRadius(radius), BorderThickness = new Thickness(1), Child = inside };
        sheet.SetResourceReference(Border.BackgroundProperty, "Brush.LiquidFill");
        sheet.SetResourceReference(Border.BorderBrushProperty, "Brush.LiquidRim");
        LiquidGlass.SetRadius(sheet, radius);
        LiquidGlass.SetFrost(sheet, 0.35);
        return (sheet, light);
    }

    public void Leave()
    {
        if (!IsVisible || _leaving) return;
        _leaving = true;
        foreach (var (_, light) in _sheets) { light.BeginAnimation(OpacityProperty, null); light.Opacity = 0; light.Tag = 0.0; }
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(90));
        fade.Completed += (_, _) => { if (_leaving) { _leaving = false; Hide(); } };
        BeginAnimation(OpacityProperty, fade);
    }
}

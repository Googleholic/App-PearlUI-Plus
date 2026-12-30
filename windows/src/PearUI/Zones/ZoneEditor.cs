using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using PearUI.Tiling;

namespace PearUI.Zones;

/// <summary>Makes a layout on the display itself: cut a zone in two, take one away, pull the edges between them.</summary>
internal sealed class ZoneEditor : OverlayWindow
{
    private static ZoneEditor _open;

    private readonly SnapZones.Screen _screen;
    private readonly ZoneLayout _layout;
    private readonly Canvas _canvas = new();
    private readonly double _w, _h;
    private readonly TextBox _name;

    public static void Open(SnapZones.Screen screen)
    {
        _open?.Close();
        _open = new ZoneEditor(screen);
        _open.Show();
        Win32.SetWindowPos(_open.Handle, Win32.HWND_TOPMOST, screen.Work.X, screen.Work.Y, screen.Work.W, screen.Work.H, Win32.SWP_SHOWWINDOW);
        _open.Activate();
    }

    internal ZoneEditor(SnapZones.Screen screen) : base(SurfaceKind.Clear, noActivate: false)
    {
        GlassBehind = true;
        _screen = screen;
        _w = screen.Work.W / screen.Scale;
        _h = screen.Work.H / screen.Scale;
        WrapContent = false;
        _layout = SnapZones.LayoutOf(screen).Copy();
        if (SettingsStore.Current.ZoneLayouts.All(l => l.Id != _layout.Id))
        {   // one of the built-in ones: what is made from it is a layout of its own
            _layout.Id = "own-" + Guid.NewGuid().ToString("N")[..8];
            _layout.Name = Loc.T("My zones");
        }

        _name = new TextBox { Text = _layout.Name, Width = 170, VerticalAlignment = VerticalAlignment.Center };
        _name.SetResourceReference(StyleProperty, "GlassTextBox");
        System.Windows.Automation.AutomationProperties.SetName(_name, Loc.T("Name"));
        var start = new ComboBox { Width = 150, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        start.SetResourceReference(StyleProperty, "MacCombo");
        start.Items.Add(Loc.T("Start from…"));
        foreach (var l in ZoneMath.BuiltIn()) start.Items.Add(Loc.T(l.Name));
        start.SelectedIndex = 0;
        start.SelectionChanged += (_, _) =>
        {
            if (start.SelectedIndex <= 0) return;
            _layout.Zones = ZoneMath.BuiltIn()[start.SelectedIndex - 1].Zones;
            start.SelectedIndex = 0;
            Draw();
        };
        int[] gaps = { 0, 4, 8, 12, 16, 24, 32 };
        var gap = new ComboBox { Width = 120, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        gap.SetResourceReference(StyleProperty, "MacCombo");
        foreach (int g in gaps) gap.Items.Add(g == 0 ? Loc.T("No space") : Loc.F("{0} px space", g));
        gap.SelectedIndex = Array.IndexOf(gaps, gaps.MinBy(g => Math.Abs(g - _layout.Gap)));
        gap.SelectionChanged += (_, _) => { _layout.Gap = gaps[gap.SelectedIndex]; Draw(); };

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 10, 14, 10) };
        foreach (var part in new FrameworkElement[] { _name, start, gap, Action(Loc.T("Cancel"), Close, 14), Action(Loc.T("Save"), Save, 8) }) bar.Children.Add(part);
        var plate = new Border { Child = bar, CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 36) };
        plate.SetResourceReference(Border.BackgroundProperty, "Brush.LiquidFill");
        plate.SetResourceReference(Border.BorderBrushProperty, "Brush.LiquidRim");
        LiquidGlass.SetRadius(plate, 20);

        var all = new Grid { Background = new SolidColorBrush(Color.FromArgb(0x50, 0, 0, 0)) };
        all.Children.Add(_canvas);
        all.Children.Add(plate);
        Content = all;
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Close(); } };
        Closed += (_, _) => { if (_open == this) _open = null; };
        Draw();
    }

    private static Button Action(string text, Action click, double left)
    {
        var b = new Button { Content = text, Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        b.SetResourceReference(StyleProperty, "FlatButton");
        b.Click += (_, _) => click();
        return b;
    }

    private void Save()
    {
        _layout.Name = _name.Text.Trim() is { Length: > 0 } name ? name : Loc.T("My zones");
        var s = SettingsStore.Current;
        int at = s.ZoneLayouts.FindIndex(l => l.Id == _layout.Id);
        if (at >= 0) s.ZoneLayouts[at] = _layout; else s.ZoneLayouts.Add(_layout);
        s.ZoneScreens[_screen.Id] = _layout.Id;
        SnapZones.Tell();
        Close();
    }

    private void Draw()
    {
        _canvas.Children.Clear();
        var area = new TileRect(0, 0, _screen.Work.W, _screen.Work.H);
        for (int i = 0; i < _layout.Zones.Count; i++)
        {
            int index = i;
            var z = _layout.Zones[i];
            var r = ZoneMath.On(z, area, Math.Max(6, _layout.Gap));
            var (sheet, _) = ZoneOverlay.Sheet(r.W / _screen.Scale, r.H / _screen.Scale, i + 1);
            var tools = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 100, 8, 0) };
            void Tool(string text, Action act) { var b = Action(text, act, 4); b.Margin = new Thickness(4); tools.Children.Add(b); }
            Tool(Loc.T("Split across"), () => { if (ZoneMath.Split(_layout.Zones, index, true, z.X + z.W / 2)) Draw(); });
            Tool(Loc.T("Split down"), () => { if (ZoneMath.Split(_layout.Zones, index, false, z.Y + z.H / 2)) Draw(); });
            if (_layout.Zones.Count > 1) Tool(Loc.T("Remove"), () => { if (ZoneMath.Remove(_layout.Zones, index)) Draw(); });
            ((Grid)sheet.Child).Children.Add(tools);
            Canvas.SetLeft(sheet, r.X / _screen.Scale);
            Canvas.SetTop(sheet, r.Y / _screen.Scale);
            _canvas.Children.Add(sheet);
        }
        foreach (var edge in ZoneMath.Edges(_layout.Zones)) _canvas.Children.Add(Grip(edge));
    }

    /// <summary>The grip on an edge. While it is pulled only the grip moves; the zones follow when it is let go, so the glass is not made anew for every pixel.</summary>
    private Border Grip(ZoneMath.Edge edge)
    {
        var line = new Border { Width = edge.Upright ? 4 : 56, Height = edge.Upright ? 56 : 4, CornerRadius = new CornerRadius(2), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var grip = new Border { Width = edge.Upright ? 18 : (edge.To - edge.From) * _w, Height = edge.Upright ? (edge.To - edge.From) * _h : 18, Background = Brushes.Transparent, Cursor = edge.Upright ? Cursors.SizeWE : Cursors.SizeNS, Child = line };
        void Place(double at)
        {
            Canvas.SetLeft(grip, edge.Upright ? at * _w - 9 : edge.From * _w);
            Canvas.SetTop(grip, edge.Upright ? edge.From * _h : at * _h - 9);
        }
        Place(edge.At);
        double Part(MouseEventArgs e) { var p = e.GetPosition(_canvas); return edge.Upright ? p.X / _w : p.Y / _h; }
        grip.MouseLeftButtonDown += (_, e) => { grip.CaptureMouse(); line.SetResourceReference(Border.BackgroundProperty, "Brush.Accent"); e.Handled = true; };
        grip.MouseMove += (_, e) => { if (grip.IsMouseCaptured) Place(ZoneMath.Pull(_layout.Zones.ToList(), edge, Part(e))); };
        grip.MouseLeftButtonUp += (_, e) =>
        {
            if (!grip.IsMouseCaptured) return;
            grip.ReleaseMouseCapture();
            ZoneMath.Pull(_layout.Zones, edge, Part(e));
            Draw();
        };
        return grip;
    }
}

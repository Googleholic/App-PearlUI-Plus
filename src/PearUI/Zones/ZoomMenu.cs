using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using PearUI.Tiling;

namespace PearUI.Zones;

/// <summary>The places for a window that come up when the pointer rests on its green button: this display's zones and the usual ones.</summary>
internal sealed class ZoomMenu : OverlayWindow
{
    private static ZoomMenu _open;
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(90) };   // only while the menu is open
    private readonly IntPtr _target;
    private readonly Win32.POINT _from;
    private long _outside;

    public static void Show(IntPtr target)
    {
        _open?.Leave();
        if (!SettingsStore.Current.ZoomMenu) return;
        Win32.GetCursorPos(out var p);
        var screen = SnapZones.Screens().FirstOrDefault(s => s.Bounds.Contains(p.X, p.Y));
        if (screen == null) return;
        _open = new ZoomMenu(target, screen, p);
        _open.Open(screen);
    }

    private ZoomMenu(IntPtr target, SnapZones.Screen screen, Win32.POINT from) : base(SurfaceKind.Popup, noActivate: true, liquid: true)
    {
        _target = target;
        _from = from;
        SizeToContent = SizeToContent.WidthAndHeight;
        var rows = new StackPanel { Margin = new Thickness(14, 12, 14, 14) };
        var mine = SnapZones.LayoutOf(screen);
        rows.Children.Add(Caption(mine.Name));
        rows.Children.Add(Picture(mine, screen, 264, 264.0 * screen.Work.H / Math.Max(1, screen.Work.W)));
        rows.Children.Add(Caption(Loc.T("Other places")));
        var others = new WrapPanel { Width = 272, Margin = new Thickness(-4, 0, -4, -4) };
        foreach (var l in ZoneMath.BuiltIn().Where(l => l.Id != mine.Id && l.Id != "four").Take(4))
        {
            l.Gap = mine.Gap;
            var small = Picture(l, screen, 60, 40);
            small.Margin = new Thickness(4);
            small.ToolTip = Loc.T(l.Name);
            others.Children.Add(small);
        }
        rows.Children.Add(others);
        Content = rows;
        _watch.Tick += (_, _) => Watch();
        Closed += (_, _) => { _watch.Stop(); if (_open == this) _open = null; };
    }

    private static TextBlock Caption(string text)
    {
        var t = new TextBlock { Text = text, FontSize = 12, Margin = new Thickness(1, 0, 0, 6), TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 264, HorizontalAlignment = HorizontalAlignment.Left };
        t.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SecondaryText");
        return t;
    }

    /// <summary>A small picture of a layout; each part of it is a button that puts the window there.</summary>
    private Canvas Picture(ZoneLayout layout, SnapZones.Screen screen, double w, double h)
    {
        h = Math.Clamp(h, 40, 170);
        var canvas = new Canvas { Width = w, Height = h, Margin = new Thickness(0, 0, 0, 12) };
        foreach (var z in layout.Zones)
        {
            const double gap = 1.5;
            var part = new Border { Width = Math.Max(4, z.W * w - 2 * gap), Height = Math.Max(4, z.H * h - 2 * gap), CornerRadius = new CornerRadius(w > 100 ? 7 : 4), Cursor = Cursors.Hand };
            part.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
            part.MouseEnter += (_, _) => part.SetResourceReference(Border.BackgroundProperty, "Brush.Accent");
            part.MouseLeave += (_, _) => part.SetResourceReference(Border.BackgroundProperty, "Brush.Track");
            part.MouseLeftButtonUp += (_, _) =>
            {
                Leave();
                if (Win32.IsWindow(_target)) SnapZones.Put(_target, ZoneMath.On(z, screen.Work, layout.Gap));
            };
            Canvas.SetLeft(part, z.X * w + gap);
            Canvas.SetTop(part, z.Y * h + gap);
            canvas.Children.Add(part);
        }
        return canvas;
    }

    private void Open(SnapZones.Screen screen)
    {
        Left = -32000; Top = -32000;
        Show();
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, screen.Work.X, screen.Work.Y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);   // on the right display first: its scale decides the size
        UpdateLayout();
        Win32.GetWindowRect(Handle, out var r);
        int x = Math.Clamp(_from.X - r.Width / 2, screen.Work.X + 8, Math.Max(screen.Work.X + 8, screen.Work.Right - r.Width - 8));
        int y = _from.Y + (int)(16 * screen.Scale);
        if (y + r.Height > screen.Work.Bottom) y = Math.Max(screen.Work.Y, _from.Y - r.Height - (int)(16 * screen.Scale));
        Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, x, y, 0, 0, Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
        _watch.Start();
    }

    /// <summary>Goes away a moment after the pointer left both the menu and the button, and at once when the button is clicked.</summary>
    private void Watch()
    {
        Win32.GetCursorPos(out var p);
        Win32.GetWindowRect(Handle, out var r);
        bool inside = p.X >= r.Left - 10 && p.X < r.Right + 10 && p.Y >= r.Top - 22 && p.Y < r.Bottom + 10;
        bool button = Math.Abs(p.X - _from.X) < 14 && Math.Abs(p.Y - _from.Y) < 14;
        if (!Win32.IsWindow(_target) || (!inside && WindowPlacing.GetAsyncKeyState(1) < 0)) { Leave(); return; }
        if (inside || button) { _outside = 0; return; }
        if (_outside == 0) _outside = Environment.TickCount64;
        else if (Environment.TickCount64 - _outside > 300) Leave();
    }

    private void Leave() { _watch.Stop(); if (_open == this) _open = null; Close(); }
}

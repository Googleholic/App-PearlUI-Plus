using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using PearUI.WindowControls;

namespace PearUI.Widgets;

/// <summary>
/// A small live view of a window the user chose. Windows draws it (a DWM thumbnail), and only while the widget can be seen. A click brings the
/// window to the front. News comes from <see cref="WindowTracker"/>, so nothing runs in between.
/// </summary>
internal sealed class PinnedWindowWidget : WidgetContent
{
    private readonly string _id;
    private readonly Border _place = new();     // where Windows draws
    private readonly Image _still = new() { Stretch = Stretch.Uniform };
    private readonly TextBlock _name = Label(12, FontWeights.SemiBold);
    private readonly TextBlock _hint = Label(12, FontWeights.Normal, "Brush.SecondaryText");
    private IntPtr _thumb, _drawn;
    private bool _resting, _listening, _minimised;

    public PinnedWindowWidget(string size, string id) : base(size)
    {
        _id = id;
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.TextAlignment = TextAlignment.Center;
        _hint.HorizontalAlignment = HorizontalAlignment.Center;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.Margin = new Thickness(0, 6, 0, 0);
        var grid = new Grid { Margin = new Thickness(12, 12, 12, 9) };
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var part in new UIElement[] { _place, _still, _hint }) grid.Children.Add(part);
        Grid.SetRow(_name, 1);
        grid.Children.Add(_name);
        var root = new Grid();
        root.Children.Add(grid);
        Root = root;
        // Its size on the screen, in pixels, is only known once the window is laid out, and again after a move to a display with another scale.
        _place.SizeChanged += (_, _) => Draw();
        root.Loaded += (_, _) =>
        {
            if (Window.GetWindow(root) is { } window) window.DpiChanged += (_, _) => root.Dispatcher.BeginInvoke(() => Draw());
            Refresh();
        };
    }

    public override string Kind => "Window";

    private static Dictionary<string, PinnedWindow> Pins => SettingsStore.Current.PinnedWindows ??= new();
    private PinnedWindow Pin => Pins.TryGetValue(_id, out var p) ? p : null;

    /// <summary>The chosen window while it is there; its number alone could belong to another one by now.</summary>
    private static bool IsOpen(PinnedWindow p)
    {
        var hwnd = new IntPtr(p.Window);
        if (hwnd == IntPtr.Zero || !Win32.IsWindow(hwnd)) return false;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        return pid == p.Process;
    }

    public override void Update(DateTime now)
    {
        Listen(true);
        Refresh();
    }

    public override void Rest(bool resting)
    {
        _resting = resting;
        if (!resting) return;   // Update follows
        Listen(false);
        Release();
    }

    public override void Dispose()
    {
        _resting = true;
        Listen(false);
        Release();
    }

    private void Listen(bool on)
    {
        if (on == _listening) return;
        _listening = on;
        var windows = WindowTracker.Instance;
        if (on) { windows.AppsChanged += Refresh; windows.ForegroundMoved += OnMoved; }
        else { windows.AppsChanged -= Refresh; windows.ForegroundMoved -= OnMoved; }
    }

    private void OnMoved(IntPtr hwnd) { if (Pin is { } p && hwnd == new IntPtr(p.Window)) Draw(); }

    private void Refresh()
    {
        if (_resting) return;
        var pin = Pin;
        bool open = pin != null && IsOpen(pin);
        var hwnd = open ? new IntPtr(pin.Window) : IntPtr.Zero;
        _minimised = open && Win32.IsIconic(hwnd);
        // Windows has no picture of a minimised window: the one from when it went down.
        _still.Source = _minimised ? WindowAnimator.PictureOf(hwnd) : null;
        string title = open ? Win32.GetTitle(hwnd) : null;
        _name.Text = pin == null ? "" : string.IsNullOrWhiteSpace(title) ? pin.App : title;
        _hint.Text = pin == null ? Loc.T("Click to choose a window.")
            : !open ? Loc.T("This window is closed. Click to choose another one.")
            : _minimised && _still.Source == null ? Loc.T("Minimised") : "";
        AccessibleName = Loc.T("Pinned Window") + (_name.Text.Length > 0 ? ", " + _name.Text : "") + (_hint.Text.Length > 0 ? ", " + _hint.Text : "");
        if (open && !_minimised) Draw(hwnd); else Release();
    }

    private void Draw()
    {
        if (!_resting && !_minimised && Pin is { } p && IsOpen(p)) Draw(new IntPtr(p.Window));
    }

    private void Draw(IntPtr hwnd)
    {
        if (Window.GetWindow(Root) is not OverlayWindow window || window.Handle == IntPtr.Zero || _place.ActualWidth < 1 || _place.ActualHeight < 1) return;
        try
        {
            if (_drawn != hwnd) Release();
            if (_thumb == IntPtr.Zero)
            {
                if (Win32.DwmRegisterThumbnail(window.Handle, hwnd, out _thumb) != 0) { _thumb = IntPtr.Zero; return; }
                _drawn = hwnd;
            }
            if (Win32.DwmQueryThumbnailSourceSize(_thumb, out var source) != 0 || source.X <= 0 || source.Y <= 0) return;
            double scale = VisualTreeHelper.GetDpi(_place).DpiScaleX;
            var corner = _place.TransformToAncestor(window).Transform(new Point(0, 0));
            double width = _place.ActualWidth * scale, height = _place.ActualHeight * scale, k = Math.Min(width / source.X, height / source.Y);
            int w = Math.Max(1, (int)(source.X * k)), h = Math.Max(1, (int)(source.Y * k));
            int left = (int)(corner.X * scale + (width - w) / 2), top = (int)(corner.Y * scale + (height - h) / 2);
            var props = new Win32.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = Win32.DWM_TNP_RECTDESTINATION | Win32.DWM_TNP_VISIBLE | Win32.DWM_TNP_OPACITY,
                rcDestination = new Win32.RECT { Left = left, Top = top, Right = left + w, Bottom = top + h },
                opacity = 255,
                fVisible = true,
            };
            Win32.DwmUpdateThumbnailProperties(_thumb, ref props);
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    }

    private void Release()
    {
        if (_thumb != IntPtr.Zero) Win32.DwmUnregisterThumbnail(_thumb);
        _thumb = _drawn = IntPtr.Zero;
    }

    // ---------- choosing one, going to it ----------
    public override void OnClick()
    {
        if (Pin is not { } p || !IsOpen(p))
        {
            Win32.GetCursorPos(out var at);
            if (Choices() is { Count: > 0 } choices) new GlassMenu(choices).ShowAt(at.X, at.Y);
            return;
        }
        var hwnd = new IntPtr(p.Window);
        if (Win32.IsIconic(hwnd)) WindowAnimator.Restore(hwnd, activate: true); else Win32.ActivateWindow(hwnd);
    }

    public override List<GlassMenu.Entry> MenuEntries() => new() { new("Choose Window", Sub: Choices) };

    private List<GlassMenu.Entry> Choices()
    {
        var pin = Pin;
        return WindowTracker.Instance.Apps
            .SelectMany(a => a.Windows.Select(w => (App: a.Name, Window: w)))
            .Where(x => x.Window.Pid != (uint)Environment.ProcessId && !string.IsNullOrWhiteSpace(x.Window.Title))
            .OrderBy(x => x.App, StringComparer.CurrentCultureIgnoreCase).Take(30)
            .Select(x => new GlassMenu.Entry(Short(x.Window.Title), Action: () => Choose(x.App, x.Window), Checked: pin?.Window == x.Window.Hwnd.ToInt64())).ToList();
    }

    private static string Short(string title) => title.Length <= 60 ? title : title[..57].TrimEnd() + "…";

    private void Choose(string app, AppWindow window)
    {
        // Those of widgets that are gone go too.
        var here = (SettingsStore.Current.Widgets ?? new()).Select(w => w.Id).ToHashSet();
        foreach (string id in Pins.Keys.Where(k => !here.Contains(k)).ToList()) Pins.Remove(id);
        Pins[_id] = new PinnedWindow { Window = window.Hwnd.ToInt64(), Process = window.Pid, App = app };
        SettingsStore.Save(raiseEvent: false);
        Refresh();
    }
}

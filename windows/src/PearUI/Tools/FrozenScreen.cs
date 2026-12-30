using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using PearUI.Actions;
using PearUI.Core;
using PearUI.Native;
using PearUI.Screenshots;
using PearUI.Shell;
using PearUI.Tiling;
using Forms = System.Windows.Forms;

namespace PearUI.Tools;

/// <summary>
/// A picture of one screen, laid over that screen, for the tools that look at pixels. There is one window for each screen, so each has the scale of
/// its own screen, and everything is counted in the screen's real pixels. Esc, a right click or another window coming forward ends it.
/// </summary>
internal abstract class FrozenScreen : Window
{
    private static readonly List<FrozenScreen> Open = new();

    protected readonly System.Drawing.Bitmap Shot;
    protected readonly Canvas Marks = new() { IsHitTestVisible = false };
    protected GlassTag Note;
    private readonly Forms.Screen _screen;

    /// <summary>Freezes every screen. Again while the same tool is open: closes it.</summary>
    protected static ActionResult Begin<T>(Func<Forms.Screen, System.Drawing.Bitmap, T> make) where T : FrozenScreen
    {
        if (Open.Count > 0)
        {
            bool same = Open[0] is T;
            Cancel();
            if (same) return ActionResult.Done();
            DwmFlush();   // it is off the screen before the next picture is taken
        }
        var shots = new List<(Forms.Screen Screen, System.Drawing.Bitmap Shot)>();
        try
        {
            // Every screen is photographed before the first window covers one.
            foreach (var s in Forms.Screen.AllScreens) shots.Add((s, TextGrab.Photograph(s.Bounds)));
            foreach (var (screen, shot) in shots) Open.Add(make(screen, shot));
            foreach (var w in Open) w.Show();
            var here = UnderPointer ?? Open[0];
            here.Activate();
            Win32.ActivateWindow(here.Handle);
            here.PointerMoved();
            return ActionResult.Done();
        }
        catch (Exception ex)
        {
            ErrorLog.Note(ex);
            Cancel();
            foreach (var (_, shot) in shots) shot.Dispose();
            return ActionResult.Failed(ex.Message);
        }
    }

    protected static void Cancel()
    {
        var all = Open.ToList();
        Open.Clear();
        foreach (var w in all) w.Close();
    }

    protected static IEnumerable<FrozenScreen> All => Open;
    private static FrozenScreen UnderPointer => Open.FirstOrDefault(w => w._screen.Bounds.Contains(Forms.Cursor.Position));

    private IntPtr Handle => new WindowInteropHelper(this).Handle;
    /// <summary>Pixels for each unit WPF counts in.</summary>
    protected double Kx => Shot.Width / Math.Max(1, ActualWidth);
    protected double Ky => Shot.Height / Math.Max(1, ActualHeight);
    protected TileRect Bounds => new(_screen.Bounds.X, _screen.Bounds.Y, _screen.Bounds.Width, _screen.Bounds.Height);

    /// <summary>The pixel under the pointer, counted from this screen's corner.</summary>
    protected (int X, int Y) Pixel
    {
        get
        {
            var p = Forms.Cursor.Position;
            return PickMath.Inside(p.X - _screen.Bounds.X, p.Y - _screen.Bounds.Y, Shot.Width, Shot.Height);
        }
    }

    protected FrozenScreen(string title, Forms.Screen screen, System.Drawing.Bitmap shot)
    {
        _screen = screen;
        Shot = shot;
        Title = title;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Background = Brushes.Black;
        Cursor = Cursors.Cross;
        WindowStartupLocation = WindowStartupLocation.Manual;

        Picture = ShotStore.FromGdi(shot);
        var root = new Grid();
        var picture = new Image { Source = Picture, Stretch = Stretch.Fill };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.NearestNeighbor);   // pixel for pixel
        root.Children.Add(picture);
        root.Children.Add(Marks);
        Content = root;

        SourceInitialized += (_, _) =>
        {
            Win32.AddExStyle(Handle, Win32.WS_EX_TOOLWINDOW);
            SetProp(Handle, "NonRudeHWND", new IntPtr(1));   // not a full-screen app: the menu bar and the Dock stay as they are
            for (int i = 0; i < 2; i++) Cover();             // twice: the first move can change the window's scale, and WPF then resizes it
        };
        ContentRendered += (_, _) => Cover();
        Deactivated += (_, _) => Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { if (Open.Contains(this) && !Open.Any(w => w.IsActive)) Cancel(); });
        PreviewKeyDown += (_, e) =>
        {
            e.Handled = true;
            var (dx, dy) = e.Key switch { Key.Left => (-1, 0), Key.Right => (1, 0), Key.Up => (0, -1), Key.Down => (0, 1), _ => (0, 0) };
            if (e.Key == Key.Escape) Cancel();
            else if (e.Key == Key.Enter) (UnderPointer ?? this).Chosen();
            else if (dx != 0 || dy != 0) Forms.Cursor.Position = Forms.Cursor.Position + new System.Drawing.Size(dx, dy);   // one pixel at a time
            else e.Handled = false;
        };
        MouseRightButtonUp += (_, _) => Cancel();
        MouseMove += (_, _) =>
        {
            if (!IsActive && !IsMouseCaptured) Activate();   // so Esc works on whichever screen the pointer is
            PointerMoved();
        };
        MouseLeave += (_, _) => { if (!IsMouseCaptured) PointerLeft(); };
        Closed += (_, _) => Shot.Dispose();
    }

    protected System.Windows.Media.Imaging.BitmapSource Picture { get; }

    protected abstract void PointerMoved();
    /// <summary>Enter.</summary>
    protected abstract void Chosen();
    protected virtual void PointerLeft() => Note?.Hide();

    /// <summary>Shows the glass label beside a point of this screen.</summary>
    protected void ShowTag(int x, int y)
    {
        double scale = Win32.GetScaleForScreen(_screen);
        int w = (int)Math.Ceiling(Note.Wide * scale), h = (int)Math.Ceiling(Note.High * scale), gap = (int)Math.Round(20 * scale);
        var (left, top) = PickMath.Beside(Bounds.X + x, Bounds.Y + y, w, h, gap, Bounds);
        Note.Put(this, left, top, w, h);
    }

    private void Cover() => Win32.SetWindowPos(Handle, Win32.HWND_TOPMOST, Bounds.X, Bounds.Y, Bounds.W, Bounds.H, Win32.SWP_NOACTIVATE);

    /// <summary>Closes the frozen screens, puts the text on the clipboard and says so.</summary>
    protected static async void CopyAndClose(string text)
    {
        Cancel();
        bool copied = false;
        try { copied = await WpfThread.Run(() => PlainPaste.Put(new DataObject(DataFormats.UnicodeText, text))); }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
        ShortcutToast.Show(null, copied ? Loc.F("Copied {0}", text) : Loc.T("Another app is using the clipboard. Try again."), longer: !copied);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool SetProp(IntPtr h, string name, IntPtr value);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();
}

/// <summary>A small piece of glass that goes along with the pointer. Clicks go through it.</summary>
internal sealed class GlassTag : OverlayWindow
{
    /// <summary>Its size in units, before the scale of the screen.</summary>
    public double Wide { get; }
    public double High { get; }
    private (int X, int Y, int W, int H) _at;

    public GlassTag(FrameworkElement content, double width, double height) : base(SurfaceKind.Popup, noActivate: true, liquid: true)
    {
        Title = "PearUI Tool";
        FallbackCornerRadius = 16;
        IsHitTestVisible = false;
        Focusable = false;
        WindowStartupLocation = WindowStartupLocation.Manual;
        (Wide, High) = (width, height);
        Width = width;
        Height = height;
        Content = content;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Win32.AddExStyle(Handle, 0x20 /* clicks go through it */);
        for (int i = 0; i < 2; i++) PlacePx(_at.X, _at.Y, _at.W, _at.H);   // twice: the first move can change its scale
    }

    public void Put(Window over, int x, int y, int w, int h)
    {
        _at = (x, y, w, h);
        if (Owner == null) Owner = over;   // stays above it, and closes with it
        if (!IsVisible) Show();
        PlacePx(x, y, w, h);
    }
}

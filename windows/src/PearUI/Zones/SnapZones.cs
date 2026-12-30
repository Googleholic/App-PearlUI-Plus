using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using PearUI.Tiling;

namespace PearUI.Zones;

/// <summary>
/// Hold a key while dragging a window and the screen shows its zones; let go over one and the window takes that place. Windows says when a
/// drag begins and ends; only in between is the pointer looked at. The menu bar's own dragging of windows uses the same zones.
/// </summary>
internal static class SnapZones
{
    internal sealed record Screen(string Id, string Name, TileRect Bounds, TileRect Work, double Scale);

    private const uint MoveStart = 0x000A, MoveEnd = 0x000B;
    private const long ThickFrame = 0x00040000L;

    private static AppSettings S => SettingsStore.Current;
    private static readonly Win32.WinEventDelegate Proc = OnEvent;   // kept alive for as long as the hook is there
    private static IntPtr _hook;
    private static bool _looking;
    private static ZoneOverlay _overlay;
    private static bool _fancyZones;

    private static IntPtr _window;
    private static TileRect _from;
    private static List<Screen> _screens = new();
    private static (Screen Screen, ZoneLayout Layout, List<int> Zones) _over;
    private static readonly Dictionary<IntPtr, (TileRect Zone, int W, int H)> Before = new();   // the size a window had before it went into a zone

    /// <summary>Layouts or displays changed.</summary>
    public static event Action Changed;
    public static void Tell() { SettingsStore.Save(); Changed?.Invoke(); }

    public static void Start()
    {
        SettingsStore.Changed += () => System.Windows.Application.Current?.Dispatcher.BeginInvoke(Apply);
        Apply();
    }

    public static void Stop()
    {
        if (_hook != IntPtr.Zero) Win32.UnhookWinEvent(_hook);
        _hook = IntPtr.Zero;
        End();
    }

    private static void Apply()
    {
        if (S.SnapZones == (_hook != IntPtr.Zero)) return;
        if (!S.SnapZones) { Stop(); return; }
        _hook = Win32.SetWinEventHook(MoveStart, MoveEnd, IntPtr.Zero, Proc, 0, 0, Win32.WINEVENT_OUTOFCONTEXT | Win32.WINEVENT_SKIPOWNPROCESS);
        LookForFancyZones();
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(Prepare, DispatcherPriority.ApplicationIdle);
    }

    private static void Prepare()
    {
        if (_hook == IntPtr.Zero || _window != IntPtr.Zero) return;
        Win32.GetCursorPos(out var p);
        var screens = Screens();
        if ((screens.FirstOrDefault(s => s.Bounds.Contains(p.X, p.Y)) ?? screens.FirstOrDefault()) is { } screen) (_overlay ??= new ZoneOverlay()).Prepare(screen, LayoutOf(screen));
    }

    /// <summary>With every picture the display draws, and only during a drag: a timer comes later than the pointer.</summary>
    private static void Follow(bool on)
    {
        if (on == _looking) return;
        _looking = on;
        if (on) System.Windows.Media.CompositionTarget.Rendering += Look; else System.Windows.Media.CompositionTarget.Rendering -= Look;
    }

    // ---------- layouts

    public static List<ZoneLayout> All() => S.ZoneLayouts.Concat(ZoneMath.BuiltIn()).ToList();

    public static List<Screen> Screens() => WindowPlacing.Screens()
        .Select(s => new Screen(s.Id, s.Name, Rect(s.Bounds), Rect(s.Work), s.Scale)).OrderBy(s => s.Bounds.X).ThenBy(s => s.Bounds.Y).ToList();

    public static ZoneLayout LayoutOf(Screen screen)
    {
        var all = All();
        // What was chosen for this display, then what its model had in FancyZones.
        return (S.ZoneScreens.TryGetValue(screen.Id, out var id) ? all.FirstOrDefault(l => l.Id == id) : null)
            ?? (screen.Id.Split('#') is { Length: > 2 } parts && S.ZoneScreens.TryGetValue(parts[1].ToUpperInvariant(), out id) ? all.FirstOrDefault(l => l.Id == id) : null)
            ?? all.First(l => l.Id == (screen.Bounds.H > screen.Bounds.W ? "rows" : "thirds"));
    }

    private static string FancyFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "PowerToys", "FancyZones");
    public static bool HasFancyZones => File.Exists(Path.Combine(FancyFolder, "custom-layouts.json"));

    /// <summary>Takes over the layouts made in FancyZones and which display has which. Those brought over before are replaced. Returns how many there are.</summary>
    public static int Import()
    {
        static string Text(string name) { try { return File.ReadAllText(Path.Combine(FancyFolder, name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; } }
        var found = FancyZonesImport.Read(Text("custom-layouts.json"), Text("applied-layouts.json"), DesktopState.Current);
        if (found.Layouts.Count == 0) return 0;
        S.ZoneLayouts.RemoveAll(l => found.Layouts.Any(f => f.Id == l.Id));
        S.ZoneLayouts.AddRange(found.Layouts);
        // By model, not by the displays there are now: one that is asleep or unplugged has no name, and finds its layout when it is back.
        foreach (var (model, id) in found.Screens)
        {
            S.ZoneScreens[model.ToUpperInvariant()] = id;
            foreach (var chosen in S.ZoneScreens.Keys.Where(k => k.Contains("#" + model + "#", StringComparison.OrdinalIgnoreCase)).ToList()) S.ZoneScreens.Remove(chosen);
        }
        Tell();
        return found.Layouts.Count;
    }

    // ---------- the key

    private static void LookForFancyZones() => Task.Run(() =>
    {
        try { var all = Process.GetProcessesByName("PowerToys.FancyZones"); _fancyZones = all.Length > 0; foreach (var p in all) p.Dispose(); }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    });

    /// <summary>The name of the key that shows the zones now.</summary>
    public static string Key => S.SnapZonesKey is "Shift" or "Ctrl" or "Alt" ? S.SnapZonesKey : _fancyZones ? "Ctrl" : "Shift";
    private static bool KeyDown => WindowPlacing.GetAsyncKeyState(Key switch { "Ctrl" => 0x11, "Alt" => 0x12, _ => 0x10 }) < 0;

    // ---------- dragging

    private static void OnEvent(IntPtr hook, uint ev, IntPtr hwnd, int idObject, int idChild, uint thread, uint time)
    {
        if (idObject != Win32.OBJID_WINDOW || idChild != 0 || hwnd == IntPtr.Zero) return;
        try { if (ev == MoveStart) Begin(hwnd); else if (hwnd == _window) { Win32.GetCursorPos(out var p); Drop(hwnd, p, KeyDown); } }
        catch (Exception quiet) { ErrorLog.Note(quiet); End(); }
    }

    private static bool Begin(IntPtr hwnd)
    {
        End();
        LookForFancyZones();   // for the next drag: it may have been started or closed
        if ((Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE).ToInt64() & ThickFrame) == 0) return false;
        Win32.GetWindowThreadProcessId(hwnd, out uint pid);
        if (WindowPlacing.IsOutOfReach(pid)) return false;
        _window = hwnd;
        _from = Rect(Win32.GetFrameBounds(hwnd));
        _screens = Screens();
        foreach (var gone in Before.Keys.Where(h => !Win32.IsWindow(h)).ToList()) Before.Remove(gone);
        Follow(true);
        return true;
    }

    private static void Look(object sender, EventArgs e)
    {
        if (_window == IntPtr.Zero || !Win32.IsWindow(_window)) { End(); return; }
        Win32.GetCursorPos(out var p);
        Over(p.X, p.Y, KeyDown);
    }

    private static bool Over(int x, int y, bool key)
    {
        // An edge is being pulled: the opposite one stayed where it was. A maximised window changes its size when it is dragged off, but keeps no edge.
        var now = Rect(Win32.GetFrameBounds(_window));
        bool resizing = (now.W != _from.W && (now.X == _from.X || now.Right == _from.Right)) || (now.H != _from.H && (now.Y == _from.Y || now.Bottom == _from.Bottom));
        var screen = key && !resizing ? _screens.FirstOrDefault(s => s.Bounds.Contains(x, y)) : null;
        if (screen == null)
        {
            _over = default;
            _overlay?.Leave();
            return false;
        }
        var layout = LayoutOf(screen);
        int cx = Math.Clamp(x, screen.Work.X, screen.Work.Right - 1), cy = Math.Clamp(y, screen.Work.Y, screen.Work.Bottom - 1);   // over the bar or the Dock: the zone beside it
        _over = (screen, layout, ZoneMath.At(layout, screen.Work, cx, cy));
        (_overlay ??= new ZoneOverlay()).Over(screen, layout, _over.Zones, _window);
        return true;
    }

    private static void Drop(IntPtr hwnd, Win32.POINT p, bool key)
    {
        bool zones = Over(p.X, p.Y, key);
        var (screen, layout, chosen) = _over;
        var from = _from;
        End();
        if (zones && chosen?.Count > 0) { Put(hwnd, ZoneMath.Around(layout, chosen, screen.Work), from); return; }

        // Dragged out of its zone: it gets the size back that it had before, under the pointer.
        if (!Before.TryGetValue(hwnd, out var was) || !from.Near(was.Zone, 4)) return;
        var now = Rect(Win32.GetFrameBounds(hwnd));
        if (now.Near(from, 4) || Math.Abs(now.W - from.W) > 2 || Math.Abs(now.H - from.H) > 2 || Win32.IsZoomed(hwnd)) return;
        Before.Remove(hwnd);
        double along = Math.Clamp((double)(p.X - now.X) / Math.Max(1, now.W), 0, 1);
        WindowPlacing.Move(hwnd, p.X - (int)(was.W * along), now.Y, was.W, was.H);
    }

    /// <summary>Puts a window in a zone and remembers the size it had.</summary>
    public static void Put(IntPtr hwnd, TileRect zone, TileRect? had = null)
    {
        var from = had ?? Rect(Win32.GetFrameBounds(hwnd));
        if (Win32.IsZoomed(hwnd) && WindowPlacing.TryNormal(hwnd, out var normal)) from = Rect(normal);
        if (Before.TryGetValue(hwnd, out var was) && from.Near(was.Zone, 4)) Before[hwnd] = (zone, was.W, was.H);   // from one zone to another
        else Before[hwnd] = (zone, from.W, from.H);
        WindowActions.MoveTo(hwnd, zone.X, zone.Y, zone.W, zone.H);
    }

    private static void End()
    {
        Follow(false);
        _window = IntPtr.Zero;
        _over = default;
        _overlay?.Leave();
    }

    // ---------- for the menu bar, which drags windows itself

    /// <summary>The window is being dragged by the menu bar. True while the zones show, so that the bar's own preview stays away.</summary>
    public static bool Dragging(IntPtr hwnd, Win32.POINT p)
    {
        if (!S.SnapZones) return false;
        if (_window != hwnd) { if (!Begin(hwnd)) return false; Follow(false); }
        return Over(p.X, p.Y, KeyDown);
    }

    /// <summary>Let go. True when a zone took the window.</summary>
    public static bool Dropped(IntPtr hwnd)
    {
        if (_window != hwnd || hwnd == IntPtr.Zero) return false;
        bool taken = _over.Zones?.Count > 0;
        if (taken) { Win32.GetCursorPos(out var p); Drop(hwnd, p, true); } else End();
        return taken;
    }

    // ---------- keys

    /// <summary>The window in front goes to the next or the previous zone of its display.</summary>
    public static void Step(int step)
    {
        IntPtr hwnd = WindowActions.Target();
        if (hwnd == IntPtr.Zero || (Win32.GetWindowLongPtr(hwnd, Win32.GWL_STYLE).ToInt64() & ThickFrame) == 0) return;
        var frame = Rect(Win32.GetFrameBounds(hwnd));
        var screens = Screens();
        var screen = screens.FirstOrDefault(s => s.Bounds.Contains(frame.X + frame.W / 2, frame.Y + frame.H / 2)) ?? screens.FirstOrDefault();
        if (screen == null) return;
        var layout = LayoutOf(screen);
        int next = ZoneMath.Next(layout, screen.Work, frame, step);
        if (next >= 0) Put(hwnd, ZoneMath.On(layout.Zones[next], screen.Work, layout.Gap));
    }

    /// <summary>Opens the editor for the display the pointer is on.</summary>
    public static void Edit()
    {
        Win32.GetCursorPos(out var p);
        var screens = Screens();
        if ((screens.FirstOrDefault(s => s.Bounds.Contains(p.X, p.Y)) ?? screens.FirstOrDefault()) is { } screen) ZoneEditor.Open(screen);
    }

    private static TileRect Rect(Win32.RECT r) => new(r.Left, r.Top, r.Width, r.Height);
}

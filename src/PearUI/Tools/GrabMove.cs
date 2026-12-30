using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;
using PearUI.Tiling;

namespace PearUI.Tools;

/// <summary>
/// Hold Alt (or the Windows key) and drag anywhere in a window to move it; with the right button, to resize it from the nearest corner.
///
/// The mouse hook is there only while this is switched on. It keeps track of the buttons and hands everything else to a thread of its own, which
/// waits for the window that is moved, so a slow program holds up neither the mouse nor PearUI. A press is kept from the program below only with
/// the key held, over a window that can be moved; when it was a click after all, the program gets it.
/// </summary>
internal sealed class GrabMove
{
    private const int WM_MOUSEMOVE = 0x200, WM_LBUTTONDOWN = 0x201, WM_LBUTTONUP = 0x202, WM_RBUTTONDOWN = 0x204, WM_RBUTTONUP = 0x205;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;
    private const byte Mask = 0xE8;                          // a key no keyboard has
    private const int AnswerWithin = 40;                     // milliseconds the hook waits to hear whether a window can be moved
    private static readonly IntPtr Mine = new(0x50454152);   // marks the clicks given back, so that they are not taken again
    private const uint Follow = Win32.SWP_NOZORDER | Win32.SWP_NOACTIVATE | Win32.SWP_NOOWNERZORDER | Win32.SWP_ASYNCWINDOWPOS;

    [StructLayout(LayoutKind.Sequential)] private struct MSLLHOOKSTRUCT { public Win32.POINT pt; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct MOUSEINPUT { public int dx, dy; public uint mouseData, flags, time; public IntPtr extra; }
    [StructLayout(LayoutKind.Sequential)] private struct INPUT { public int type; public MOUSEINPUT mouse; }   // the mouse is the largest of the three kinds
    private delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint SendInput(int count, INPUT[] inputs, int size);
    [DllImport("dwmapi.dll")] private static extern int DwmFlush();

    // ---------------------------------------------------------------- on and off
    private static GrabMove _current;
    private static bool _winUsed;   // hook thread only

    /// <summary>Switches it on with this key ("alt" or "win"), or off with null. UI thread.</summary>
    public static void Use(string key)
    {
        bool win = key == "win";
        if (key != null && _current != null && _current._win == win) return;
        _current?.Stop();
        _current = null;
        if (key == null) return;
        var made = new GrabMove(win);
        if (made.Start()) _current = made;
    }

    /// <summary>This window is being dragged now: nothing else should put it anywhere. Any thread.</summary>
    public static bool Holds(IntPtr window) => _current is { } c && window != IntPtr.Zero && Volatile.Read(ref c._held) == window;

    /// <summary>The Windows key that is let go now was held for a drag, so it opens nothing. Once for each time. Hook thread.</summary>
    public static bool UsedWindowsKey()
    {
        bool used = _winUsed;
        _winUsed = false;
        return used;
    }

    private readonly bool _win;
    private readonly HookProc _proc;   // kept: Windows holds on to it
    private readonly GrabGesture _gesture = new();   // hook thread
    private readonly ConcurrentQueue<Action> _work = new();
    private readonly AutoResetEvent _signal = new(false);
    private IntPtr _hook, _asked, _held;
    private long _pointer;             // the latest place, both numbers in one
    private volatile bool _stop, _forget;

    private GrabMove(bool win)
    {
        _win = win;
        _proc = OnMouse;
    }

    private bool Start()
    {
        _hook = InputHookThread.Install(14 /* WH_MOUSE_LL */, _proc);
        if (_hook == IntPtr.Zero) return false;
        new Thread(Work) { IsBackground = true, Name = "PearUI grab and move" }.Start();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        return true;
    }

    private void Stop()
    {
        SystemEvents.SessionSwitch -= OnSessionSwitch;
        InputHookThread.Uninstall(_hook);
        _stop = true;
        _signal.Set();
    }

    /// <summary>The PC was locked: a button let go on the lock screen is never seen here.</summary>
    private void OnSessionSwitch(object sender, SessionSwitchEventArgs e) => _forget = true;

    // ---------------------------------------------------------------- the hook's thread
    private IntPtr OnMouse(int code, IntPtr wParam, IntPtr lParam)
    {
        if (code >= 0)
        {
            int message = (int)wParam;
            if (message == WM_MOUSEMOVE) { if (_gesture.Busy) Moved(lParam); }
            else if (message is WM_LBUTTONDOWN or WM_LBUTTONUP or WM_RBUTTONDOWN or WM_RBUTTONUP && Button(message, lParam)) return 1;
        }
        return CallNextHookEx(IntPtr.Zero, code, wParam, lParam);
    }

    private void Moved(IntPtr lParam)
    {
        if (_forget) { Forget(); return; }
        var at = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam).pt;
        var act = _gesture.Move(at.X, at.Y);
        if (act == GrabDo.None) return;
        Volatile.Write(ref _pointer, Pack(at));
        if (act == GrabDo.Begin)
        {
            if (_win) _winUsed = true;
            var (window, right, x, y) = (_asked, _gesture.Right, _gesture.X, _gesture.Y);
            _work.Enqueue(() => Begin(window, right, x, y));
        }
        _signal.Set();
    }

    /// <summary>True: the program below doesn't get it.</summary>
    private bool Button(int message, IntPtr lParam)
    {
        var info = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
        if (info.extra == Mine) return false;
        if (_forget) Forget();
        bool right = message is WM_RBUTTONDOWN or WM_RBUTTONUP;
        var (swallow, act) = message is WM_LBUTTONDOWN or WM_RBUTTONDOWN
            ? _gesture.Down(right, info.pt.X, info.pt.Y, !_gesture.Busy && KeyHeld() && Ask(info.pt, right))
            : _gesture.Up(right);
        if (act == GrabDo.End) Hand(End);
        else if (act == GrabDo.Click) Hand(() => GiveBack(right));
        return swallow;
    }

    private void Forget()
    {
        _forget = false;
        if (!_gesture.Busy) return;
        _gesture.Reset();
        Hand(End);
    }

    /// <summary>The chosen key and no other: Ctrl+Alt+click and the like belong to the program.</summary>
    private bool KeyHeld()
    {
        bool alt = Down(VK_MENU), win = Down(VK_LWIN) || Down(VK_RWIN);
        return alt != win && win == _win && !Down(VK_CONTROL) && !Down(VK_SHIFT);
    }

    private static bool Down(int key) => WindowPlacing.GetAsyncKeyState(key) < 0;

    /// <summary>Whether the window there can be moved. Finding out can mean looking at a program's files, so that happens on the other thread; without a quick answer the press goes to the program.</summary>
    private bool Ask(Win32.POINT at, bool size)
    {
        var answer = new TaskCompletionSource<IntPtr>(TaskCreationOptions.RunContinuationsAsynchronously);
        Hand(() => answer.TrySetResult(WindowAt(at, size)));
        if (!answer.Task.Wait(AnswerWithin) || answer.Task.Result == IntPtr.Zero) return false;
        _asked = answer.Task.Result;
        return true;
    }

    private void Hand(Action work)
    {
        _work.Enqueue(work);
        _signal.Set();
    }

    private static long Pack(Win32.POINT p) => ((long)p.X << 32) | (uint)p.Y;

    // ---------------------------------------------------------------- the thread that moves
    private bool _active, _size;
    private (double X, double Y) _part;
    private (bool Left, bool Top) _corner;
    private int _fromX, _fromY;
    private TileRect _start, _last;
    private TileSize _least;

    private void Work()
    {
        while (true)
        {
            _signal.WaitOne();
            if (_stop) break;
            try
            {
                while (_work.TryDequeue(out var next)) next();
                if (_active) Track(wait: true);
            }
            catch (Exception quiet) { ErrorLog.Note(quiet); }
        }
        Volatile.Write(ref _held, IntPtr.Zero);
    }

    private static IntPtr WindowAt(Win32.POINT at, bool size)
    {
        try
        {
            var h = Win32.GetAncestor(Win32.WindowFromPoint(at), Win32.GA_ROOT);
            if (h == IntPtr.Zero || h == Win32.GetShellWindow() || Win32.IsIconic(h)) return IntPtr.Zero;
            Win32.GetWindowThreadProcessId(h, out uint pid);
            if (pid == (uint)Environment.ProcessId) return IntPtr.Zero;
            if (!GrabMath.CanGrab(Win32.GetClass(h), Win32.GetWindowLongPtr(h, Win32.GWL_STYLE).ToInt64(), Win32.GetWindowLongPtr(h, Win32.GWL_EXSTYLE).ToInt64(), size)) return IntPtr.Zero;
            return GameDetector.IsGameWindow(h) || WindowPlacing.IsOutOfReach(pid) || WindowPlacing.IsHungAppWindow(h) ? IntPtr.Zero : h;
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); return IntPtr.Zero; }
    }

    private static TileRect Rect(IntPtr window) => Win32.GetWindowRect(window, out var r) ? new(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top) : default;

    private void Begin(IntPtr window, bool size, int x, int y)
    {
        Win32.PressKeys(Mask);   // the key was not tapped by itself: no window menu for Alt, no Start for the Windows key
        if (!Win32.IsWindow(window) || !Win32.Answers(window)) return;
        // With Alt held Windows lets any program bring a window forward. ActivateWindow taps Alt for that, which here would let go of it.
        if (_win) Win32.ActivateWindow(window); else Win32.SetForegroundWindow(window);
        Tiler.Release(window);   // placed by hand from now on
        Volatile.Write(ref _held, window);

        var before = Rect(window);
        _part = GrabMath.Part(before, x, y);
        if (Win32.IsZoomed(window))
        {
            // For the size it stays as large as it was and only stops being maximised; to move, it goes back to its own size, under the pointer.
            var to = before;
            if (!size && WindowPlacing.TryNormal(window, out var normal))
            {
                var (left, top) = GrabMath.Follow(_part, x, y, normal.Width, normal.Height);
                to = new(left, top, normal.Width, normal.Height);
            }
            Win32.ShowWindowAsync(window, Win32.SW_SHOWNOACTIVATE);
            Win32.SetWindowPos(window, IntPtr.Zero, to.X, to.Y, to.W, to.H, Follow);
            if (!Win32.Answers(window) || Win32.IsZoomed(window)) { Volatile.Write(ref _held, IntPtr.Zero); return; }
        }
        _start = _last = Rect(window);
        (_size, _fromX, _fromY) = (size, x, y);
        if (size)
        {
            _corner = GrabMath.Corner(_start, x, y);
            var seen = Win32.GetFrameBounds(window);
            var (w, h) = WindowPlacing.MinSize(window);   // of what is seen; the window has invisible edges around that
            _least = new(w + Math.Max(0, _start.W - seen.Width), h + Math.Max(0, _start.H - seen.Height));
        }
        _active = true;
    }

    private void Track(bool wait)
    {
        long p = Volatile.Read(ref _pointer);
        int x = (int)(p >> 32), y = (int)p;
        var window = _held;
        if (!Win32.IsWindow(window)) { Over(); return; }
        TileRect to;
        if (_size) to = GrabMath.Resize(_start, _corner, x - _fromX, y - _fromY, _least);
        else
        {
            var now = Rect(window);
            var (left, top) = GrabMath.Follow(_part, x, y, now.W, now.H);
            to = new(left, top, now.W, now.H);
        }
        if (to == _last) return;
        _last = to;
        Win32.SetWindowPos(window, IntPtr.Zero, to.X, to.Y, to.W, to.H, _size ? Follow : Follow | Win32.SWP_NOSIZE);
        if (!wait) return;
        // The next step comes when the window has done this one and it is on the screen: no queue builds up in a slow program.
        Win32.Answers(window);
        DwmFlush();
    }

    private void End()
    {
        if (!_active) { Over(); return; }
        Track(wait: false);
        Over();
    }

    private void Over()
    {
        _active = false;
        Volatile.Write(ref _held, IntPtr.Zero);
    }

    /// <summary>It was a click: the program gets it after all, where the pointer is.</summary>
    private static void GiveBack(bool right)
    {
        if (System.Windows.Forms.SystemInformation.MouseButtonsSwapped) right = !right;   // what is sent means the buttons themselves, and Windows swaps them
        INPUT One(uint flags) => new() { type = 0, mouse = new() { flags = flags, extra = Mine } };
        SendInput(2, right ? new[] { One(0x0008), One(0x0010) } : new[] { One(0x0002), One(0x0004) }, Marshal.SizeOf<INPUT>());
    }
}

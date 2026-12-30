using PearUI.Core;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.Tools;

/// <summary>Keeps the window in front above all others, or lets it go again. What it changed is undone when PearUI quits.</summary>
internal static class AlwaysOnTop
{
    private const uint Quietly = Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE;
    private static readonly TopmostRecord Record = new();   // locked: it is used on several threads

    public static Task<ActionResult> Toggle()
    {
        var window = WindowActions.Target();
        return window == IntPtr.Zero ? Task.FromResult(WindowActions.NoWindow) : Task.Run(() => Toggle(window));
    }

    private static ActionResult Toggle(IntPtr window)
    {
        // A dialog goes with the window it belongs to. Some programs have an owner nobody can see.
        var owner = Win32.GetAncestor(window, Win32.GA_ROOTOWNER);
        if (owner != IntPtr.Zero && Win32.IsWindowVisible(owner)) window = owner;
        if (GameDetector.IsGameWindow(window)) return ActionResult.Failed(Loc.T("Games and full-screen windows are left alone."));
        if (Look(window) is not { } before) return WindowActions.NoWindow;
        if (!Win32.Answers(window)) return ActionResult.Failed(Loc.T("The window doesn't answer."));

        bool top = !before.Topmost;
        Win32.SetWindowPos(window, top ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST, 0, 0, 0, 0, Quietly);
        if (Look(window)?.Topmost != top) return ActionResult.Failed(Loc.T("Windows doesn't allow changing this window. It may be running as administrator."));
        lock (Record)
        {
            Record.Tidy(h => Look((IntPtr)h));
            Record.Changed((long)window, before.Thread, before.Topmost, top);
        }
        return ActionResult.Done(Loc.T(top ? "The window stays on top" : "The window no longer stays on top"));
    }

    private static (uint Thread, bool Topmost)? Look(IntPtr window)
    {
        uint thread = Win32.GetWindowThreadProcessId(window, out _);
        return thread == 0 ? null : (thread, (Win32.GetWindowLongPtr(window, Win32.GWL_EXSTYLE).ToInt64() & Win32.WS_EX_TOPMOST) != 0);
    }

    /// <summary>Every window is as it was, unless its own program has changed it since. Doesn't wait for any of them.</summary>
    public static void Undo()
    {
        List<(long Window, bool Topmost)> back;
        lock (Record)
        {
            if (Record.Count == 0) return;
            back = Record.Undo(h => Look((IntPtr)h));
        }
        foreach (var (window, topmost) in back)
            Win32.SetWindowPos((IntPtr)window, topmost ? Win32.HWND_TOPMOST : Win32.HWND_NOTOPMOST, 0, 0, 0, 0, Quietly | Win32.SWP_ASYNCWINDOWPOS);
    }
}

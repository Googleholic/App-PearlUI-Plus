using System.Windows;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.Tools;

/// <summary>The tools of Settings → Shortcuts → Tools: what each does as a shortcut action, and switching them on and off.</summary>
internal static class ToolHost
{
    private const string Group = "Tools";
    private static readonly Dictionary<string, Func<AppSettings, bool>> Switches = new();

    public static void Start()
    {
        SettingsStore.Changed += () => Application.Current?.Dispatcher.BeginInvoke(Apply);
        Apply();
    }

    /// <summary>PearUI quits: no hook, no window left on top, and the PC may sleep.</summary>
    public static void Stop()
    {
        GrabMove.Use(null);
        AlwaysOnTop.Undo();
        KeepAwake.Stop();
    }

    private static void Apply()
    {
        var s = SettingsStore.Current;
        GrabMove.Use(s.ToolGrabMove ? s.ToolGrabKey == "win" ? "win" : "alt" : null);
        if (!s.ToolAlwaysOnTop) AlwaysOnTop.Undo();
        if (s.ToolKeepAwake) KeepAwake.Refresh(); else if (KeepAwake.Plan.On) KeepAwake.Stop();
    }

    internal static IEnumerable<ShortcutAction> ShortcutActions() => new[]
    {
        Tool("tool-color", "Pick a color from the screen", s => s.ToolColorPicker, () => Task.FromResult(ColorPicker.Start())),
        Tool("tool-ruler", "Measure something on the screen", s => s.ToolRuler, () => Task.FromResult(ScreenRuler.Start())),
        Tool("tool-awake", "Keep the PC awake, or let it sleep again", s => s.ToolKeepAwake, () => Task.FromResult(KeepAwake.Toggle())),
        Tool("tool-awake-30", "Keep the PC awake for 30 minutes", s => s.ToolKeepAwake, () => Task.FromResult(KeepAwake.For(30))),
        Tool("tool-awake-60", "Keep the PC awake for 1 hour", s => s.ToolKeepAwake, () => Task.FromResult(KeepAwake.For(60))),
        Tool("tool-awake-120", "Keep the PC awake for 2 hours", s => s.ToolKeepAwake, () => Task.FromResult(KeepAwake.For(120))),
        Tool("tool-awake-off", "Let the PC sleep again", s => s.ToolKeepAwake, () => Task.FromResult(KeepAwake.Stop())),
        Tool("tool-ontop", "Keep the window on top, or let it go again", s => s.ToolAlwaysOnTop, AlwaysOnTop.Toggle),
        Tool("tool-grab", "Turn grab and move on or off", _ => true, ToggleGrab),
        Tool("tool-paste-plain", "Paste as plain text", s => s.ToolPastePlain, PlainPaste.Run),
    };

    /// <summary>Whether an action's switch is on; the ones that are off are not offered in search.</summary>
    internal static bool IsOn(string id) => Switches.TryGetValue(id, out var on) && on(SettingsStore.Current);

    private static ShortcutAction Tool(string id, string title, Func<AppSettings, bool> on, Func<Task<ActionResult>> run)
    {
        Switches[id] = on;
        Task<ActionResult> Do() => on(SettingsStore.Current) ? run() : Task.FromResult(ActionResult.Failed(Loc.T("Switch this tool on first, in Settings → Shortcuts → Tools.")));
        return new() { Id = id, Group = Group, Title = title, SaysResult = true, Do = _ => Do(), Run = _ => Tell(Do) };
    }

    private static async void Tell(Func<Task<ActionResult>> run)
    {
        try
        {
            var result = await run();
            if (result.Message != null) ShortcutToast.Show(null, result.Message, longer: !result.Ok);
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    }

    private static Task<ActionResult> ToggleGrab()
    {
        bool on = SettingsStore.Current.ToolGrabMove = !SettingsStore.Current.ToolGrabMove;
        SettingsStore.Save();
        return Task.FromResult(ActionResult.Done(Loc.T(on ? "Grab and move is on" : "Grab and move is off")));
    }
}

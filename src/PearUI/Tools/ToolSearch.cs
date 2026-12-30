using PearUI.Actions;
using PearUI.Core;
using PearUI.Launcher;
using PearUI.Shell;

namespace PearUI.Tools;

/// <summary>The tools that are switched on, as results in search.</summary>
internal static class ToolSearch
{
    private static readonly Dictionary<string, string> Also = new()
    {
        ["tool-color"] = "colour color picker eyedropper hex rgb hsl", ["tool-ruler"] = "ruler measure size pixels", ["tool-awake"] = "keep awake caffeine no sleep",
        ["tool-awake-30"] = "keep awake 30", ["tool-awake-60"] = "keep awake hour", ["tool-awake-120"] = "keep awake hours", ["tool-awake-off"] = "keep awake off stop",
        ["tool-ontop"] = "always on top pin window", ["tool-grab"] = "grab move drag window", ["tool-paste-plain"] = "paste plain text unformatted",
    };

    private static readonly Lazy<List<(ShortcutAction Action, ActionQuery.Words Words)>> List = new(() => ShortcutActions.All
        .Where(a => Also.ContainsKey(a.Id)).Select(a => (a, new ActionQuery.Words(a.Title, Also[a.Id]))).ToList());

    public static void AddTo(List<SearchResult> to, string query, FrontSelection front)
    {
        if (query.Length < 3) return;
        foreach (var (action, words) in List.Value)
        {
            bool onWindow = action.Id is "tool-ontop" or "tool-paste-plain";
            if (!ToolHost.IsOn(action.Id) || onWindow && front.Window == IntPtr.Zero) continue;
            double score = ActionQuery.Match(words, query, false, out _);
            if (score <= 0) continue;
            to.Add(new SearchResult
            {
                Title = Loc.T(action.Title), Category = Loc.T("Action"), Glyph = "\uE90F", Score = score - 5,
                Execute = () => { if (onWindow) SearchActions.OnWindow(front.Window, action); else Run(action); },
            });
        }
    }

    private static async void Run(ShortcutAction action)
    {
        try
        {
            if (action.Id is "tool-color" or "tool-ruler") await Task.Delay(300);   // search is off the screen by then
            action.Run("");
        }
        catch (Exception quiet) { ErrorLog.Note(quiet); }
    }
}

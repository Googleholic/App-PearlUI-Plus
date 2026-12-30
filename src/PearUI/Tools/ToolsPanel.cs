using System.Windows;
using System.Windows.Controls;
using PearUI.Core;
using static PearUI.Automation.PanelParts;

namespace PearUI.Tools;

/// <summary>Settings → Shortcuts: the tools, each with its switch.</summary>
internal static class ToolsPanel
{
    private static AppSettings S => SettingsStore.Current;

    public static FrameworkElement Create()
    {
        var rows = new StackPanel();
        var follow = new List<Action>();   // brings the panel up to date when something else changed a setting

        CheckBox Switched(string name, Func<bool> get, Action<bool> set)
        {
            var s = Switch(get(), name, on => { set(on); SettingsStore.Save(); });
            follow.Add(() => s.IsChecked = get());
            return s;
        }
        Grid Add(string name, string about, params FrameworkElement[] controls)
        {
            if (rows.Children.Count > 0) rows.Children.Add(new Separator());
            var row = Row(name, about, Beside(controls));
            rows.Children.Add(row);
            return row;
        }

        string color = Loc.T("Color picker"), ruler = Loc.T("Screen ruler"), awake = Loc.T("Keep awake"), screen = Loc.T("Keep the screen on too"),
            top = Loc.T("Always on top"), grab = Loc.T("Grab and move"), plain = Loc.T("Paste as plain text");

        Add(color, Loc.T("Freezes the screen and enlarges what is under the pointer. A click copies the color."),
            Combo(Loc.T("What is copied"), new[] { ("hex", "HEX"), ("rgb", "RGB"), ("hsl", "HSL") }, S.ToolColorFormat, v => { S.ToolColorFormat = v; SettingsStore.Save(); }),
            Switched(color, () => S.ToolColorPicker, on => S.ToolColorPicker = on));
        Add(ruler, Loc.T("Drag over something to see its size in pixels. A click copies it."), Switched(ruler, () => S.ToolRuler, on => S.ToolRuler = on));

        var awakeRow = Add(awake, Loc.T("The PC doesn't go to sleep by itself: until you switch it off, or for 30 minutes, 1 hour or 2 hours."), Switched(awake, () => S.ToolKeepAwake, on => S.ToolKeepAwake = on));
        var state = Styled(new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) }, "Hint");
        ((StackPanel)awakeRow.Children[0]).Children.Add(state);
        follow.Add(() =>
        {
            var plan = KeepAwake.Plan;
            state.Text = plan.On ? KeepAwake.Describe(plan) : "";
            state.Visibility = plan.On ? Visibility.Visible : Visibility.Collapsed;
        });
        Add(screen, null, Switched(screen, () => S.ToolKeepAwakeScreen, on => S.ToolKeepAwakeScreen = on));

        Add(top, Loc.T("Keeps the window in front above the others. When PearUI quits, every window is as it was."), Switched(top, () => S.ToolAlwaysOnTop, on => S.ToolAlwaysOnTop = on));
        Add(grab, Loc.T("Hold the key and drag anywhere in a window to move it; drag with the right button to resize it. Games, full-screen windows and programs that run as administrator are left alone."),
            Combo(Loc.T("Key to hold"), new[] { ("alt", "Alt"), ("win", Loc.T("Windows key")) }, S.ToolGrabKey, v => { S.ToolGrabKey = v; SettingsStore.Save(); }),
            Switched(grab, () => S.ToolGrabMove, on => S.ToolGrabMove = on));
        Add(plain, Loc.T("Pastes only the words, without fonts, colors or links. The clipboard then holds the plain text."), Switched(plain, () => S.ToolPastePlain, on => S.ToolPastePlain = on));

        var panel = new StackPanel();
        panel.Children.Add(Label(Loc.T("TOOLS")));
        panel.Children.Add(Card(rows));
        panel.Children.Add(Hint(Loc.T("Switch a tool on, then give it a shortcut above, find it in search or use it in a rule. None has a key until you choose one.")));
        Keep(panel, () => follow.ForEach(f => f()),
            a => { SettingsStore.Changed += a; KeepAwake.Changed += a; }, a => { SettingsStore.Changed -= a; KeepAwake.Changed -= a; });
        return panel;
    }
}

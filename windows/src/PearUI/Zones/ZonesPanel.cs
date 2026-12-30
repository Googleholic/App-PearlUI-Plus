using System.Windows;
using System.Windows.Controls;
using PearUI.Core;
using static PearUI.Automation.PanelParts;

namespace PearUI.Zones;

/// <summary>Settings → Desktop: snap zones, and what the window buttons do.</summary>
internal static class ZonesPanel
{
    private static AppSettings S => SettingsStore.Current;

    public static FrameworkElement Create()
    {
        var panel = new StackPanel();
        var list = new StackPanel();
        panel.Children.Add(Label(Loc.T("SNAP ZONES")));
        panel.Children.Add(Card(list));
        panel.Children.Add(Hint(Loc.T("Hold the key while you drag a window: the display shows its zones, and the window takes the one you let go over. Between two zones it takes both. Dragged out again, it gets its old size back. PowerToys' FancyZones can stay on: with Automatic, this uses Ctrl while FancyZones is running.")));

        void Fill()
        {
            list.Children.Clear();
            void Add(FrameworkElement row) { if (list.Children.Count > 0) list.Children.Add(new Separator()); list.Children.Add(row); }
            string title = Loc.T("Snap windows to zones");
            Add(Row(title, null, Switch(S.SnapZones, title, on =>
            {
                S.SnapZones = on;
                if (!on || S.ZoneLayouts.Count > 0 || SnapZones.Import() == 0) SnapZones.Tell();   // the first time it starts with the FancyZones layouts, if there are any
            })));
            string key = Loc.T("Key to hold");
            Add(Row(key, null, Combo(key, new[] { ("Auto", Loc.T("Automatic")), ("Shift", "Shift"), ("Ctrl", "Ctrl"), ("Alt", "Alt") }, S.SnapZonesKey, v => { S.SnapZonesKey = v; SettingsStore.Save(); })));

            var screens = SnapZones.Screens();
            var all = SnapZones.All();
            for (int i = 0; i < screens.Count; i++)
            {
                var screen = screens[i];
                string name = screens.Count == 1 ? Loc.T("Zones") : Loc.T("Display") + " " + (i + 1);
                Add(Row(name, screen.Bounds.W + " × " + screen.Bounds.H, Beside(
                    Combo(name, all.Select(l => (l.Id, S.ZoneLayouts.Contains(l) ? l.Name : Loc.T(l.Name))), SnapZones.LayoutOf(screen).Id, id => { S.ZoneScreens[screen.Id] = id; SettingsStore.Save(); }),
                    Button(Loc.T("Edit…"), () => ZoneEditor.Open(screen)))));
            }
            if (SnapZones.HasFancyZones)
                Add(Row(Loc.T("Layouts from FancyZones"), Loc.T("Copies them and which display has which"), Button(Loc.T("Bring Over"), () => SnapZones.Import())));
            foreach (var own in S.ZoneLayouts.ToList())
                Add(Row(own.Name, Loc.F("{0} zones", own.Zones.Count), Button(Loc.T("Remove"), () => { S.ZoneLayouts.Remove(own); SnapZones.Tell(); })));
        }
        Keep(panel, Fill, a => SnapZones.Changed += a, a => SnapZones.Changed -= a);

        var buttons = new StackPanel();
        string menu = Loc.T("Places on the green button"), dialogs = Loc.T("Buttons on dialogs too");
        buttons.Children.Add(Row(menu, Loc.T("Rest the pointer on it to choose where the window goes"), Switch(S.ZoomMenu, menu, on => { S.ZoomMenu = on; SettingsStore.Save(); })));
        buttons.Children.Add(new Separator());
        buttons.Children.Add(Row(dialogs, null, Switch(S.WindowControlsDialogs, dialogs, on => { S.WindowControlsDialogs = on; SettingsStore.Save(); })));
        panel.Children.Add(Label(Loc.T("WINDOW BUTTONS")));
        panel.Children.Add(Card(buttons));
        return panel;
    }
}

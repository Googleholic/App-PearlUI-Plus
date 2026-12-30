using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.MenuBar;

/// <summary>Arranging the status items on the right: drag them into any order, or hide them behind a button (like the background apps arrow).</summary>
public partial class MenuBarWindow
{
    private sealed record StatusItem(string Key, Button Button, string Name, string Glyph, Action Open);

    private static event Action ItemsChanged;

    private List<StatusItem> _statusItems;
    private Button _overflowButton;
    private StatusItem _dragCandidate;
    private Point _dragStart;
    private bool _dragMoved;

    private static AppSettings S => SettingsStore.Current;

    private void InitStatusItems()
    {
        _statusItems = new()
        {
            new("workspaces", MakeWorkspaceButton(), "Workspaces", Workspaces.WorkspaceLook.Plain, () => Workspaces_Click(_workspaceButton, null)),
            new("clipboard", ClipboardButton, "Clipboard history", "", () => Clipboard_Click(ClipboardButton, null)),
            new("activity", ActivityButton, "Live activities", "", () => Activity_Click(ActivityButton, null)),
            new("media", MediaButton, "Now playing", "", () => Media_Click(MediaButton, null)),
            new("mic", MicButton, "Microphone", "", () => Mic_Click(MicButton, null)),
            new("camera", CameraButton, "Camera", "", () => Camera_Click(CameraButton, null)),
            new("disks", DisksButton, "Disks", "", () => Disks_Click(DisksButton, null)),
            new("brightness", BrightnessButton, "Brightness", "", () => Brightness_Click(BrightnessButton, null)),
            new("battery", BatteryButton, "Battery", "", () => Battery_Click(BatteryButton, null)),
            new("claude", MakeClaudeButton(), "Claude usage", "\uE9D9", () => Claude_Click(_claudeButton, null)),
            new("webvalue", MakeWebValueButton(), "Web value", "\uE774", () => WebValueService.Instance.Read()),
            new("vpn", MakeVpnButton(), "VPN", "\uEA18", () => Vpn_Click(_vpnButton, null)),
            new("wifi", WifiButton, "Wi‑Fi", "", () => Wifi_Click(WifiButton, null)),
            new("bluetooth", BluetoothButton, "Bluetooth", "", () => Bluetooth_Click(BluetoothButton, null)),
            new("volume", VolumeButton, "Sound", "", () => Volume_Click(VolumeButton, null)),
            new("notifications", NotificationsButton, "Notifications", "", () => Notifications_Click(NotificationsButton, null)),
            new("input", InputButton, "Input method", "", () => Input_Click(InputButton, null)),
            new("weather", MakeWeatherButton(), "Weather", "\uE706", () => Weather_Click(_weatherButton, null)),
            new("search", SearchButton, "Search", "", () => Search_Click(SearchButton, null)),
            new("controlcenter", ControlCenterButton, "Control Center", "", () => ControlCenter_Click(ControlCenterButton, null)),
        };

        var icon = new TextBlock { Text = "", FontSize = 14 };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "Font.Icons");
        _overflowButton = new Button { Style = (Style)FindResource("BarButton"), Content = icon, Visibility = Visibility.Collapsed, ToolTip = "Hidden items" };
        _overflowButton.Click += (_, _) => ToggleBarPopup(_overflowButton, () => new HiddenItemsPopup(HiddenNow(), Show));

        foreach (var item in _statusItems) WireStatusItem(item);
        ItemsChanged += ApplyItemLayout;
        ApplyItemLayout();
        InitActivities();
        InitMediaControls();
    }

    private void WireStatusItem(StatusItem it)
    {
        it.Button.PreviewMouseLeftButtonDown += (_, e) => { _dragCandidate = it; _dragStart = e.GetPosition(Root); _dragMoved = false; };
        it.Button.PreviewMouseMove += (_, e) => DragMove(it, e);
        it.Button.PreviewMouseLeftButtonUp += (_, e) => DragEnd(it, e);
        it.Button.LostMouseCapture += (_, _) => { if (_dragMoved && !_changingSides && _dragCandidate == it) DragEnd(it, null); };
        if (it.Key == "input")
        {
            // Only the input chip needs this: defer opening past the right-click message cycle and debounce duplicate right-button-up
            // events (a Precision Touchpad two-finger tap can fire twice ~60ms apart, immediately closing the menu it just opened).
            it.Button.PreviewMouseRightButtonDown += (_, e) => e.Handled = true;
            it.Button.ContextMenuOpening += (_, e) => e.Handled = true;
            it.Button.PreviewMouseRightButtonUp += (_, e) =>
            {
                e.Handled = true;
                long now = Environment.TickCount64;
                if (now - _lastRightClickTick < 200) return;
                _lastRightClickTick = now;
                Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => OpenMenu(it.Button, ItemMenu(it)));
            };
        }
        else it.Button.PreviewMouseRightButtonUp += (_, e) => { e.Handled = true; OpenMenu(it.Button, ItemMenu(it)); };
    }

    private long _lastRightClickTick;

    private List<GlassMenu.Entry> ItemMenu(StatusItem item)
    {
        var entries = new List<GlassMenu.Entry>();
        if (item.Key == "input")
        {
            entries.AddRange(BuildInputMenuEntries());
            entries.Add(null);
        }
        entries.Add(Item("Move Left", () => MoveBy(item, -1)));
        entries.Add(Item("Move Right", () => MoveBy(item, 1)));
        entries.Add(null);
        var zone = ZoneOf(item);
        if (zone != BarZone.Left) entries.Add(Item("Move to the Left Side", () => MoveTo(item, BarZone.Left)));
        if (zone != BarZone.Center) entries.Add(Item("Move to the Middle", () => MoveTo(item, BarZone.Center)));
        if (zone != BarZone.Right) entries.Add(Item("Move to the Right Side", () => MoveTo(item, BarZone.Right)));
        entries.Add(null);
        entries.Add(Item("Hide in Menu Bar", () => Hide(item.Key)));
        return entries;
    }

    private static BarZone ZoneOf(StatusItem item) => BarZones.Of(S.MenuBarZones, item.Key);

    /// <summary>The panel an item is in now, or null while it is hidden.</summary>
    private Panel PanelOf(StatusItem item) => new Panel[] { LeftItems, CenterHost, RightPanel }.FirstOrDefault(p => p.Children.Contains(item.Button));

    private List<StatusItem> In(Panel panel) => _statusItems.Where(i => panel.Children.Contains(i.Button)).OrderBy(i => panel.Children.IndexOf(i.Button)).ToList();

    /// <summary>The items in the bar, from left to right.</summary>
    private List<StatusItem> Visible() => In(LeftItems).Concat(In(CenterHost)).Concat(In(RightPanel)).ToList();

    private void ApplyItemLayout()
    {
        var hidden = new HashSet<string>(S.MenuBarHidden ?? new());
        var order = S.MenuBarOrder ?? new();
        var ordered = _statusItems.OrderBy(i => { int k = order.IndexOf(order.Contains(i.Key) ? i.Key : i.Key switch { "activity" => "media", "claude" or "vpn" or "webvalue" => "wifi", _ => i.Key }); return k < 0 ? 1000 + _statusItems.IndexOf(i) : k; }).ToList();

        foreach (var i in _statusItems) PanelOf(i)?.Children.Remove(i.Button);
        var panel = RightPanel.Children;
        panel.Remove(_overflowButton);
        int pos = panel.IndexOf(BackgroundButton) + 1;
        panel.Insert(pos++, _overflowButton);

        // The clock is the last thing at the right end, or among the items in the middle.
        bool clockInMiddle = _centerFits && S.ClockCentered;
        if (clockInMiddle != CenterHost.Children.Contains(ClockButton))
        {
            if (clockInMiddle) { panel.Remove(ClockButton); CenterHost.Children.Add(ClockButton); }
            else { CenterHost.Children.Remove(ClockButton); panel.Add(ClockButton); }
            DressClock(clockInMiddle);
        }
        int beforeClock = 0;
        foreach (var i in ordered)
        {
            if (hidden.Contains(i.Key)) continue;
            switch (ZoneOf(i))
            {
                case BarZone.Left: LeftItems.Children.Add(i.Button); break;
                case BarZone.Center when _centerFits:
                    if (clockInMiddle && order.Contains(ClockKey) && order.IndexOf(i.Key) > order.IndexOf(ClockKey)) CenterHost.Children.Add(i.Button);
                    else CenterHost.Children.Insert(beforeClock++, i.Button);
                    break;
                default: panel.Insert(pos++, i.Button); break;
            }
        }
        UpdateOverflowButton();
    }

    private const string ClockKey = "clock";   // in the saved order, for the items in the middle that stand after it

    /// <summary>The button for the hidden items shows only while one of them has something to show (a microphone item, say, only exists while it is in use).</summary>
    private void UpdateOverflowButton()
    {
        if (_overflowButton == null) return;
        _overflowButton.Visibility = HiddenNow().Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private List<(string Key, string Name, string Glyph, Action Open)> HiddenNow()
    {
        var hidden = S.MenuBarHidden ?? new();
        return _statusItems.Where(i => hidden.Contains(i.Key) && i.Button.Visibility == Visibility.Visible)
            .Select(i => (i.Key, i.Name, i.Glyph, i.Open)).ToList();
    }

    private void SaveLayout()
    {
        var hidden = S.MenuBarHidden ?? new();
        IEnumerable<string> Keys(Panel panel) => panel.Children.Cast<UIElement>().Select(b => b == ClockButton ? ClockKey : _statusItems.FirstOrDefault(i => i.Button == b)?.Key).Where(k => k != null);
        var clock = CenterHost.Children.Contains(ClockButton) ? new string[0] : new[] { ClockKey };   // at the right end its place is fixed
        S.MenuBarOrder = Keys(LeftItems).Concat(Keys(CenterHost)).Concat(Keys(RightPanel).Except(clock)).Concat(_statusItems.Where(i => hidden.Contains(i.Key)).Select(i => i.Key)).ToList();
        SettingsStore.Save(raiseEvent: false);
        ItemsChanged?.Invoke();
    }

    private void Hide(string key)
    {
        var list = new List<string>(S.MenuBarHidden ?? new());
        if (!list.Contains(key)) list.Add(key);
        S.MenuBarHidden = list;
        SaveLayout();
    }

    private void Show(string key)
    {
        S.MenuBarHidden = (S.MenuBarHidden ?? new()).Where(k => k != key).ToList();
        SaveLayout();
    }

    private void MoveBy(StatusItem item, int delta)
    {
        if (PanelOf(item) is not { } panel) return;
        var list = In(panel);
        int i = list.IndexOf(item), j = i + delta;
        if (i < 0 || j < 0 || j >= list.Count) return;
        int target = panel.Children.IndexOf(list[j].Button);
        panel.Children.Remove(item.Button);
        panel.Children.Insert(target, item.Button);
        SaveLayout();
    }

    private void MoveTo(StatusItem item, BarZone zone)
    {
        S.MenuBarZones = BarZones.With(S.MenuBarZones, item.Key, zone);
        SettingsStore.Save(raiseEvent: false);
        ItemsChanged?.Invoke();
    }

    // ---------- dragging ----------
    private void DragMove(StatusItem item, MouseEventArgs e)
    {
        if (_dragCandidate != item || e.LeftButton != MouseButtonState.Pressed) return;
        double x = e.GetPosition(Root).X;
        if (!_dragMoved)
        {
            if (Math.Abs(x - _dragStart.X) < 6) return;
            _dragMoved = true;
            _dragZone = null;
            _popup?.CloseMenu();
            _openMenu?.CloseMenu();
            item.Button.CaptureMouse();
            item.Button.Opacity = 0.55;
        }

        // The item itself doesn't count, or the side it is on would grow with it and never let it go.
        var rightItems = RightPanel.Children.Cast<FrameworkElement>().Where(c => c != item.Button && c.Visibility == Visibility.Visible).ToList();
        double rightStart = rightItems.Count == 0 ? ActualWidth : rightItems[0].TranslatePoint(new Point(), Root).X - item.Button.ActualWidth / 2;
        double middle = CenterHost.ActualWidth - (CenterHost.Children.Contains(item.Button) ? item.Button.ActualWidth : 0);
        var zone = BarZones.At(x, ActualWidth, Math.Max(0, middle), rightStart);
        _dragZone = zone;
        Panel into = zone switch { BarZone.Left => LeftItems, BarZone.Center => CenterHost, _ => RightPanel };

        var panel = into.Children;
        var others = panel.Cast<FrameworkElement>().Where(c => c != item.Button && c.Visibility == Visibility.Visible
            && (_statusItems.Any(i => i.Button == c) || zone == BarZone.Center && c == ClockButton)).ToList();
        int before = others.Count(o => o.TranslatePoint(new Point(o.ActualWidth / 2, 0), Root).X < x);
        // past the last item: on the right before the clock, which is always last there
        int target = before < others.Count ? panel.IndexOf(others[before])
            : zone == BarZone.Right && panel.Contains(ClockButton) ? panel.IndexOf(ClockButton) : panel.Count;
        int cur = panel.IndexOf(item.Button);
        if (cur >= 0 && target > cur) target--;
        if (target == cur) return;
        _changingSides = true;   // out of the bar for a moment: that is not the end of the drag
        if (cur >= 0) panel.RemoveAt(cur); else PanelOf(item)?.Children.Remove(item.Button);
        panel.Insert(target, item.Button);
        if (!item.Button.IsMouseCaptured) item.Button.CaptureMouse();
        _changingSides = false;
        Root.UpdateLayout();
    }

    private BarZone? _dragZone;
    private bool _changingSides;

    private void DragEnd(StatusItem item, MouseButtonEventArgs e)
    {
        bool moved = _dragMoved && _dragCandidate == item;
        _dragCandidate = null;
        _dragMoved = false;
        if (!moved) return;
        item.Button.Opacity = 1;
        item.Button.ReleaseMouseCapture();
        if (e != null) e.Handled = true;
        if (_dragZone is { } zone) S.MenuBarZones = BarZones.With(S.MenuBarZones, item.Key, zone);
        SaveLayout();
        PlaceClockSoon();
    }

    private Point AnchorPoint(Button owner)
    {
        var anchor = PresentationSource.FromVisual(owner) != null ? owner : _overflowButton;
        return anchor.PointToScreen(new Point(0, ActualHeight));
    }
}

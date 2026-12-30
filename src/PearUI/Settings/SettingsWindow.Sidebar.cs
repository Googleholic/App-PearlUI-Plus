using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using PearUI.Core;
using PearUI.Shell;
using PearUI.Themes;

namespace PearUI.Settings;

/// <summary>The side of the window: a search box for every setting, and the pages. Also "Reset" at the end of a page.</summary>
public partial class SettingsWindow
{
    private const double Wide = 212, Narrow = 64, NarrowBelow = 780;

    private sealed record Found(string Page, string PageName, string Section, string Name, string More, FrameworkElement Where);

    private List<Found> _index;
    private bool _narrow;

    private void InitSidebar()
    {
        GlassChrome.EnableDrag(this, Sidebar);
        SizeChanged += (_, _) => FitSidebar();
        SearchBox.TextChanged += (_, _) => Search();
        SearchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && SearchBox.Text.Length > 0) { SearchBox.Text = ""; e.Handled = true; }
            else if (e.Key is Key.Down or Key.Up && Results.Items.Count > 0)
            {
                Results.SelectedIndex = Math.Clamp(Results.SelectedIndex + (e.Key == Key.Down ? 1 : -1), 0, Results.Items.Count - 1);
                Results.ScrollIntoView(Results.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter && Results.SelectedItem is ListBoxItem { Tag: Found f }) { GoTo(f); e.Handled = true; }
        };
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.F || Keyboard.Modifiers != ModifierKeys.Control || _narrow) return;
            SearchBox.Focus();
            SearchBox.SelectAll();
            e.Handled = true;
        };
        AutomationProperties.SetName(SearchBox, Loc.T("Search settings"));
        foreach (var item in Nav.Items.OfType<ListBoxItem>()) AutomationProperties.SetName(item, PageName(item.Tag as string));
    }

    private string PageName(string tag) =>
        Nav.Items.OfType<ListBoxItem>().Where(i => i.Tag as string == tag).Select(i => ((i.Content as Panel)?.Children[1] as TextBlock)?.Text).FirstOrDefault() ?? tag;

    /// <summary>In a narrow window only the icons are left.</summary>
    private void FitSidebar()
    {
        bool narrow = ActualWidth < NarrowBelow;
        if (narrow == _narrow) return;
        _narrow = narrow;
        SidebarColumn.Width = new GridLength(narrow ? Narrow : Wide);
        SearchArea.Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
        if (narrow) SearchBox.Text = "";
        foreach (var item in Nav.Items.OfType<ListBoxItem>())
        {
            var parts = ((Panel)item.Content).Children;
            parts[1].Visibility = narrow ? Visibility.Collapsed : Visibility.Visible;
            ((FrameworkElement)parts[0]).Margin = new Thickness(0, 0, narrow ? 0 : 11, 0);
            item.ToolTip = narrow ? PageName(item.Tag as string) : null;
        }
    }

    // ---------- search ----------
    private void Search()
    {
        string typed = SearchBox.Text.Trim();
        bool on = typed.Length > 0;
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        Nav.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        Results.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Results.Items.Clear();
        NoResults.Visibility = Visibility.Collapsed;
        if (!on) return;
        _index ??= MakeIndex();
        var found = _index.Select(f => (f, Score: SettingsMatch.Score(typed, f.Name, f.More, f.PageName + " " + f.Section))).Where(x => x.Score > 0)
            .OrderByDescending(x => x.Score).DistinctBy(x => (x.f.Page, x.f.Name)).Take(30).ToList();
        foreach (var (f, _) in found)
        {
            var lines = new StackPanel();
            lines.Children.Add(new TextBlock { Text = f.Name, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, MaxHeight = 34, TextTrimming = TextTrimming.CharacterEllipsis });
            lines.Children.Add(new TextBlock { Text = f.PageName, FontSize = 11, Opacity = 0.6, TextTrimming = TextTrimming.CharacterEllipsis });
            var item = new ListBoxItem { Content = lines, Tag = f };
            AutomationProperties.SetName(item, f.Name + ", " + f.PageName);
            item.PreviewMouseLeftButtonUp += (_, _) => GoTo(f);
            Results.Items.Add(item);
        }
        Results.SelectedIndex = found.Count > 0 ? 0 : -1;
        NoResults.Visibility = found.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Every setting on every page, read from the pages themselves: nothing has to be listed twice, and a new setting is found without doing anything for it.</summary>
    private List<Found> MakeIndex()
    {
        var all = new List<Found>();
        foreach (string tag in Nav.Items.OfType<ListBoxItem>().Select(i => i.Tag as string))
        {
            if (FindName("Page" + tag) is not Panel page) continue;
            AddPanels(tag);
            string pageName = PageName(tag), section = "";
            Found last = null;
            foreach (var e in Inside(page))
            {
                string text = e switch
                {
                    TextBlock t => t.Text,
                    ButtonBase { Content: string s } => s,
                    _ => null,
                };
                text = Loc.T(text)?.Trim();
                if (string.IsNullOrEmpty(text) || !text.Any(char.IsLetter)) continue;
                if (IsStyle(e, "GroupLabel")) { section = text; last = null; }
                else if (IsStyle(e, "Hint"))
                {
                    // An explanation belongs to the setting before it.
                    if (last == null) continue;
                    all[^1] = last = last with { More = (last.More + " " + text).Trim() };
                    continue;
                }
                all.Add(last = new(tag, pageName, section, IsStyle(e, "GroupLabel") ? Calm(text) : text, "", e));
            }
        }
        return all;
    }

    private bool IsStyle(FrameworkElement e, string key) => e.Style != null && ReferenceEquals(e.Style, TryFindResource(key));

    /// <summary>"STATUS ITEMS" is a heading's look; in a list it reads as "Status items".</summary>
    private static string Calm(string s) => s.Length > 1 && s == s.ToUpper() ? s[..1] + s[1..].ToLower() : s;

    private static IEnumerable<FrameworkElement> Inside(DependencyObject from)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(from).OfType<FrameworkElement>())
        {
            yield return child;
            if (child is ComboBox or ListBox or ButtonBase) continue;   // what can be chosen in a list is not a setting
            foreach (var deeper in Inside(child)) yield return deeper;
        }
    }

    private void GoTo(Found f)
    {
        ShowPage(f.Page);
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () =>
        {
            PageScroll.UpdateLayout();
            // A setting can be out of sight until another one is on: then the part it belongs to.
            var where = f.Where;
            while (where is { IsVisible: false } && LogicalTreeHelper.GetParent(where) is FrameworkElement up) where = up;
            if (where == null || !SettingsPages.IsAncestorOf(where)) return;
            Wheel.To(PageScroll, Math.Max(0, where.TranslatePoint(new Point(), SettingsPages).Y - PageScroll.ViewportHeight / 3));
            // The whole row, when the name is one part of it.
            if (where is TextBlock && LogicalTreeHelper.GetParent(where) is Grid row && row.ActualHeight < 120) where = row;
            if (where.ActualHeight < 200) Spot.Show(where);
        });
    }

    /// <summary>Light around the setting that was looked for, which goes away by itself.</summary>
    private sealed class Spot : Adorner
    {
        private readonly Brush _light;
        private Spot(FrameworkElement on) : base(on) { IsHitTestVisible = false; _light = on.TryFindResource("Brush.Track") as Brush ?? Brushes.Gray; }
        protected override void OnRender(DrawingContext dc) => dc.DrawRoundedRectangle(_light, null, new Rect(-8, -5, AdornedElement.RenderSize.Width + 16, AdornedElement.RenderSize.Height + 10), 9, 9);

        public static void Show(FrameworkElement on)
        {
            if (AdornerLayer.GetAdornerLayer(on) is not { } layer) return;
            var spot = new Spot(on);
            layer.Add(spot);
            var fade = new DoubleAnimation(0.8, 0, TimeSpan.FromMilliseconds(900)) { BeginTime = TimeSpan.FromMilliseconds(900) };
            fade.Completed += (_, _) => layer.Remove(spot);
            spot.Opacity = 0.8;
            spot.BeginAnimation(OpacityProperty, fade);
        }
    }

    // ---------- the parts of a page that features bring, and Reset ----------
    private readonly HashSet<string> _withPanels = new();

    private void AddPanels(string page)
    {
        if (!_withPanels.Add(page) || FindName("Page" + page) is not StackPanel host) return;
        foreach (var (_, create) in FeaturePanels.All.Where(p => p.Page == page)) host.Children.Add(create());
        if (SectionDefaults.Pages.ContainsKey(page)) host.Children.Add(ResetRow(page));
    }

    private FrameworkElement ResetRow(string page)
    {
        string first = Loc.T("Reset this page");
        var button = new Button { Content = first, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 18, 0, 6) };
        button.SetResourceReference(StyleProperty, "FlatButton");
        bool sure = false;
        button.Click += (_, _) =>
        {
            if (!sure) { sure = true; button.Content = Loc.T("Click again to reset"); return; }
            if (_saveDebounce.IsEnabled) _saveDebounce.Stop();
            SectionDefaults.Reset(page, S);
            SettingsStore.Save();
            Close();   // a new window shows the new values everywhere
            App.Instance.ShowSettings(page);
        };
        button.MouseLeave += (_, _) => { sure = false; button.Content = first; };
        var hint = new TextBlock { Text = "Puts the switches, sizes and places on this page back to how they were at first. What you added yourself stays." };
        hint.SetResourceReference(StyleProperty, "Hint");
        var all = new StackPanel();
        all.Children.Add(button);
        all.Children.Add(hint);
        return all;
    }
}

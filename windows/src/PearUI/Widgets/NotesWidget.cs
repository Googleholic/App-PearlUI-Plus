using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.Widgets;

/// <summary>A note on the desktop: text, and lines to tick off. A click into the text starts typing, a click on a circle ticks its line off.</summary>
internal sealed class NotesWidget : WidgetContent
{
    private readonly string _id;
    private readonly TextBlock _hint = Label(13, FontWeights.Normal, "Brush.SecondaryText");
    private readonly StackPanel _lines = new();
    private readonly ScrollViewer _view;
    private readonly TextBox _box = WidgetTyping.Box(13);
    private readonly WidgetTyping _typing;
    private Note _note;
    private bool _loading, _gone, _filling;

    public NotesWidget(string size, string id) : base(size)
    {
        _id = id;
        var title = Label(12, FontWeights.SemiBold, "Brush.SecondaryText");
        title.Text = Loc.T("Notes");
        title.Margin = new Thickness(0, 0, 0, 6);
        _hint.TextWrapping = TextWrapping.Wrap;
        _hint.IsHitTestVisible = false;

        _view = new ScrollViewer { Content = _lines, Focusable = false, Background = Brushes.Transparent, VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        _box.AcceptsReturn = true;
        _box.TextWrapping = TextWrapping.Wrap;
        _box.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        _box.Visibility = Visibility.Collapsed;
        _box.TextChanged += (_, _) => { if (!_filling) _note?.Write(_box.Text); };
        _box.PreviewKeyDown += OnKey;
        _typing = new WidgetTyping(_box, ShowLines);

        var grid = new Grid { Margin = new Thickness(Pad) };
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.Children.Add(title);
        foreach (var part in new UIElement[] { _view, _box, _hint }) { Grid.SetRow(part, 1); grid.Children.Add(part); }
        var root = new Grid();
        root.Children.Add(grid);
        Root = root;
    }

    public override string Kind => "Notes";
    public override bool TakesTyping => true;
    public override bool FocusInText => true;

    public override void Update(DateTime now)
    {
        if (_note == null) Load();
    }

    public override void Dispose()
    {
        _gone = true;
        _note?.Flush();
    }

    private async void Load()
    {
        if (_loading) return;
        _loading = true;
        var note = await NoteStore.Get(_id);
        _loading = false;
        if (_gone) return;
        _note = note;
        ShowLines();
    }

    private void ShowLines()
    {
        _box.Visibility = Visibility.Collapsed;
        _view.Visibility = Visibility.Visible;
        _lines.Children.Clear();
        string text = _note?.Text ?? "";
        bool empty = string.IsNullOrWhiteSpace(text);
        _hint.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        _hint.Text = _note == null ? Loc.T("This note can't be opened right now.") : Loc.T("Click to write");
        AccessibleName = Loc.T("Notes") + (empty ? "" : ", " + string.Join(", ", NoteText.Lines(text).Take(20).Select(l => l.Text)));
        if (empty) return;
        int at = 0;
        foreach (var line in NoteText.Lines(text)) _lines.Children.Add(Row(line, at++));
    }

    private UIElement Row(NoteLine line, int index)
    {
        var text = Label(13, FontWeights.Normal, line.Done == true ? "Brush.SecondaryText" : "Brush.Text");
        text.Text = line.Text.Length == 0 ? " " : line.Text;
        text.TextWrapping = TextWrapping.Wrap;
        if (line.Done is not { } done) return text;
        if (done) text.TextDecorations = TextDecorations.Strikethrough;

        var circle = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), BorderThickness = new Thickness(1.2) };
        circle.SetResourceReference(Border.BorderBrushProperty, done ? "Brush.Accent" : "Brush.SecondaryText");
        if (done)
        {
            circle.SetResourceReference(Border.BackgroundProperty, "Brush.Accent");
            var tick = new System.Windows.Shapes.Path { Data = Geometry.Parse("M2.6,6 L4.8,8.2 L9,3.6"), StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
            tick.SetResourceReference(System.Windows.Shapes.Shape.StrokeProperty, "Brush.AccentText");
            circle.Child = tick;
        }
        // Easier to hit than what is drawn.
        var target = new Border { Child = circle, Background = Brushes.Transparent, Padding = new Thickness(0, 2, 7, 2), VerticalAlignment = VerticalAlignment.Top, Cursor = Cursors.Hand };
        target.MouseLeftButtonDown += (_, e) =>
        {
            e.Handled = true;   // not the start of a drag
            _note?.Write(NoteText.Toggle(_note.Text, index));
            ShowLines();
        };
        var row = new DockPanel { Margin = new Thickness(0, 1, 0, 1) };
        row.Children.Add(target);
        row.Children.Add(text);
        return row;
    }

    // ---------- typing ----------
    public override void OnClick()
    {
        if (_view.IsMouseOver) Type();
    }

    private void Type()
    {
        if (_note == null || _typing.Active) return;
        _filling = true;
        _box.Text = _note.Text;
        _filling = false;
        _view.Visibility = _hint.Visibility = Visibility.Collapsed;
        _box.Visibility = Visibility.Visible;
        _box.CaretIndex = _box.Text.Length;
        _box.UpdateLayout();
        _typing.Begin();
        if (_typing.Active) _box.ScrollToEnd(); else ShowLines();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None || _box.SelectionLength > 0) return;
        if (NoteText.Enter(_box.Text, NoteText.Clean(_box.Text[.._box.CaretIndex]).Length) is not { } next) return;
        e.Handled = true;
        _box.Text = next.Text;
        _box.CaretIndex = next.Caret;
    }

    public override List<GlassMenu.Entry> MenuEntries()
    {
        if (_note == null) return new();
        bool any = NoteText.Lines(_note.Text).Any(l => l.Done == true);
        return new()
        {
            new("New Line to Tick Off", Action: () => { _typing.End(handBack: false); _note.Write(NoteText.WithNewLine(_note.Text)); ShowLines(); Type(); }),
            new("Remove Ticked Lines", Action: () => { _typing.End(handBack: false); _note.Write(NoteText.WithoutTicked(_note.Text)); ShowLines(); }, Enabled: any),
            new("Copy Note", Action: () => Launcher.SearchActions.Copy(_note.Text), Enabled: _note.Text.Length > 0),
        };
    }
}

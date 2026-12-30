using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using PearUI.Core;
using PearUI.Shell;

namespace PearUI.Widgets;

/// <summary>A calculator: its keys work without taking the keyboard from the window in front; a click into the sum lets you type it.</summary>
internal sealed class CalculatorWidget : WidgetContent
{
    private readonly CalculatorPad _pad = new();
    private readonly TextBox _sum = WidgetTyping.Box(18);
    private readonly TextBlock _answer = Label(12, FontWeights.Normal, "Brush.SecondaryText");
    private readonly StackPanel _before = new() { VerticalAlignment = VerticalAlignment.Bottom };
    private readonly WidgetTyping _typing;
    private bool _filling;

    public CalculatorWidget(string size) : base(size)
    {
        _sum.TextAlignment = TextAlignment.Right;
        _sum.MaxLength = 60;
        _sum.TextChanged += (_, _) => { if (_filling) return; _pad.Type(_sum.Text); ShowAnswer(); };
        _sum.PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            Press("=");
        };
        System.Windows.Automation.AutomationProperties.SetName(_sum, Loc.T("Sum"));
        _typing = new WidgetTyping(_sum, null);
        _answer.HorizontalAlignment = HorizontalAlignment.Right;

        var root = new Grid();
        var parts = new Grid { Margin = new Thickness(IsMedium ? Pad : 14) };
        root.Children.Add(parts);
        var keys = Keys();
        if (IsMedium)
        {
            parts.ColumnDefinitions.Add(new ColumnDefinition());
            parts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(178) });
            var left = new Grid { Margin = new Thickness(0, 0, 14, 0) };
            left.RowDefinitions.Add(new RowDefinition());
            left.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            left.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
            Put(left, _before, 0);
            Put(left, _sum, 1);
            Put(left, _answer, 2);
            parts.Children.Add(left);
            Grid.SetColumn(keys, 1);
        }
        else
        {
            parts.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            parts.RowDefinitions.Add(new RowDefinition { Height = new GridLength(17) });
            parts.RowDefinitions.Add(new RowDefinition());
            Put(parts, _sum, 0);
            Put(parts, _answer, 1);
            Grid.SetRow(keys, 2);
        }
        parts.Children.Add(keys);
        Root = root;
        Show();
    }

    public override string Kind => "Calculator";
    public override bool TakesTyping => true;
    public override bool FocusInText => true;
    public override void Update(DateTime now) { }   // only its keys change it

    private static void Put(Grid grid, UIElement part, int row) { Grid.SetRow(part, row); grid.Children.Add(part); }

    // ---------- the keys ----------
    private static readonly (string Key, int Row, int Column, int Rows, int Columns)[] Layout =
    {
        ("7", 0, 0, 1, 1), ("8", 0, 1, 1, 1), ("9", 0, 2, 1, 1), ("÷", 0, 3, 1, 1), ("⌫", 0, 4, 1, 1),
        ("4", 1, 0, 1, 1), ("5", 1, 1, 1, 1), ("6", 1, 2, 1, 1), ("×", 1, 3, 1, 1), ("C", 1, 4, 1, 1),
        ("1", 2, 0, 1, 1), ("2", 2, 1, 1, 1), ("3", 2, 2, 1, 1), ("-", 2, 3, 1, 1), ("=", 2, 4, 2, 1),
        ("0", 3, 0, 1, 2), (".", 3, 2, 1, 1), ("+", 3, 3, 1, 1),
    };

    private Grid Keys()
    {
        var grid = new Grid();
        for (int i = 0; i < 4; i++) grid.RowDefinitions.Add(new RowDefinition());
        for (int i = 0; i < 5; i++) grid.ColumnDefinitions.Add(new ColumnDefinition());
        foreach (var (key, row, column, rows, columns) in Layout)
        {
            var b = KeyButton(key);
            Grid.SetRow(b, row);
            Grid.SetColumn(b, column);
            Grid.SetRowSpan(b, rows);
            Grid.SetColumnSpan(b, columns);
            grid.Children.Add(b);
        }
        return grid;
    }

    private Border KeyButton(string key)
    {
        bool equals = key == "=";
        var face = Label(IsMedium ? 14 : 12, FontWeights.Medium, equals ? "Brush.AccentText" : "Brush.Text");
        face.Text = key == "-" ? "−" : key;
        face.HorizontalAlignment = HorizontalAlignment.Center;
        face.VerticalAlignment = VerticalAlignment.Center;
        var b = new Border { Child = face, CornerRadius = new CornerRadius(7), Margin = new Thickness(1.5) };
        b.SetResourceReference(Border.BackgroundProperty, equals ? "Brush.Accent" : key.Length == 1 && char.IsAsciiDigit(key[0]) || key == "." ? "Brush.GlassCard" : "Brush.SliderTrack");
        System.Windows.Automation.AutomationProperties.SetName(b, key switch { "⌫" => Loc.T("Delete"), "C" => Loc.T("Clear"), _ => key });
        b.MouseEnter += (_, _) => b.Opacity = 0.8;
        b.MouseLeave += (_, _) => b.Opacity = 1;
        b.MouseLeftButtonDown += (_, e) => { e.Handled = true; b.Opacity = 0.55; Press(key); };   // also for the second of two quick clicks
        b.MouseLeftButtonUp += (_, _) => b.Opacity = 0.8;
        return b;
    }

    private void Press(string key)
    {
        _pad.Press(key);
        Show();
    }

    private void Show()
    {
        _filling = true;
        _sum.Text = _pad.Text;
        _sum.CaretIndex = _sum.Text.Length;
        _filling = false;
        _sum.ScrollToEnd();
        ShowAnswer();
        _before.Children.Clear();
        if (!IsMedium) return;
        foreach (string line in Enumerable.Reverse(_pad.Before))
        {
            var t = Label(11, FontWeights.Normal, "Brush.SecondaryText");
            t.Text = line;
            t.HorizontalAlignment = HorizontalAlignment.Right;
            _before.Children.Add(t);
        }
    }

    private void ShowAnswer()
    {
        string answer = _pad.Answer;
        _answer.Text = answer.Length > 0 ? "= " + answer : _pad.Text.Length == 0 ? "0" : "";
        AccessibleName = Loc.T("Calculator") + ", " + _pad.Text + " " + _answer.Text;
    }

    public override List<GlassMenu.Entry> MenuEntries()
    {
        string value = _pad.Answer.Length > 0 ? _pad.Answer : _pad.Text;
        return new() { new("Copy Result", Action: () => Launcher.SearchActions.Copy(value), Enabled: value.Length > 0) };
    }
}

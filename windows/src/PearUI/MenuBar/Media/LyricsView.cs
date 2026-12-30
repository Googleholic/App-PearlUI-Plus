using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PearUI.MenuBar;

/// <summary>The words under the player: the line being sung is bright and stays in the middle. Click a line to go there.</summary>
internal sealed class LyricsView : Grid
{
    private readonly StackPanel _list = new();
    private readonly TranslateTransform _slide = new();
    private List<LyricLine> _lines = new();
    private int _current = -2;

    public event Action<TimeSpan> Chosen;
    public bool HasLines => _lines.Count > 0;

    public LyricsView()
    {
        Height = 128;
        ClipToBounds = true;
        Background = Brushes.Transparent;
        Visibility = Visibility.Collapsed;
        _list.RenderTransform = _slide;
        _list.VerticalAlignment = VerticalAlignment.Top;
        var fade = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        foreach (var (at, seen) in new[] { (0.0, (byte)0), (0.22, (byte)255), (0.78, (byte)255), (1.0, (byte)0) }) fade.GradientStops.Add(new GradientStop(Color.FromArgb(seen, 0, 0, 0), at));
        fade.Freeze();
        OpacityMask = fade;
        // A Canvas gives the list all the height it wants; the grid shows a part of it.
        var room = new Canvas();
        room.Children.Add(_list);
        Children.Add(room);
        SizeChanged += (_, _) => { _list.Width = ActualWidth; _current = -2; };
    }

    public void Show(List<LyricLine> lines)
    {
        _lines = lines ?? new();
        _current = -2;
        _list.Children.Clear();
        foreach (var line in _lines)
        {
            var text = new TextBlock
            {
                Text = line.Text.Length == 0 ? "♪" : line.Text, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
                Opacity = 0.38, Padding = new Thickness(0, 4, 0, 4), Cursor = Cursors.Hand, Background = Brushes.Transparent,
            };
            var at = line.At;
            text.MouseLeftButtonUp += (_, _) => Chosen?.Invoke(at);
            _list.Children.Add(text);
        }
        Visibility = HasLines ? Visibility.Visible : Visibility.Collapsed;
    }

    public void Follow(TimeSpan position)
    {
        if (!HasLines || ActualWidth <= 0) return;
        int i = LyricsText.IndexAt(_lines, position);
        if (i == _current) return;
        bool jump = _current == -2 || !SystemParameters.ClientAreaAnimation;
        if (_current >= 0 && _current < _list.Children.Count) Light((TextBlock)_list.Children[_current], 0.38, jump);
        _current = i;
        var line = (TextBlock)_list.Children[Math.Max(i, 0)];
        if (i >= 0) Light(line, 1, jump);
        _list.UpdateLayout();
        double to = ActualHeight / 2 - (line.TranslatePoint(new Point(), _list).Y + line.ActualHeight / 2);
        if (jump) { _slide.BeginAnimation(TranslateTransform.YProperty, null); _slide.Y = to; }
        else _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(420)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }

    private static void Light(TextBlock line, double to, bool jump)
    {
        if (jump) { line.BeginAnimation(OpacityProperty, null); line.Opacity = to; }
        else line.BeginAnimation(OpacityProperty, new DoubleAnimation(to, TimeSpan.FromMilliseconds(260)));
    }
}

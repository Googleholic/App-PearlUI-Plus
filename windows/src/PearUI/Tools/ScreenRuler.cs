using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using PearUI.Core;
using PearUI.Shell;
using PearUI.Tiling;
using Forms = System.Windows.Forms;

namespace PearUI.Tools;

/// <summary>Measures what is on the screen, in its real pixels: drag over it, and a click copies the size. A new drag measures again.</summary>
internal sealed class ScreenRuler : FrozenScreen
{
    public static ActionResult Start() => Begin((screen, shot) => new ScreenRuler(screen, shot));

    private readonly Rectangle _box = new() { Visibility = Visibility.Collapsed }, _fill = new() { Visibility = Visibility.Collapsed, Opacity = 0.14 };
    private readonly TextBlock _size = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextAlignment = TextAlignment.Center };
    private readonly TextBlock _help = new() { FontSize = 10.5, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 2, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
    private (int X, int Y)? _from;
    private bool _dragging;
    private TileRect? _measured;

    private ScreenRuler(Forms.Screen screen, System.Drawing.Bitmap shot) : base("PearUI Screen Ruler", screen, shot)
    {
        _box.SetResourceReference(Shape.StrokeProperty, "Brush.Accent");
        _fill.SetResourceReference(Shape.FillProperty, "Brush.Accent");
        Marks.Children.Add(_fill);
        Marks.Children.Add(_box);
        _size.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        _help.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SecondaryText");
        var all = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 6, 10, 6) };
        all.Children.Add(_size);
        all.Children.Add(_help);
        Note = new GlassTag(all, 200, 54);

        MouseLeftButtonDown += (_, _) => { _from = Pixel; _dragging = false; CaptureMouse(); };
        MouseLeftButtonUp += (_, _) => Released();
        LostMouseCapture += (_, _) => { _from = null; _dragging = false; };
    }

    private static string Write(TileRect r) => r.W + " × " + r.H;
    private static TileRect? Measured => All.OfType<ScreenRuler>().Select(r => r._measured).FirstOrDefault(m => m != null);

    protected override void PointerMoved()
    {
        var (x, y) = Pixel;
        if (_from is { } from && (_dragging || PickMath.IsDrag(from.X, from.Y, x, y)))
        {
            if (!_dragging) foreach (var other in All.OfType<ScreenRuler>()) other.Mark(null);
            _dragging = true;
            Mark(PickMath.Measure(from.X, from.Y, x, y));
        }
        var size = Measured;
        _size.Text = size is { } s ? Write(s) : Loc.T("Drag to measure");
        _help.Text = _dragging ? Loc.T("pixels") : size != null ? Loc.T("Click to copy  ·  Esc to close") : Loc.T("Esc to close");
        ShowTag(x, y);
    }

    private void Mark(TileRect? measured)
    {
        _measured = measured;
        _box.Visibility = _fill.Visibility = measured == null ? Visibility.Collapsed : Visibility.Visible;
        if (measured is not { } r) return;
        _box.StrokeThickness = 1 / Kx;   // one real pixel
        foreach (var shape in new[] { _box, _fill })
        {
            Canvas.SetLeft(shape, r.X / Kx);
            Canvas.SetTop(shape, r.Y / Ky);
            shape.Width = r.W / Kx;
            shape.Height = r.H / Ky;
        }
    }

    private void Released()
    {
        if (_from == null) return;
        bool dragged = _dragging;
        ReleaseMouseCapture();   // forgets where it began
        if (dragged) PointerMoved(); else Chosen();
    }

    protected override void Chosen()
    {
        if (Measured is { } size) CopyAndClose(Write(size));
    }
}

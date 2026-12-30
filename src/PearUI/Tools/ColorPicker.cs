using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using PearUI.Core;
using PearUI.Shell;
using Forms = System.Windows.Forms;

namespace PearUI.Tools;

/// <summary>The colour of a pixel anywhere on the screen: a magnifier goes along with the pointer, and a click copies the colour under it.</summary>
internal sealed class ColorPicker : FrozenScreen
{
    private const int Cells = 15;      // pixels across the magnifier; odd, so that one is in the middle
    private const double Cell = 10;    // how large each is shown

    public static ActionResult Start() => Begin((screen, shot) => new ColorPicker(screen, shot));

    private readonly ImageBrush _lens;
    private readonly SolidColorBrush _color = new();
    private readonly TextBlock _value = new() { FontSize = 13.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };

    private ColorPicker(Forms.Screen screen, System.Drawing.Bitmap shot) : base("PearUI Color Picker", screen, shot)
    {
        _lens = new ImageBrush(Picture) { Stretch = Stretch.Fill, ViewboxUnits = BrushMappingMode.RelativeToBoundingBox };
        RenderOptions.SetBitmapScalingMode(_lens, BitmapScalingMode.NearestNeighbor);
        var rim = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));

        var glass = new Grid { Width = Cells * Cell, Height = Cells * Cell };
        var pixels = new Rectangle { RadiusX = 10, RadiusY = 10, Fill = _lens, Stroke = rim, StrokeThickness = 1 };
        RenderOptions.SetBitmapScalingMode(pixels, BitmapScalingMode.NearestNeighbor);
        glass.Children.Add(pixels);
        // Two lines, so that one of them shows on any colour.
        var middle = new Rectangle { Width = Cell + 4, Height = Cell + 4, StrokeThickness = 2, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        middle.SetResourceReference(Shape.StrokeProperty, "Brush.Accent");
        glass.Children.Add(middle);
        glass.Children.Add(new Rectangle { Width = Cell + 6, Height = Cell + 6, StrokeThickness = 1, Stroke = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });

        _value.SetResourceReference(TextBlock.ForegroundProperty, "Brush.Text");
        var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 9, 0, 0) };
        line.Children.Add(new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(6), Background = _color, BorderBrush = rim, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 8, 0) });
        line.Children.Add(_value);
        var help = new TextBlock { Text = Loc.T("Click to copy  ·  Esc to cancel"), FontSize = 10.5, Margin = new Thickness(0, 6, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis };
        help.SetResourceReference(TextBlock.ForegroundProperty, "Brush.SecondaryText");
        var all = new StackPanel { Margin = new Thickness(11), Width = Cells * Cell + 16 };
        glass.HorizontalAlignment = HorizontalAlignment.Center;
        all.Children.Add(glass);
        all.Children.Add(line);
        all.Children.Add(help);
        Note = new GlassTag(all, Cells * Cell + 40, Cells * Cell + 76);

        MouseLeftButtonUp += (_, _) => Chosen();
    }

    private string Text()
    {
        var (x, y) = Pixel;
        var c = Shot.GetPixel(x, y);
        _color.Color = Color.FromRgb(c.R, c.G, c.B);
        return ColorText.Write(c.R, c.G, c.B, SettingsStore.Current.ToolColorFormat);
    }

    protected override void PointerMoved()
    {
        var (x, y) = Pixel;
        _value.Text = Text();
        double w = Shot.Width, h = Shot.Height;
        _lens.Viewbox = new Rect((x - Cells / 2) / w, (y - Cells / 2) / h, Cells / w, Cells / h);   // past the edge of the screen it stays empty
        ShowTag(x, y);
    }

    protected override void Chosen() => CopyAndClose(Text());
}

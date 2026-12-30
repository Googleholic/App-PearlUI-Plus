using System.Globalization;

namespace PearUI.Tools;

/// <summary>A colour as text, the way style sheets write it.</summary>
internal static class ColorText
{
    /// <param name="format">"rgb", "hsl", or anything else for HEX.</param>
    public static string Write(byte r, byte g, byte b, string format)
    {
        switch (format)
        {
            case "rgb": return string.Create(CultureInfo.InvariantCulture, $"rgb({r}, {g}, {b})");
            case "hsl":
                var (h, s, l) = Hsl(r, g, b);
                return string.Create(CultureInfo.InvariantCulture, $"hsl({h}, {s}%, {l}%)");
            default: return $"#{r:X2}{g:X2}{b:X2}";
        }
    }

    /// <summary>Hue in degrees (0 to 359), saturation and lightness in per cent.</summary>
    public static (int H, int S, int L) Hsl(byte r, byte g, byte b)
    {
        int max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), range = max - min;
        double light = (max + min) / 510.0;
        if (range == 0) return (0, 0, Whole(light * 100));   // a grey has no hue
        double hue = max == r ? (g - b) / (double)range : max == g ? (b - r) / (double)range + 2 : (r - g) / (double)range + 4;
        double saturation = range / 255.0 / (1 - Math.Abs(2 * light - 1));
        return ((Whole(hue * 60) + 360) % 360, Whole(saturation * 100), Whole(light * 100));
    }

    private static int Whole(double value) => (int)Math.Round(value, MidpointRounding.AwayFromZero);
}

using System.Drawing;

namespace PearUI.Dock;

/// <summary>The part of its window the Dock uses, in pixels.</summary>
internal static class DockShape
{
    private const int Step = 64;

    /// <param name="had">What it had while it moves: it then only grows, in large steps. Empty when it stands still: exactly what is needed.</param>
    public static Rectangle Cut(RectangleF need, double scale, Rectangle had)
    {
        int left = (int)Math.Floor(need.Left * scale), top = (int)Math.Floor(need.Top * scale);
        int right = (int)Math.Ceiling(need.Right * scale), bottom = (int)Math.Ceiling(need.Bottom * scale);
        if (had.Width > 0)
        {
            if (left >= had.X && top >= had.Y && right <= had.X + had.Width && bottom <= had.Y + had.Height) return had;
            left = Math.Min(had.X, left - Step);
            right = Math.Max(had.X + had.Width, right + Step);
            top = Math.Min(had.Y, top);
            bottom = Math.Max(had.Y + had.Height, bottom);
        }
        return new Rectangle(left, top, Math.Max(1, right - left), Math.Max(1, bottom - top));
    }
}

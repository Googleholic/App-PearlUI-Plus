using PearUI.Tiling;

namespace PearUI.Tools;

/// <summary>Where things go on a frozen screen, in that screen's own pixels.</summary>
internal static class PickMath
{
    /// <summary>The pointer moves less than this between press and release: a click.</summary>
    public const int Slack = 3;

    public static bool IsDrag(int fromX, int fromY, int x, int y) => Math.Abs(x - fromX) >= Slack || Math.Abs(y - fromY) >= Slack;

    /// <summary>From one pixel to another, both counted: from 10 to 19 is 10 wide. In whichever direction it was dragged.</summary>
    public static TileRect Measure(int fromX, int fromY, int x, int y) =>
        new(Math.Min(fromX, x), Math.Min(fromY, y), Math.Abs(x - fromX) + 1, Math.Abs(y - fromY) + 1);

    /// <summary>The same point, on the screen's last pixel at most.</summary>
    public static (int X, int Y) Inside(int x, int y, int width, int height) => (Math.Clamp(x, 0, Math.Max(0, width - 1)), Math.Clamp(y, 0, Math.Max(0, height - 1)));

    /// <summary>The top left corner of something beside the pointer: below and to the right, and on the other side where there is no room.</summary>
    public static (int X, int Y) Beside(int x, int y, int w, int h, int gap, TileRect screen) =>
        (Along(x, w, gap, screen.X, screen.Right), Along(y, h, gap, screen.Y, screen.Bottom));

    private static int Along(int at, int size, int gap, int from, int to)
    {
        if (at + gap + size <= to) return at + gap;
        return at - gap - size >= from ? at - gap - size : Math.Max(from, to - size);
    }
}

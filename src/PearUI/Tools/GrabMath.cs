using PearUI.Tiling;

namespace PearUI.Tools;

internal enum GrabDo { None, Begin, Track, End, Click }

/// <summary>
/// Follows the mouse buttons for <see cref="GrabMove"/>. The release of a button is kept from the program below exactly when its press was: a
/// program never sees one without the other. A press that turns out to be a click is given back (<see cref="GrabDo.Click"/>).
/// </summary>
internal sealed class GrabGesture
{
    public const int Slack = 4;

    private bool _dragging, _keptLeft, _keptRight;

    public bool Busy { get; private set; }
    /// <summary>With the right button: the size.</summary>
    public bool Right { get; private set; }
    public int X { get; private set; }
    public int Y { get; private set; }

    /// <param name="take">The key is held and the window can be moved.</param>
    public (bool Swallow, GrabDo Do) Down(bool right, int x, int y, bool take)
    {
        bool swallow;
        var act = GrabDo.None;
        if (Busy && right != Right) swallow = true;   // the other button, halfway through
        else if (Busy)
        {
            // Pressed again without a release: it happened where it can't be seen (the lock screen).
            act = _dragging ? GrabDo.End : GrabDo.None;
            Reset();
            swallow = false;
        }
        else
        {
            swallow = take;
            if (take) (Busy, Right, X, Y) = (true, right, x, y);
        }
        if (right) _keptRight = swallow; else _keptLeft = swallow;
        return (swallow, act);
    }

    public GrabDo Move(int x, int y)
    {
        if (!Busy) return GrabDo.None;
        if (_dragging) return GrabDo.Track;
        if (Math.Abs(x - X) < Slack && Math.Abs(y - Y) < Slack) return GrabDo.None;
        _dragging = true;
        return GrabDo.Begin;
    }

    public (bool Swallow, GrabDo Do) Up(bool right)
    {
        bool swallow = right ? _keptRight : _keptLeft;
        if (right) _keptRight = false; else _keptLeft = false;
        if (!Busy || right != Right) return (swallow, GrabDo.None);
        var act = _dragging ? GrabDo.End : GrabDo.Click;
        Reset();
        return (swallow, act);
    }

    public void Reset() => Busy = _dragging = false;
}

internal static class GrabMath
{
    private const long WS_CAPTION = 0x00C00000, WS_THICKFRAME = 0x00040000, WS_CHILD = 0x40000000, WS_EX_APPWINDOW = 0x00040000;

    /// <summary>An ordinary window: no menu, tooltip or part of the desktop. For the size it also has to be one that can be resized.</summary>
    public static bool CanGrab(string windowClass, long style, long exStyle, bool size)
    {
        if (windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow" or "#32768") return false;
        if ((style & WS_CHILD) != 0) return false;
        bool resizable = (style & WS_THICKFRAME) != 0;
        return size ? resizable : resizable || (style & WS_CAPTION) == WS_CAPTION || (exStyle & WS_EX_APPWINDOW) != 0;
    }

    /// <summary>Where in the window a point is, 0 to 1 each way.</summary>
    public static (double X, double Y) Part(TileRect window, int x, int y) =>
        (Math.Clamp((x - window.X) / (double)Math.Max(1, window.W), 0, 1), Math.Clamp((y - window.Y) / (double)Math.Max(1, window.H), 0, 1));

    /// <summary>
    /// The top left corner that keeps the same part of the window under the pointer. It goes by the size the window has now: that changes when a
    /// maximised window is restored, and by itself on a display with another scale.
    /// </summary>
    public static (int X, int Y) Follow((double X, double Y) part, int x, int y, int w, int h) =>
        (x - (int)Math.Round(part.X * w), y - (int)Math.Round(part.Y * h));

    /// <summary>The corner nearest to a point.</summary>
    public static (bool Left, bool Top) Corner(TileRect window, int x, int y) => (x < window.X + window.W / 2.0, y < window.Y + window.H / 2.0);

    /// <summary>Pulls one corner by (dx, dy); the opposite one stays where it is, also at the smallest size.</summary>
    public static TileRect Resize(TileRect start, (bool Left, bool Top) corner, int dx, int dy, TileSize least)
    {
        int w = Math.Max(Math.Max(1, least.W), start.W + (corner.Left ? -dx : dx)), h = Math.Max(Math.Max(1, least.H), start.H + (corner.Top ? -dy : dy));
        return new(corner.Left ? start.Right - w : start.X, corner.Top ? start.Bottom - h : start.Y, w, h);
    }
}

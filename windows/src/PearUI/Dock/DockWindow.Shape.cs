using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using PearUI.Native;
using PearUI.Shell;

namespace PearUI.Dock;

/// <summary>
/// The Dock's window is as wide as the display and drawn by the graphics card. Such a window takes every click on it, also where nothing is
/// drawn, so it is cut to what the Dock needs: the plate, and the room above it while icons grow, jump or show their name.
/// </summary>
public partial class DockWindow
{
    /// <summary>Without the glass it stays a layered window, which lets clicks through by itself.</summary>
    private static SurfaceKind Drawing => LiquidGlass.Available ? SurfaceKind.Clear : SurfaceKind.Transparent;

    private const double Around = 4;   // DIPs: a badge stands out a little, and OLED care moves the Dock a pixel or two
    private System.Drawing.Rectangle _shape;
    private DateTime _jumpsUntil;

    /// <param name="moving">Another picture follows this one: leave room, and do not cut anew for every step.</param>
    private void CutToShape(bool moving)
    {
        if (base.Kind != SurfaceKind.Clear || Handle == IntPtr.Zero || _items.Count == 0 || !(Plate.Width > 0)) return;
        double x = Canvas.GetLeft(Plate), y = Canvas.GetTop(Plate) + HideOffset.Y;
        var need = new Rect(x, y, Plate.Width, Plate.Height);
        bool room = moving || _mouseInside || _menuOpen || _dragKey != null || DateTime.UtcNow < _jumpsUntil;
        if (room) need = new Rect(x - 24, 0, Plate.Width + 48, WindowHeightDip);
        if (NameTip.Visibility == Visibility.Visible)
            need.Union(new Rect(Canvas.GetLeft(NameTip), Canvas.GetTop(NameTip), NameTip.DesiredSize.Width, NameTip.DesiredSize.Height));
        need.Inflate(Around, Around);
        var next = DockShape.Cut(new((float)need.X, (float)need.Y, (float)need.Width, (float)need.Height), _scale, room ? _shape : default);
        if (next == _shape) return;
        _shape = next;
        IntPtr region = CreateRectRgn(next.X, next.Y, next.X + next.Width, next.Y + next.Height);
        if (Win32.SetWindowRgn(Handle, region, false) == 0) Win32.DeleteObject(region);   // otherwise it is Windows' now
    }

    [DllImport("gdi32.dll")] private static extern IntPtr CreateRectRgn(int x1, int y1, int x2, int y2);
}

using System;
using System.Collections.Generic;

namespace PearUI.MenuBar;

/// <summary>A side of the menu bar that status items can live on.</summary>
public enum BarZone { Left, Center, Right }

/// <summary>Which side of the bar an item belongs to, and which side the pointer is over while one is dragged. No WPF, so the tests can compile it.</summary>
public static class BarZones
{
    /// <summary>The middle takes this much of the bar's width on each side of its middle, even while nothing is there yet.</summary>
    public const double Reach = 0.09, Around = 40;

    public static BarZone Of(IReadOnlyDictionary<string, string> zones, string key) =>
        zones != null && zones.TryGetValue(key, out var z) ? z switch { "left" => BarZone.Left, "center" => BarZone.Center, _ => BarZone.Right } : BarZone.Right;

    /// <summary>Notes where an item went. The right side is where everything starts, so that is not written down.</summary>
    public static Dictionary<string, string> With(IReadOnlyDictionary<string, string> zones, string key, BarZone zone)
    {
        var now = zones == null ? new Dictionary<string, string>() : new Dictionary<string, string>(zones);
        if (zone == BarZone.Right) now.Remove(key); else now[key] = zone == BarZone.Left ? "left" : "center";
        return now;
    }

    /// <summary>The side under the pointer. The items on the right win where they reach into the middle.</summary>
    /// <param name="centerWidth">What the middle holds now.</param>
    /// <param name="rightStart">Where the items on the right begin.</param>
    public static BarZone At(double x, double barWidth, double centerWidth, double rightStart)
    {
        if (x >= rightStart) return BarZone.Right;
        double half = Math.Max(barWidth * Reach, centerWidth / 2 + Around);
        if (x < barWidth / 2 - half) return BarZone.Left;
        return x <= barWidth / 2 + half ? BarZone.Center : BarZone.Right;
    }

    /// <summary>
    /// True when the bar is too full: with something in the middle, when the right reaches it or the left would be cut off; otherwise when left and
    /// right meet. <paramref name="leftMatters"/>: the item in question is on the left, where the app menus alone may be cut off.
    /// </summary>
    public static bool Crowded(double barWidth, double left, double center, double right, bool leftMatters) =>
        center > 0
            ? !ClockPlacement.FitsCentered(barWidth, right, center) || leftMatters && left > ClockPlacement.LeftLimit(barWidth, center, 0)
            : left + right + 40 > barWidth;
}

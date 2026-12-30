using PearUI.Tiling;

namespace PearUI.Zones;

/// <summary>One place for a window, as parts of the screen's free area: 0 to 1, from the top left.</summary>
public sealed record Zone(double X, double Y, double W, double H)
{
    [System.Text.Json.Serialization.JsonIgnore] public double Right => X + W;
    [System.Text.Json.Serialization.JsonIgnore] public double Bottom => Y + H;
}

/// <summary>A named set of places. Saved in the settings.</summary>
public sealed class ZoneLayout
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<Zone> Zones { get; set; } = new();
    /// <summary>Space around and between the places, in pixels.</summary>
    public int Gap { get; set; } = 8;
    /// <summary>This close to where two places meet (in pixels), both count.</summary>
    public int Reach { get; set; } = 24;

    public ZoneLayout Copy() => new() { Id = Id, Name = Name, Zones = Zones.ToList(), Gap = Gap, Reach = Reach };
}

/// <summary>The arithmetic of places: where they are on a screen, which one is under the pointer, and how the editor changes them.</summary>
internal static class ZoneMath
{
    public const double Smallest = 0.05;
    private const double Same = 0.0005;

    public static List<Zone> Columns(params double[] parts)
    {
        var list = new List<Zone>();
        double sum = parts.Sum(), x = 0;
        for (int i = 0; i < parts.Length; i++) { double w = parts[i] / sum; list.Add(new(x, 0, i == parts.Length - 1 ? 1 - x : w, 1)); x += w; }
        return list;
    }

    public static List<Zone> Rows(params double[] parts) => Columns(parts).Select(z => new Zone(0, z.X, 1, z.W)).ToList();

    public static List<Zone> Grid(int columns, int rows) =>
        (from r in Enumerable.Range(0, rows) from c in Enumerable.Range(0, columns) select new Zone((double)c / columns, (double)r / rows, 1.0 / columns, 1.0 / rows)).ToList();

    /// <summary>The layouts there are without making any. On an upright screen the columns are rows.</summary>
    public static List<ZoneLayout> BuiltIn() => new()
    {
        new() { Id = "halves", Name = "Halves", Zones = Columns(1, 1) },
        new() { Id = "thirds", Name = "Thirds", Zones = Columns(1, 1, 1) },
        new() { Id = "centre", Name = "Wide centre", Zones = Columns(1, 2, 1) },
        new() { Id = "four", Name = "Four columns", Zones = Columns(1, 1, 1, 1) },
        new() { Id = "quarters", Name = "Quarters", Zones = Grid(2, 2) },
        new() { Id = "rows", Name = "Three rows", Zones = Rows(1, 1, 1) },
    };

    /// <summary>Where a place is on the screen. Neighbours share their edge to the pixel; the gap is the same around them as between them.</summary>
    public static TileRect On(Zone z, TileRect area, int gap)
    {
        int At(double part, int from, int size) => from + (int)Math.Round(Math.Clamp(part, 0, 1) * size);
        int l = At(z.X, area.X, area.W), t = At(z.Y, area.Y, area.H), r = At(z.Right, area.X, area.W), b = At(z.Bottom, area.Y, area.H);
        int half = gap / 2, rest = gap - half;
        l += z.X <= Same ? gap : rest;
        t += z.Y <= Same ? gap : rest;
        r -= z.Right >= 1 - Same ? gap : half;
        b -= z.Bottom >= 1 - Same ? gap : half;
        return new(l, t, Math.Max(1, r - l), Math.Max(1, b - t));
    }

    /// <summary>The places under the pointer: one, or those that meet there. Of places on top of each other, the smallest.</summary>
    public static List<int> At(ZoneLayout layout, TileRect area, int x, int y)
    {
        var found = new List<int>();
        if (!area.Contains(x, y)) return found;
        var rects = layout.Zones.Select(z => On(z, area, 0)).ToList();
        int home = -1;
        for (int i = 0; i < rects.Count; i++)
            if (rects[i].Contains(x, y) && (home < 0 || (long)rects[i].W * rects[i].H < (long)rects[home].W * rects[home].H)) home = i;
        if (home < 0) return found;
        found.Add(home);
        // Never so far in that a narrow place cannot be had by itself.
        int reach = Math.Min(layout.Reach, Math.Min(rects[home].W, rects[home].H) / 5);
        for (int i = 0; i < rects.Count; i++)
            if (i != home && !rects[i].Overlaps(rects[home]) && Distance(rects[i], x, y) <= reach) found.Add(i);
        found.Sort();
        return found;
    }

    private static int Distance(TileRect r, int x, int y) =>
        Math.Max(Math.Max(r.X - x, x - r.Right + 1), Math.Max(r.Y - y, y - r.Bottom + 1));

    /// <summary>The rectangle around these places: a window dropped where they meet takes them all.</summary>
    public static TileRect Around(ZoneLayout layout, IReadOnlyCollection<int> zones, TileRect area)
    {
        var rects = zones.Select(i => On(layout.Zones[i], area, layout.Gap)).ToList();
        int l = rects.Min(r => r.X), t = rects.Min(r => r.Y);
        return new(l, t, rects.Max(r => r.Right) - l, rects.Max(r => r.Bottom) - t);
    }

    /// <summary>The place next to where the window is now, going round at the ends; the first one when it is in none.</summary>
    public static int Next(ZoneLayout layout, TileRect area, TileRect window, int step)
    {
        int n = layout.Zones.Count;
        if (n == 0) return -1;
        int now = layout.Zones.FindIndex(z => On(z, area, layout.Gap).Near(window, 4));
        return now < 0 ? (step > 0 ? 0 : n - 1) : ((now + step) % n + n) % n;
    }

    // ---------- the editor

    /// <summary>Cuts a place in two at a part of the screen. Nothing happens when one half would be too small.</summary>
    public static bool Split(List<Zone> zones, int index, bool sideBySide, double at)
    {
        var z = zones[index];
        double before = at - (sideBySide ? z.X : z.Y), after = (sideBySide ? z.Right : z.Bottom) - at;
        if (before < Smallest || after < Smallest) return false;
        zones[index] = sideBySide ? z with { W = before } : z with { H = before };
        zones.Insert(index + 1, sideBySide ? new(at, z.Y, after, z.H) : new(z.X, at, z.W, after));
        return true;
    }

    /// <summary>Takes a place away. The neighbours along one whole side of it grow into the room; without such a side it is left empty.</summary>
    public static bool Remove(List<Zone> zones, int index)
    {
        if (zones.Count < 2) return false;
        var z = zones[index];
        zones.RemoveAt(index);
        foreach (var side in new[] { TileSide.Left, TileSide.Right, TileSide.Up, TileSide.Down })
        {
            bool flat = side is TileSide.Left or TileSide.Right;
            var beside = Enumerable.Range(0, zones.Count).Where(i =>
            {
                var o = zones[i];
                bool touches = Near(side switch { TileSide.Left => o.Right - z.X, TileSide.Right => o.X - z.Right, TileSide.Up => o.Bottom - z.Y, _ => o.Y - z.Bottom }, 0);
                return touches && (flat ? o.Y >= z.Y - Same && o.Bottom <= z.Bottom + Same : o.X >= z.X - Same && o.Right <= z.Right + Same);
            }).ToList();
            if (beside.Count == 0 || !Near(beside.Sum(i => flat ? zones[i].H : zones[i].W), flat ? z.H : z.W)) continue;
            foreach (int i in beside)
            {
                var o = zones[i];
                zones[i] = side switch
                {
                    TileSide.Left => o with { W = z.Right - o.X },
                    TileSide.Right => o with { X = z.X, W = o.Right - z.X },
                    TileSide.Up => o with { H = z.Bottom - o.Y },
                    _ => o with { Y = z.Y, H = o.Bottom - z.Y },
                };
            }
            return true;
        }
        return true;
    }

    /// <summary>An edge between places that can be pulled: where it is, and how far it runs.</summary>
    public readonly record struct Edge(bool Upright, double At, double From, double To);

    /// <summary>The edges inside the screen. Pieces in line with each other that touch are one edge.</summary>
    public static List<Edge> Edges(List<Zone> zones)
    {
        var pieces = new List<Edge>();
        foreach (var a in zones)
            foreach (var b in zones)
            {
                if (Near(a.Right, b.X) && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y) > Same) pieces.Add(new(true, b.X, Math.Min(a.Y, b.Y), Math.Max(a.Bottom, b.Bottom)));
                if (Near(a.Bottom, b.Y) && Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X) > Same) pieces.Add(new(false, b.Y, Math.Min(a.X, b.X), Math.Max(a.Right, b.Right)));
            }
        var edges = new List<Edge>();
        foreach (var p in pieces.OrderBy(p => p.Upright).ThenBy(p => Math.Round(p.At, 3)).ThenBy(p => p.From))
        {
            int last = edges.Count - 1;
            // Only pieces that overlap move together: two that merely meet end to end stay separate.
            if (last >= 0 && edges[last].Upright == p.Upright && Near(edges[last].At, p.At) && p.From < edges[last].To - Same)
                edges[last] = edges[last] with { To = Math.Max(edges[last].To, p.To) };
            else edges.Add(p);
        }
        return edges;
    }

    /// <summary>Pulls an edge to another part of the screen, as far as the places on both sides allow. Returns where it ended up.</summary>
    public static double Pull(List<Zone> zones, Edge edge, double to)
    {
        bool Along(Zone z) => edge.Upright ? z.Y >= edge.From - Same && z.Bottom <= edge.To + Same : z.X >= edge.From - Same && z.Right <= edge.To + Same;
        var before = Enumerable.Range(0, zones.Count).Where(i => Along(zones[i]) && Near(edge.Upright ? zones[i].Right : zones[i].Bottom, edge.At)).ToList();
        var after = Enumerable.Range(0, zones.Count).Where(i => Along(zones[i]) && Near(edge.Upright ? zones[i].X : zones[i].Y, edge.At)).ToList();
        if (before.Count == 0 || after.Count == 0) return edge.At;
        double low = before.Max(i => edge.Upright ? zones[i].X : zones[i].Y) + Smallest, high = after.Min(i => edge.Upright ? zones[i].Right : zones[i].Bottom) - Smallest;
        if (low > high) return edge.At;
        to = Math.Clamp(to, low, high);
        foreach (int i in before) zones[i] = edge.Upright ? zones[i] with { W = to - zones[i].X } : zones[i] with { H = to - zones[i].Y };
        foreach (int i in after) zones[i] = edge.Upright ? new(to, zones[i].Y, zones[i].Right - to, zones[i].H) : new(zones[i].X, to, zones[i].W, zones[i].Bottom - to);
        return to;
    }

    private static bool Near(double a, double b) => Math.Abs(a - b) < Same;
}

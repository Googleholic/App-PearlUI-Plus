using System.Text.Json;

namespace PearUI.Zones;

/// <summary>Reads the layouts someone made in PowerToys' FancyZones, and which display uses which, from its settings files. Never writes them.</summary>
internal static class FancyZonesImport
{
    /// <param name="Screens">The monitor's model as Windows writes it ("ABC1234") and the id of its layout.</param>
    public sealed record Result(List<ZoneLayout> Layouts, Dictionary<string, string> Screens);

    /// <param name="custom">custom-layouts.json</param>
    /// <param name="applied">applied-layouts.json; may be missing</param>
    /// <param name="desktop">The virtual desktop in front: FancyZones keeps a layout for each, this keeps one for each display.</param>
    public static Result Read(string custom, string applied, Guid desktop)
    {
        var layouts = new List<ZoneLayout>();
        var screens = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Items(custom, "custom-layouts"))
        {
            try { if (Layout(e) is { Zones.Count: > 0 } made) layouts.Add(made); }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException or IndexOutOfRangeException) { }   // one odd layout does not lose the rest
        }

        var votes = new Dictionary<string, List<(string Id, bool Here)>>(StringComparer.OrdinalIgnoreCase);
        foreach (var e in Items(applied, "applied-layouts"))
        {
            try
            {
                var device = e.GetProperty("device");
                string monitor = device.GetProperty("monitor").GetString();
                var used = e.GetProperty("applied-layout");
                string id = used.GetProperty("type").GetString() == "custom" ? IdOf(used.GetProperty("uuid").GetString()) : Template(used, layouts);
                if (string.IsNullOrEmpty(monitor) || monitor.StartsWith('\\') || monitor is "Default_Monitor" or "WinDisc") continue;   // what a display is called while it is asleep
                if (id == null || (id.StartsWith("fz-") && layouts.All(l => l.Id != id))) continue;
                bool here = Guid.TryParse(device.TryGetProperty("virtual-desktop", out var d) ? d.GetString() : "", out var g) && g == desktop && g != Guid.Empty;
                if (!votes.TryGetValue(monitor, out var list)) votes[monitor] = list = new();
                list.Add((id, here));
            }
            catch (Exception ex) when (ex is KeyNotFoundException or InvalidOperationException or FormatException) { }
        }
        // The layout of the desktop in front, otherwise the one most desktops have.
        foreach (var (monitor, list) in votes)
            screens[monitor] = list.GroupBy(v => v.Id).OrderByDescending(g => g.Any(v => v.Here)).ThenByDescending(g => g.Count()).First().Key;
        // Layouts made only because a display used one of FancyZones' own: keep those that ended up in use.
        layouts.RemoveAll(l => l.Id.StartsWith("fzt-") && !screens.ContainsValue(l.Id));
        return new(layouts, screens);
    }

    private static List<JsonElement> Items(string json, string name)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try
        {
            using var doc = JsonDocument.Parse(json.TrimStart('\uFEFF'));
            return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var list) && list.ValueKind == JsonValueKind.Array
                ? list.EnumerateArray().Select(e => e.Clone()).ToList() : new();
        }
        catch (JsonException) { return new(); }
    }

    private static string IdOf(string uuid) => "fz-" + (uuid ?? "").Trim('{', '}').ToLowerInvariant();

    private static ZoneLayout Layout(JsonElement e)
    {
        var info = e.GetProperty("info");
        var made = new ZoneLayout { Id = IdOf(e.GetProperty("uuid").GetString()), Name = e.GetProperty("name").GetString() ?? "" };
        made.Reach = Math.Clamp(Number(info, "sensitivity-radius", 20), 0, 200);
        if (e.GetProperty("type").GetString() == "canvas")
        {
            double w = info.GetProperty("ref-width").GetDouble(), h = info.GetProperty("ref-height").GetDouble();
            if (w <= 0 || h <= 0) return null;
            made.Gap = 0;   // drawn by hand, gaps included
            foreach (var z in info.GetProperty("zones").EnumerateArray())
            {
                double x = Math.Clamp(z.GetProperty("X").GetDouble() / w, 0, 1), y = Math.Clamp(z.GetProperty("Y").GetDouble() / h, 0, 1);
                double zw = Math.Min(z.GetProperty("width").GetDouble() / w, 1 - x), zh = Math.Min(z.GetProperty("height").GetDouble() / h, 1 - y);
                if (zw > 0 && zh > 0) made.Zones.Add(new(x, y, zw, zh));
            }
            return made;
        }

        made.Gap = info.TryGetProperty("show-spacing", out var show) && !show.GetBoolean() ? 0 : Math.Clamp(Number(info, "spacing", 0), 0, 100);
        var rows = Starts(info.GetProperty("rows-percentage"));
        var columns = Starts(info.GetProperty("columns-percentage"));
        var map = info.GetProperty("cell-child-map").EnumerateArray().Select(r => r.EnumerateArray().Select(c => c.GetInt32()).ToArray()).ToArray();
        // A place that covers several cells has its number in each of them.
        foreach (int n in map.SelectMany(r => r).Distinct().OrderBy(n => n))
        {
            var cells = (from r in Enumerable.Range(0, map.Length) from c in Enumerable.Range(0, map[r].Length) where map[r][c] == n select (r, c)).ToList();
            double x = columns[cells.Min(c => c.c)], y = rows[cells.Min(c => c.r)];
            made.Zones.Add(new(x, y, columns[cells.Max(c => c.c) + 1] - x, rows[cells.Max(c => c.r) + 1] - y));
        }
        return made;
    }

    private static int Number(JsonElement e, string name, int otherwise) => e.TryGetProperty(name, out var v) && v.TryGetInt32(out int n) ? n : otherwise;

    /// <summary>Sizes that add up to 10000, as where each one starts, with the end after the last.</summary>
    private static double[] Starts(JsonElement sizes)
    {
        var parts = sizes.EnumerateArray().Select(p => p.GetDouble()).ToArray();
        double sum = parts.Sum(), at = 0;
        var starts = new double[parts.Length + 1];
        for (int i = 0; i < parts.Length; i++) { starts[i] = at / sum; at += parts[i]; }
        starts[^1] = 1;
        return starts;
    }

    /// <summary>One of FancyZones' own layouts: the same places, made here.</summary>
    private static string Template(JsonElement used, List<ZoneLayout> layouts)
    {
        string type = used.GetProperty("type").GetString();
        int n = Math.Clamp(Number(used, "zone-count", 3), 1, 12);
        var even = Enumerable.Repeat(1.0, n).ToArray();
        var zones = type switch
        {
            "columns" => ZoneMath.Columns(even),
            "rows" => ZoneMath.Rows(even),
            "priority-grid" when n == 3 => ZoneMath.Columns(1, 2, 1),
            "priority-grid" when n == 2 => ZoneMath.Columns(2, 1),
            "grid" or "priority-grid" when n is 4 or 6 => ZoneMath.Grid(n / 2, 2),
            "grid" or "priority-grid" => ZoneMath.Columns(even),
            _ => null,   // "blank", "focus"
        };
        if (zones == null) return null;
        int gap = used.TryGetProperty("show-spacing", out var show) && !show.GetBoolean() ? 0 : Math.Clamp(Number(used, "spacing", 16), 0, 100);
        string id = $"fzt-{type}-{n}-{gap}";
        if (layouts.All(l => l.Id != id))
            layouts.Add(new() { Id = id, Name = type switch { "columns" => n + " columns", "rows" => n + " rows", "grid" => "Grid of " + n, _ => "Priority grid" }, Zones = zones, Gap = gap, Reach = Math.Clamp(Number(used, "sensitivity-radius", 20), 0, 200) });
        return id;
    }
}

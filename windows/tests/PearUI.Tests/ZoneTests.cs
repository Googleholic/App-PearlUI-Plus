using PearUI.Tiling;
using PearUI.Zones;
using Xunit;

namespace PearUI.Tests;

public class ZoneTests
{
    private static readonly TileRect Area = new(100, 40, 1601, 900);

    private static ZoneLayout Layout(List<Zone> zones, int gap = 0, int reach = 20) => new() { Zones = zones, Gap = gap, Reach = reach };

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(16)]
    public void Columns_fill_the_screen_with_the_same_gap_everywhere(int gap)
    {
        var r = ZoneMath.Columns(1, 1, 1).Select(z => ZoneMath.On(z, Area, gap)).ToList();
        Assert.Equal(Area.X + gap, r[0].X);
        Assert.Equal(Area.Right - gap, r[2].Right);
        Assert.Equal(gap, r[1].X - r[0].Right);
        Assert.Equal(gap, r[2].X - r[1].Right);
        Assert.All(r, z => Assert.Equal((Area.Y + gap, Area.Bottom - gap), (z.Y, z.Bottom)));
    }

    [Fact]
    public void Where_two_places_meet_both_count_and_the_window_takes_both()
    {
        var l = Layout(ZoneMath.Columns(1, 1, 1, 1), gap: 10);
        var area = new TileRect(0, 0, 1600, 900);
        Assert.Equal(new[] { 0 }, ZoneMath.At(l, area, 200, 400));
        Assert.Equal(new[] { 0, 1 }, ZoneMath.At(l, area, 395, 400));
        Assert.Equal(new[] { 0, 1 }, ZoneMath.At(l, area, 405, 400));
        Assert.Empty(ZoneMath.At(l, area, 1700, 400));
        Assert.Equal(new TileRect(10, 10, 785, 880), ZoneMath.Around(l, new[] { 0, 1 }, area));
    }

    [Fact]
    public void Four_places_meet_in_a_corner()
        => Assert.Equal(new[] { 0, 1, 2, 3 }, ZoneMath.At(Layout(ZoneMath.Grid(2, 2)), new(0, 0, 1000, 1000), 505, 495));

    [Fact]
    public void A_narrow_place_can_still_be_had_by_itself()
        => Assert.Equal(new[] { 0 }, ZoneMath.At(Layout(ZoneMath.Columns(1, 9), reach: 200), new(0, 0, 1000, 1000), 50, 500));

    [Fact]
    public void Of_places_on_top_of_each_other_the_smallest_counts()
        => Assert.Equal(new[] { 1 }, ZoneMath.At(Layout(new() { new(0, 0, 1, 1), new(0.25, 0.25, 0.5, 0.5) }), new(0, 0, 1000, 1000), 500, 500));

    [Fact]
    public void The_keys_go_round_the_places()
    {
        var l = Layout(ZoneMath.Columns(1, 1, 1), gap: 8);
        Assert.Equal(0, ZoneMath.Next(l, Area, new(300, 300, 400, 300), 1));
        Assert.Equal(1, ZoneMath.Next(l, Area, ZoneMath.On(l.Zones[0], Area, 8), 1));
        Assert.Equal(2, ZoneMath.Next(l, Area, ZoneMath.On(l.Zones[0], Area, 8), -1));
    }

    [Fact]
    public void Splitting_and_removing_leaves_no_hole()
    {
        var z = ZoneMath.Columns(1, 1);
        Assert.True(ZoneMath.Split(z, 1, sideBySide: false, 0.4));
        Assert.Equal(3, z.Count);
        Assert.False(ZoneMath.Split(z, 0, true, 0.01));
        ZoneMath.Remove(z, 0);   // the two on the right grow over it
        Assert.All(z, o => Assert.Equal((0.0, 1.0), (o.X, o.W), new Close()));
        Assert.Equal(1, z.Sum(o => o.W * o.H), 6);
        ZoneMath.Remove(z, 0);
        Assert.False(ZoneMath.Remove(z, 0));
        Assert.Single(z);
    }

    [Fact]
    public void An_edge_moves_everything_along_it_and_stops_in_time()
    {
        var z = new List<Zone> { new(0, 0, 0.5, 1), new(0.5, 0, 0.5, 0.5), new(0.5, 0.5, 0.5, 0.5) };
        var upright = Assert.Single(ZoneMath.Edges(z), e => e.Upright);
        Assert.Equal(0.3, ZoneMath.Pull(z, upright, 0.3), 6);
        Assert.Equal(0.3, z[0].W, 6);
        Assert.All(z.Skip(1), o => Assert.Equal(0.7, o.W, 6));
        upright = Assert.Single(ZoneMath.Edges(z), e => e.Upright);
        Assert.Equal(ZoneMath.Smallest, ZoneMath.Pull(z, upright, -1), 6);
        Assert.Equal(1, z.Sum(o => o.W * o.H), 6);
    }

    [Fact]
    public void In_a_grid_each_half_of_a_line_moves_by_itself()
    {
        var z = ZoneMath.Grid(2, 2);
        Assert.Equal(4, ZoneMath.Edges(z).Count);
        ZoneMath.Pull(z, ZoneMath.Edges(z).First(e => e.Upright), 0.7);
        Assert.Equal(new[] { 0.7, 0.5 }, z.Where(o => o.X == 0).Select(o => Math.Round(o.W, 6)));
    }

    private const string Custom = """
        { "custom-layouts": [
          { "uuid": "{AAAAAAAA-0000-0000-0000-000000000001}", "name": "Mine", "type": "grid", "info": { "rows": 2, "columns": 3,
            "rows-percentage": [4000, 6000], "columns-percentage": [2500, 5000, 2500], "cell-child-map": [[0, 1, 2], [0, 1, 3]],
            "show-spacing": true, "spacing": 12, "sensitivity-radius": 80 } },
          { "uuid": "{AAAAAAAA-0000-0000-0000-000000000002}", "name": "Drawn", "type": "canvas", "info": { "ref-width": 1000, "ref-height": 500,
            "zones": [ { "X": 100, "Y": 50, "width": 400, "height": 250 }, { "X": 900, "Y": 0, "width": 400, "height": 500 } ], "sensitivity-radius": 20 } },
          { "uuid": "{AAAAAAAA-0000-0000-0000-000000000003}", "name": "Broken", "type": "grid", "info": { "rows": 1 } } ] }
        """;

    private static string Applied(params (string Monitor, string Desktop, string Uuid, string Type)[] all) =>
        "{\"applied-layouts\":[" + string.Join(",", all.Select(a => $$$"""{"device":{"monitor":"{{{a.Monitor}}}","virtual-desktop":"{{{a.Desktop}}}"},"applied-layout":{"uuid":"{{{a.Uuid}}}","type":"{{{a.Type}}}","show-spacing":true,"spacing":16,"zone-count":3,"sensitivity-radius":20}}""")) + "]}";

    [Fact]
    public void FancyZones_layouts_come_over()
    {
        var r = FancyZonesImport.Read(Custom, null, Guid.Empty);
        Assert.Equal(new[] { "Mine", "Drawn" }, r.Layouts.Select(l => l.Name));
        var mine = r.Layouts[0];
        Assert.Equal((12, 80), (mine.Gap, mine.Reach));
        Assert.Equal(new Zone[] { new(0, 0, 0.25, 1), new(0.25, 0, 0.5, 1), new(0.75, 0, 0.25, 0.4), new(0.75, 0.4, 0.25, 0.6) }, mine.Zones);
        Assert.Equal(new Zone(0.1, 0.1, 0.4, 0.5), r.Layouts[1].Zones[0]);
        Assert.Equal(1, r.Layouts[1].Zones[1].Right, 6);   // kept on the screen
    }

    [Fact]
    public void A_display_gets_the_layout_of_the_desktop_in_front()
    {
        const string here = "{11111111-0000-0000-0000-000000000000}", there = "{22222222-0000-0000-0000-000000000000}", mine = "{AAAAAAAA-0000-0000-0000-000000000001}", none = "{00000000-0000-0000-0000-000000000000}";
        var r = FancyZonesImport.Read(Custom, Applied(("ABC1", here, mine, "custom"), ("ABC1", there, none, "rows"), ("ABC1", none, none, "rows"),
            ("ABC2", there, none, "priority-grid"), ("ABC3", here, "{99999999-0000-0000-0000-000000000000}", "custom"), ("ABC4", here, none, "blank"), ("Default_Monitor", here, none, "grid"), ("\\\\\\\\.\\\\DISPLAY1", here, none, "grid")), Guid.Parse(here));
        Assert.Equal("Mine", r.Layouts.Single(l => l.Id == r.Screens["abc1"]).Name);
        Assert.Equal(0.5, r.Layouts.Single(l => l.Id == r.Screens["ABC2"]).Zones[1].W, 6);
        Assert.False(r.Screens.ContainsKey("ABC3"));
        Assert.Equal(2, r.Screens.Count);   // nor any of the names a sleeping display goes by
        Assert.DoesNotContain(r.Layouts, l => l.Name == "3 rows");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void Unreadable_files_give_nothing(string text) => Assert.Empty(FancyZonesImport.Read(text, text, Guid.Empty).Layouts);

    private sealed class Close : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) < 1e-6 && Math.Abs(a.Item2 - b.Item2) < 1e-6;
        public int GetHashCode((double, double) v) => 0;
    }
}

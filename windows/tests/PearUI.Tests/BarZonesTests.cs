using PearUI.MenuBar;
using Xunit;

namespace PearUI.Tests;

public class BarZonesTests
{
    [Fact]
    public void Everything_starts_on_the_right_and_going_back_leaves_no_trace()
    {
        Assert.Equal(BarZone.Right, BarZones.Of(null, "media"));
        var zones = BarZones.With(null, "media", BarZone.Center);
        Assert.Equal(BarZone.Center, BarZones.Of(zones, "media"));
        zones = BarZones.With(zones, "wifi", BarZone.Left);
        Assert.Equal(BarZone.Left, BarZones.Of(zones, "wifi"));
        zones = BarZones.With(zones, "media", BarZone.Right);
        Assert.Equal(new[] { "wifi" }, zones.Keys);
        Assert.Equal(BarZone.Right, BarZones.Of(new Dictionary<string, string> { ["x"] = "nonsense" }, "x"));
    }

    [Theory]
    [InlineData(200, BarZone.Left)]
    [InlineData(960, BarZone.Center)]
    [InlineData(1100, BarZone.Center)]
    [InlineData(1300, BarZone.Right)]
    [InlineData(1600, BarZone.Right)]
    public void The_side_under_the_pointer(double x, BarZone zone) => Assert.Equal(zone, BarZones.At(x, 1920, 0, 1500));

    [Fact]
    public void The_items_on_the_right_win_in_the_middle() => Assert.Equal(BarZone.Right, BarZones.At(1000, 1920, 200, 980));

    [Fact]
    public void A_full_bar_is_noticed()
    {
        Assert.False(BarZones.Crowded(1920, 400, 0, 600, false));
        Assert.True(BarZones.Crowded(1000, 400, 0, 600, false));
        Assert.False(BarZones.Crowded(1920, 400, 200, 600, true));
        Assert.True(BarZones.Crowded(1920, 400, 200, 900, false));   // the right reaches the middle
        Assert.True(BarZones.Crowded(1920, 900, 200, 300, true));    // the left would be cut off
        Assert.False(BarZones.Crowded(1920, 900, 200, 300, false));  // only the app menus would
    }
}

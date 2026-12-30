using System.Drawing;
using PearUI.Dock;
using Xunit;

namespace PearUI.Tests;

public class DockShapeTests
{
    [Fact]
    public void StandingStillItIsExactlyWhatIsNeeded() =>
        Assert.Equal(new Rectangle(150, 75, 301, 61), DockShape.Cut(new RectangleF(100.25f, 50.25f, 200, 40), 1.5, default));

    [Fact]
    public void WhileMovingItOnlyGrowsAndNotForEveryStep()
    {
        var had = new Rectangle(100, 0, 400, 150);
        Assert.Equal(had, DockShape.Cut(new RectangleF(120, 10, 300, 100), 1, had));
        var more = DockShape.Cut(new RectangleF(95, 10, 410, 140), 1, had);
        Assert.True(more.X < 95 && more.X + more.Width > 505);
        Assert.Equal((0, 150), (more.Y, more.Height));
        Assert.Equal(more, DockShape.Cut(new RectangleF(90, 10, 420, 140), 1, more));
    }

    [Fact]
    public void ItIsNeverEmpty() => Assert.True(DockShape.Cut(new RectangleF(5, 5, 0, 0), 1, default) is { Width: >= 1, Height: >= 1 });
}

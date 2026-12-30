using PearUI.Core;
using PearUI.Shell;
using PearUI.Tiling;
using PearUI.Tools;
using Xunit;

namespace PearUI.Tests;

/// <summary>Settings → Shortcuts → Tools: colours, measuring, keeping awake, always on top, grab and move.</summary>
public class ToolsTests
{
    [Fact]
    public void Everything_is_off_until_switched_on()
    {
        var s = new AppSettings();
        Assert.False(s.ToolColorPicker || s.ToolRuler || s.ToolKeepAwake || s.ToolAlwaysOnTop || s.ToolGrabMove || s.ToolPastePlain);
        Assert.Equal(("hex", "alt"), (s.ToolColorFormat, s.ToolGrabKey));
    }

    // ---------- colours ----------
    [Theory]
    [InlineData(30, 144, 255, "hex", "#1E90FF")]
    [InlineData(30, 144, 255, "rgb", "rgb(30, 144, 255)")]
    [InlineData(30, 144, 255, "hsl", "hsl(210, 100%, 56%)")]
    [InlineData(0, 0, 0, "hex", "#000000")]
    [InlineData(5, 6, 7, "something else", "#050607")]
    [InlineData(5, 6, 7, null, "#050607")]
    public void Writes_a_colour(int r, int g, int b, string format, string expected) =>
        Assert.Equal(expected, ColorText.Write((byte)r, (byte)g, (byte)b, format));

    [Theory]
    [InlineData(0, 0, 0, 0, 0, 0)]
    [InlineData(255, 255, 255, 0, 0, 100)]
    [InlineData(128, 128, 128, 0, 0, 50)]
    [InlineData(255, 0, 0, 0, 100, 50)]
    [InlineData(0, 255, 0, 120, 100, 50)]
    [InlineData(0, 0, 255, 240, 100, 50)]
    [InlineData(255, 0, 255, 300, 100, 50)]
    [InlineData(255, 0, 1, 0, 100, 50)]   // just under 360 degrees is written as 0
    public void Hue_saturation_lightness(int r, int g, int b, int h, int s, int l) =>
        Assert.Equal((h, s, l), ColorText.Hsl((byte)r, (byte)g, (byte)b));

    // ---------- measuring ----------
    [Fact]
    public void Counts_both_ends_in_any_direction()
    {
        Assert.Equal(new TileRect(10, 20, 10, 5), PickMath.Measure(10, 20, 19, 24));
        Assert.Equal(new TileRect(10, 20, 10, 5), PickMath.Measure(19, 24, 10, 20));
        Assert.Equal(new TileRect(7, 7, 1, 1), PickMath.Measure(7, 7, 7, 7));
    }

    [Fact]
    public void A_small_move_is_a_click()
    {
        Assert.False(PickMath.IsDrag(5, 5, 7, 3));
        Assert.True(PickMath.IsDrag(5, 5, 5, 8));
        Assert.True(PickMath.IsDrag(5, 5, 2, 5));
    }

    [Fact]
    public void Stays_on_the_screens_own_pixels()
    {
        Assert.Equal((0, 1079), PickMath.Inside(-4, 1080, 1920, 1080));
        Assert.Equal((1919, 0), PickMath.Inside(5000, 0, 1920, 1080));
    }

    [Fact]
    public void The_label_goes_to_the_side_with_room()
    {
        var left = new TileRect(-1920, 0, 1920, 1080);   // a screen to the left of the main one
        Assert.Equal((-1880, 120), PickMath.Beside(-1900, 100, 200, 100, 20, left));
        Assert.Equal((-230, 930), PickMath.Beside(-10, 1050, 200, 100, 20, left));
        Assert.Equal((0, 0), PickMath.Beside(100, 100, 300, 300, 20, new TileRect(0, 0, 250, 250)));   // no room anywhere
    }

    // ---------- keep awake ----------
    [Fact]
    public void Awake_for_a_while_ends_by_itself()
    {
        var plan = AwakePlan.For(30, 1000);
        Assert.Equal(30 * 60_000, plan.Wait(1000));
        Assert.False(plan.Over(1000 + 30 * 60_000 - 1));
        Assert.True(plan.Over(1000 + 30 * 60_000));
        Assert.Equal(0, plan.Wait(long.MaxValue));   // the PC slept past the end
    }

    [Fact]
    public void Awake_until_switched_off_waits_for_nothing()
    {
        var plan = default(AwakePlan).Toggled(5);
        Assert.True(plan.On);
        Assert.False(plan.Over(long.MaxValue));
        Assert.Equal(-1, plan.Wait(5));
        Assert.Equal(default, plan.Toggled(6));
        Assert.Equal(-1, default(AwakePlan).Wait(5));
    }

    [Fact]
    public void Toggling_switches_a_timed_one_off_but_not_one_that_is_over()
    {
        var plan = AwakePlan.For(1, 0);
        Assert.False(plan.Toggled(59_999).On);
        Assert.True(plan.Toggled(60_000).On);
    }

    // ---------- always on top ----------
    [Fact]
    public void Undo_puts_back_only_what_was_changed()
    {
        var now = new Dictionary<long, (uint, bool)> { [1] = (10, true), [2] = (20, false), [3] = (30, true), [4] = (99, true), [5] = (50, false) };
        (uint, bool)? Look(long w) => now.TryGetValue(w, out var s) ? s : null;
        var record = new TopmostRecord();
        record.Changed(1, 10, was: false, now: true);
        record.Changed(2, 20, was: true, now: false);    // was on top by itself
        record.Changed(3, 30, was: false, now: true);
        record.Changed(3, 30, was: true, now: false);    // and back again: nothing to undo
        record.Changed(4, 40, was: false, now: true);    // the number belongs to another window now
        record.Changed(5, 50, was: false, now: true);    // its own program took it down since
        record.Changed(6, 60, was: false, now: true);    // closed
        Assert.Equal(new[] { (1L, false), (2L, true) }, record.Undo(Look).OrderBy(w => w.Window));
        Assert.Equal(0, record.Count);
        Assert.Empty(record.Undo(Look));
    }

    [Fact]
    public void Forgets_windows_that_are_gone()
    {
        var record = new TopmostRecord();
        record.Changed(1, 10, false, true);
        record.Changed(2, 20, false, true);
        record.Tidy(w => w == 1 ? (10u, true) : null);
        Assert.Equal(1, record.Count);
        record.Changed(1, 11, was: false, now: true);   // a new window with the same number starts afresh
        record.Changed(1, 11, was: true, now: false);
        Assert.Equal(0, record.Count);
    }

    // ---------- grab and move: the buttons ----------
    [Fact]
    public void Without_the_key_nothing_is_kept()
    {
        var g = new GrabGesture();
        Assert.Equal((false, GrabDo.None), g.Down(false, 0, 0, take: false));
        Assert.Equal(GrabDo.None, g.Move(50, 50));
        Assert.Equal((false, GrabDo.None), g.Up(false));
    }

    [Fact]
    public void A_drag_begins_after_a_few_pixels()
    {
        var g = new GrabGesture();
        Assert.Equal((true, GrabDo.None), g.Down(true, 100, 100, take: true));
        Assert.Equal(GrabDo.None, g.Move(103, 97));
        Assert.Equal(GrabDo.Begin, g.Move(104, 100));
        Assert.Equal(GrabDo.Track, g.Move(100, 100));
        Assert.True(g.Right);
        Assert.Equal((true, GrabDo.End), g.Up(true));
        Assert.False(g.Busy);
    }

    [Fact]
    public void A_click_is_given_back()
    {
        var g = new GrabGesture();
        g.Down(false, 10, 10, true);
        Assert.Equal((true, GrabDo.Click), g.Up(false));
    }

    [Fact]
    public void The_other_button_is_kept_whole()
    {
        var g = new GrabGesture();
        g.Down(false, 0, 0, true);
        g.Move(20, 0);
        Assert.Equal((true, GrabDo.None), g.Down(true, 20, 0, false));
        Assert.Equal((true, GrabDo.End), g.Up(false));
        Assert.Equal((true, GrabDo.None), g.Up(true));    // after the drag, and still without its press
        Assert.Equal((false, GrabDo.None), g.Up(true));
    }

    [Fact]
    public void A_release_that_was_never_seen_ends_the_drag_at_the_next_press()
    {
        var g = new GrabGesture();
        g.Down(false, 0, 0, true);
        g.Move(20, 0);
        Assert.Equal((false, GrabDo.End), g.Down(false, 20, 0, false));
        Assert.Equal((false, GrabDo.None), g.Up(false));
    }

    // ---------- grab and move: which windows, and where to ----------
    [Theory]
    [InlineData("Notepad", 0x00CF0000L, 0L, true, true)]
    [InlineData("Dialog", 0x00C80000L, 0L, true, false)]                     // a title bar, but one size only
    [InlineData("Frameless", 0x80040000L, 0L, true, true)]
    [InlineData("Splash", 0x80000000L, 0L, false, false)]
    [InlineData("Player", 0x80000000L, 0x00040000L, true, false)]            // borderless, with a place in the taskbar
    [InlineData("Progman", 0x00CF0000L, 0L, false, false)]
    [InlineData("#32768", 0x80800000L, 0L, false, false)]
    [InlineData("Child", 0x40CF0000L, 0L, false, false)]
    public void Only_ordinary_windows(string name, long style, long exStyle, bool move, bool size)
    {
        Assert.Equal(move, GrabMath.CanGrab(name, style, exStyle, size: false));
        Assert.Equal(size, GrabMath.CanGrab(name, style, exStyle, size: true));
    }

    [Fact]
    public void The_same_part_stays_under_the_pointer()
    {
        var part = GrabMath.Part(new TileRect(100, 50, 801, 601), 333, 77);
        Assert.Equal((100, 50), GrabMath.Follow(part, 333, 77, 801, 601));
        Assert.Equal((-100, 60), GrabMath.Follow(part, 133, 87, 801, 601));

        // Restored from maximised: smaller, with the pointer still inside at the same part of it.
        var half = GrabMath.Part(new TileRect(0, 0, 2000, 1000), 1500, 10);
        Assert.Equal((750, 5), GrabMath.Follow(half, 1500, 10, 1000, 500));
    }

    [Theory]
    [InlineData(110, 110, true, true)]
    [InlineData(490, 110, false, true)]
    [InlineData(110, 390, true, false)]
    [InlineData(490, 390, false, false)]
    public void Finds_the_nearest_corner(int x, int y, bool left, bool top) =>
        Assert.Equal((left, top), GrabMath.Corner(new TileRect(100, 100, 400, 300), x, y));

    [Fact]
    public void Resizing_leaves_the_opposite_corner_alone()
    {
        var start = new TileRect(100, 100, 400, 300);
        var least = new TileSize(200, 150);
        Assert.Equal(new TileRect(100, 100, 450, 280), GrabMath.Resize(start, (false, false), 50, -20, least));
        Assert.Equal(new TileRect(150, 80, 350, 320), GrabMath.Resize(start, (true, true), 50, -20, least));
        Assert.Equal(new TileRect(300, 250, 200, 150), GrabMath.Resize(start, (true, true), 900, 900, least));   // no smaller, and it doesn't wander off
        Assert.Equal(new TileRect(100, 100, 1, 1), GrabMath.Resize(start, (false, false), -900, -900, default));
    }

    [Fact]
    public void Tools_that_need_the_window_in_front_wait_for_it_in_a_chain()
    {
        Assert.True(ShortcutRules.ActsOnWindow("tool-ontop"));
        Assert.True(ShortcutRules.ActsOnWindow("tool-paste-plain"));
        Assert.False(ShortcutRules.ActsOnWindow("tool-color"));
    }
}

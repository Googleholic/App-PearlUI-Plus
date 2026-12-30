using PearUI.Actions;
using Xunit;

namespace PearUI.Tests;

public class FocusRunTests
{
    private static readonly DateTime Nine = new(2024, 5, 1, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void After_work_comes_a_break_and_then_nothing()
    {
        var run = FocusRun.Work(Nine, 25);
        Assert.Equal(run, run.At(Nine.AddMinutes(24.9), 25, 5, false));
        var pause = run.At(Nine.AddMinutes(25), 25, 5, false);
        Assert.Equal(new FocusRun(FocusPhase.Break, Nine.AddMinutes(30)), pause);
        Assert.False(pause.At(Nine.AddMinutes(30), 25, 5, false).Running);
        Assert.Equal(new FocusRun(FocusPhase.Work, Nine.AddMinutes(55)), pause.At(Nine.AddMinutes(30), 25, 5, true));
    }

    [Fact]
    public void The_break_began_when_the_work_ended_not_when_the_PC_woke_up() =>
        Assert.Equal(Nine.AddMinutes(30), FocusRun.Work(Nine, 25).At(Nine.AddMinutes(28), 25, 5, false).EndUtc);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_part_that_was_slept_through_ends_it(bool again) => Assert.False(FocusRun.Work(Nine, 25).At(Nine.AddHours(9), 25, 5, again).Running);

    [Fact]
    public void Skipping_goes_on_from_now()
    {
        var pause = FocusRun.Work(Nine, 25).Following(Nine.AddMinutes(3), 25, 5, true);
        Assert.Equal(new FocusRun(FocusPhase.Break, Nine.AddMinutes(8)), pause);
        Assert.Equal(new FocusRun(FocusPhase.Work, Nine.AddMinutes(30)), pause.Following(Nine.AddMinutes(5), 25, 5, true));
    }

    [Fact]
    public void It_goes_on_after_a_restart()
    {
        var run = FocusRun.Work(Nine, 25);
        Assert.Equal(run, FocusRun.Restore("Work", run.EndUtc, Nine.AddMinutes(10)));
        Assert.Equal(run, FocusRun.Restore("Work", run.EndUtc.ToLocalTime(), Nine));
        Assert.False(FocusRun.Restore("", run.EndUtc, Nine).Running);
        Assert.False(FocusRun.Restore("None", run.EndUtc, Nine).Running);
        Assert.False(FocusRun.Restore("7", run.EndUtc, Nine).Running);
        Assert.False(FocusRun.Restore("Work", null, Nine).Running);
        Assert.False(FocusRun.Restore("Work", Nine.AddDays(3), Nine).Running);
    }

    [Fact]
    public void Minutes_are_rounded_up_and_the_next_look_is_when_they_change()
    {
        var run = FocusRun.Work(Nine, 25);
        Assert.Equal(25, run.MinutesLeft(Nine));
        Assert.Equal(TimeSpan.FromMinutes(1), run.UntilNextMinute(Nine));
        Assert.Equal(25, run.MinutesLeft(Nine.AddSeconds(20)));
        Assert.Equal(TimeSpan.FromSeconds(40), run.UntilNextMinute(Nine.AddSeconds(20)));
        Assert.Equal(1, run.MinutesLeft(Nine.AddMinutes(24.5)));
        Assert.Equal(0, run.MinutesLeft(Nine.AddMinutes(26)));
        Assert.Equal(TimeSpan.Zero, run.UntilNextMinute(Nine.AddMinutes(26)));
    }

    [Theory]
    [InlineData("focus", true, null, null)]
    [InlineData("focus timer", true, null, null)]
    [InlineData("Focus 50", true, 50, null)]
    [InlineData("focus 50 10", true, 50, 10)]
    [InlineData("focus 50/10", true, 50, 10)]
    [InlineData("pomodoro 1h", true, 60, null)]
    [InlineData("focus 99h", true, 240, null)]
    [InlineData("focus assist", false, null, null)]
    [InlineData("focus 50 tea", false, 50, null)]
    [InlineData("focused", false, null, null)]
    public void Reads_what_was_typed(string typed, bool ours, int? work, int? pause)
    {
        Assert.Equal(ours, FocusRun.Read(typed, out var w, out var p));
        if (ours) Assert.Equal((work, pause), (w, p));
    }
}

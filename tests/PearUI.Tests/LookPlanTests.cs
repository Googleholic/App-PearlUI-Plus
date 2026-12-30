using PearUI.Themes;
using Xunit;

namespace PearUI.Tests;

public class LookPlanTests
{
    private static DateTime Utc(int y, int m, int d, int h = 0, int min = 0) => new(y, m, d, h, min, 0, DateTimeKind.Utc);

    private static readonly TimeZoneInfo Berlin = TimeZoneInfo.FindSystemTimeZoneById("W. Europe Standard Time");

    // Almanac values, to the minute.
    [Theory]
    [InlineData(51.5074, -0.1278, "2024-06-20", "2024-06-20 03:43", "2024-06-20 20:21")]   // London
    [InlineData(51.5074, -0.1278, "2024-12-21", "2024-12-21 08:03", "2024-12-21 15:53")]
    [InlineData(40.7128, -74.0060, "2024-03-20", "2024-03-20 10:59", "2024-03-20 23:08")]  // New York
    [InlineData(-33.9249, 18.4241, "2024-12-21", "2024-12-21 03:31", "2024-12-21 17:57")]  // Cape Town
    [InlineData(35.6762, 139.6503, "2024-06-21", "2024-06-20 19:25", "2024-06-21 10:00")]  // Tokyo: the UTC day before
    public void The_sun_rises_and_sets_when_the_almanac_says(double lat, double lon, string day, string rise, string set)
    {
        var sun = SunTimes.On(DateTime.Parse(day), lat, lon);
        Assert.NotNull(sun);
        Assert.InRange((sun.Value.Rise - DateTime.Parse(rise)).TotalMinutes, -3, 3);
        Assert.InRange((sun.Value.Set - DateTime.Parse(set)).TotalMinutes, -3, 3);
        Assert.Equal(DateTimeKind.Utc, sun.Value.Rise.Kind);
    }

    [Fact]
    public void In_the_far_north_the_sun_can_stay_up_or_down()
    {
        Assert.Null(SunTimes.On(new DateTime(2024, 6, 21), 69.65, 18.96));
        Assert.Null(SunTimes.On(new DateTime(2024, 12, 21), 69.65, 18.96));
        Assert.NotNull(SunTimes.On(new DateTime(2024, 3, 21), 69.65, 18.96));
        Assert.Null(SunTimes.On(new DateTime(2024, 3, 21), double.NaN, 0));
        Assert.Null(SunTimes.On(new DateTime(2024, 3, 21), 91, 0));
    }

    [Fact]
    public void All_through_the_polar_night_it_is_dark_and_all_through_the_polar_day_light()
    {
        var plan = LookPlan.WithSun(69.65, 18.96);
        Assert.True(plan.Last(Utc(2024, 12, 25, 12)).Value.Dark);
        Assert.False(plan.Last(Utc(2024, 6, 25, 0)).Value.Dark);
        Assert.False(plan.Last(Utc(2024, 7, 20, 0)).Value.Dark);
        Assert.True(plan.Next(Utc(2024, 6, 25, 0)).Value.At > Utc(2024, 7, 20));
        var south = LookPlan.WithSun(-77.85, 166.67);
        Assert.False(south.Last(Utc(2024, 12, 25, 12)).Value.Dark);
        Assert.True(south.Last(Utc(2024, 6, 25, 12)).Value.Dark);
        var next = plan.Next(Utc(2024, 12, 25, 12)).Value;
        Assert.False(next.Dark);
        Assert.Equal(1, next.At.Month);
    }

    [Fact]
    public void At_set_times_it_changes_twice_a_day()
    {
        var plan = LookPlan.AtTimes(TimeSpan.FromHours(7), TimeSpan.FromHours(19), TimeZoneInfo.Utc);
        Assert.Equal(new LookChange(Utc(2024, 5, 1, 7), false), plan.Last(Utc(2024, 5, 1, 12)));
        Assert.Equal(new LookChange(Utc(2024, 5, 1, 19), true), plan.Next(Utc(2024, 5, 1, 12)));
        Assert.Equal(new LookChange(Utc(2024, 4, 30, 19), true), plan.Last(Utc(2024, 5, 1, 3)));
        Assert.Equal(new LookChange(Utc(2024, 5, 2, 7), false), plan.Next(Utc(2024, 5, 1, 19)));   // on the dot: that one has happened
        Assert.Equal(new LookChange(Utc(2024, 5, 1, 19), true), plan.Last(Utc(2024, 5, 1, 19)));
    }

    [Fact]
    public void Light_may_begin_after_dark_for_someone_who_works_at_night()
    {
        var plan = LookPlan.AtTimes(TimeSpan.FromHours(20), TimeSpan.FromHours(6), TimeZoneInfo.Utc);
        Assert.False(plan.Last(Utc(2024, 5, 1, 23)).Value.Dark);
        Assert.True(plan.Last(Utc(2024, 5, 1, 12)).Value.Dark);
    }

    [Fact]
    public void The_same_time_twice_is_no_schedule() => Assert.Null(LookPlan.AtTimes(TimeSpan.FromHours(7), TimeSpan.FromHours(7), TimeZoneInfo.Utc));

    [Fact]
    public void The_time_on_the_wall_counts_across_daylight_saving()
    {
        var plan = LookPlan.AtTimes(TimeSpan.FromHours(7), TimeSpan.FromHours(19), Berlin);
        // The clocks go forward on 31 March 2024, and back on 27 October 2024.
        Assert.Equal(Utc(2024, 3, 30, 18), plan.Last(Utc(2024, 3, 31, 0)).Value.At);
        Assert.Equal(Utc(2024, 3, 31, 5), plan.Next(Utc(2024, 3, 31, 0)).Value.At);
        Assert.Equal(Utc(2024, 10, 26, 17), plan.Last(Utc(2024, 10, 27, 0)).Value.At);
        Assert.Equal(Utc(2024, 10, 27, 6), plan.Next(Utc(2024, 10, 27, 0)).Value.At);
    }

    [Fact]
    public void A_time_that_is_skipped_or_comes_twice_still_happens_once()
    {
        // 02:30 does not exist on 31 March: the change comes at 03:00, which is 01:00 UTC. On 27 October it comes twice: the first one, 00:30 UTC.
        Assert.Equal(Utc(2024, 3, 31, 1), LookPlan.ToUtc(new DateTime(2024, 3, 31, 2, 30, 0), Berlin));
        Assert.Equal(Utc(2024, 10, 27, 0, 30), LookPlan.ToUtc(new DateTime(2024, 10, 27, 2, 30, 0), Berlin));
    }

    [Fact]
    public void A_new_schedule_applies_at_once_and_then_leaves_the_user_alone()
    {
        var plan = LookPlan.AtTimes(TimeSpan.FromHours(7), TimeSpan.FromHours(19), TimeZoneInfo.Utc);
        var (dark, applied) = LookSteps.Now(plan, Utc(2024, 5, 1, 20), null);
        Assert.True(dark);
        Assert.Equal(Utc(2024, 5, 1, 19), applied);
        // Whatever was chosen since, waking up or starting again before the next change does nothing.
        Assert.Equal((null, applied), LookSteps.Now(plan, Utc(2024, 5, 1, 23), applied));
        // The PC slept past the next change: it is made up for.
        Assert.Equal((false, Utc(2024, 5, 2, 7)), LookSteps.Now(plan, Utc(2024, 5, 2, 9), applied));
    }

    [Fact]
    public void A_clock_that_was_wrong_does_not_stop_the_schedule()
    {
        var plan = LookPlan.AtTimes(TimeSpan.FromHours(7), TimeSpan.FromHours(19), TimeZoneInfo.Utc);
        var (dark, applied) = LookSteps.Now(plan, Utc(2024, 5, 1, 12), Utc(2030, 1, 1, 7));
        Assert.Null(dark);
        Assert.True(LookSteps.Now(plan, Utc(2024, 5, 1, 19, 1), applied).Dark);
        Assert.Equal((null, applied), LookSteps.Now(null, Utc(2024, 5, 1), applied));
    }
}

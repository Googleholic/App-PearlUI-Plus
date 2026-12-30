namespace PearUI.Themes;

/// <summary>A moment (UTC) at which it turns light or dark.</summary>
internal readonly record struct LookChange(DateTime At, bool Dark);

/// <summary>When it is light and when dark: at two times of day, or with the sun. Plain C# so the tests can link it.</summary>
internal sealed class LookPlan
{
    private const int HalfYear = 190;   // days: as long as the sun can stay up, or down

    private readonly Func<DateTime, IEnumerable<LookChange>> _on;
    private LookPlan(Func<DateTime, IEnumerable<LookChange>> on) => _on = on;

    /// <summary>Null when both times are the same: there is nothing to change then.</summary>
    public static LookPlan AtTimes(TimeSpan light, TimeSpan dark, TimeZoneInfo zone) =>
        light == dark ? null : new(day => new[] { new LookChange(ToUtc(day + light, zone), false), new LookChange(ToUtc(day + dark, zone), true) });

    public static LookPlan WithSun(double latitude, double longitude) => new(day =>
    {
        if (SunTimes.On(day, latitude, longitude) is { } sun) return new[] { new LookChange(sun.Rise, false), new LookChange(sun.Set, true) };
        // The first day of a polar summer: the sun set for the last time just after midnight, and no sunrise follows that would make it light.
        return SunTimes.StaysUp(day, latitude, longitude) is { } up && SunTimes.On(day.AddDays(-1), latitude, longitude) != null ? new[] { new LookChange(up, false) } : Array.Empty<LookChange>();
    });

    /// <summary>The change that made it as it should be now. In a polar winter that is the last sunset, weeks ago.</summary>
    public LookChange? Last(DateTime utc) => Nearest(utc, -1, c => c.At <= utc, (a, b) => a.At > b.At);

    /// <summary>The next one after this moment.</summary>
    public LookChange? Next(DateTime utc) => Nearest(utc, 1, c => c.At > utc, (a, b) => a.At < b.At);

    private LookChange? Nearest(DateTime utc, int way, Func<LookChange, bool> fits, Func<LookChange, LookChange, bool> nearer)
    {
        LookChange? best = null;
        int more = 3;   // a day's changes can lie on the UTC day before or after it, so the first one found need not be the nearest
        for (int i = -2; i <= HalfYear && more > 0; i++)
        {
            foreach (var c in _on(utc.Date.AddDays(i * way)))
                if (fits(c) && (best is not { } b || nearer(c, b))) best = c;
            if (best != null) more--;
        }
        return best;
    }

    /// <summary>
    /// A time on the wall as UTC. One that is skipped when the clocks go forward counts from the moment they do; one that comes twice when
    /// they go back counts the first time.
    /// </summary>
    internal static DateTime ToUtc(DateTime local, TimeZoneInfo zone)
    {
        local = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        while (zone.IsInvalidTime(local)) local = local.AddMinutes(1);
        return zone.IsAmbiguousTime(local)
            ? DateTime.SpecifyKind(local - zone.GetAmbiguousTimeOffsets(local).Max(), DateTimeKind.Utc)
            : TimeZoneInfo.ConvertTimeToUtc(local, zone);
    }
}

/// <summary>What to do about it now.</summary>
internal static class LookSteps
{
    /// <param name="applied">The change (UTC) that was carried out last; null when the schedule is new or was changed.</param>
    /// <returns>Whether to change to light or dark now (null: leave it as it is, so what the user chose since stays until the next change), and what to remember.</returns>
    public static (bool? Dark, DateTime? Applied) Now(LookPlan plan, DateTime utc, DateTime? applied)
    {
        if (plan?.Last(utc) is not { } last) return (null, applied);
        if (applied is not { } before || last.At > before) return (last.Dark, last.At);
        return (null, last.At);   // earlier than remembered: the clock was wrong and has been put back
    }
}

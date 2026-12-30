using System.Globalization;

namespace PearUI.MenuBar.ClaudeUsage;

/// <summary>What the bar and the card show at one moment. The paces are where even use would be by now (0-1).</summary>
public sealed record UsageView(
    double? Weekly, bool WeeklyEstimated, DateTimeOffset? WeeklyResets, double? WeeklyPace, IReadOnlyList<ModelUsage> Models,
    double? Session, DateTimeOffset? SessionResets, double? SessionPace,
    DateTimeOffset? SyncedAt);

/// <summary>
/// The last reading, and what the readings add up to. Between readings the weekly number can be carried on from the tokens used on this PC,
/// at the rate two earlier readings showed. Saved as JSON; holds numbers only. Plain C# so the tests can link it.
/// </summary>
public sealed class UsageLedger
{
    public static readonly TimeSpan Week = TimeSpan.FromDays(7), SessionLength = TimeSpan.FromHours(5);
    private const double RateStep = 2;   // readings are whole percents: a smaller step says too little about the rate

    /// <summary>A hash, only to notice that another account signed in.</summary>
    public string Account { get; set; }
    public DateTimeOffset? LastAt { get; set; }
    public UsageWindow Weekly { get; set; }
    public UsageWindow Session { get; set; }
    public List<ModelUsage> Models { get; set; } = new();

    public double? AnchorPercent { get; set; }
    public DateTimeOffset? AnchorAt { get; set; }
    /// <summary>Weekly percent per unit of <see cref="LocalMeter"/> cost.</summary>
    public double? Rate { get; set; }

    public DateTimeOffset? AttemptAt { get; set; }
    public DateTimeOffset? RetryAt { get; set; }

    public void Add(UsageReading reading, string account, Func<DateTimeOffset, double> costSince = null)
    {
        if (Account != account)
        {
            Account = account;
            (LastAt, Weekly, Session, AnchorPercent, AnchorAt, Rate) = (null, null, null, null, null, null);
        }

        if (reading.Weekly is { } week)
        {
            bool same = Weekly != null && LastAt != null && SameWindow(Weekly.ResetsAt, week.ResetsAt) && week.Percent >= Weekly.Percent - 0.5;
            Learn(week.Percent, reading.At, same, costSince);
        }

        (LastAt, Weekly, Session, Models) = (reading.At, reading.Weekly, reading.Session, reading.Models?.ToList() ?? new());
    }

    public UsageView View(DateTimeOffset now, Func<DateTimeOffset, double> costSince = null)
    {
        double Extra(DateTimeOffset since) => Rate is double rate && costSince != null ? rate * costSince(since) : 0;

        double? weekly = null, weeklyPace = null;
        bool estimated = false, rolled = false;
        var resets = Weekly?.ResetsAt;
        if (Weekly != null && LastAt is { } last)
        {
            while (resets <= now) { resets += Week; rolled = true; }
            double extra = Extra(rolled ? resets.Value - Week : last);
            weekly = Math.Min(100, (rolled ? 0 : Weekly.Percent) + extra);
            estimated = rolled || extra >= 0.5;
            weeklyPace = Pace(now, resets, Week);
        }

        // A session that has run out says nothing about the next one.
        var session = Session != null && !(Session.ResetsAt <= now) ? Session : null;
        return new(weekly, estimated, resets, weeklyPace, rolled ? Array.Empty<ModelUsage>() : Models,
            session?.Percent, session?.ResetsAt, session == null ? null : Pace(now, session.ResetsAt, SessionLength), LastAt);
    }

    /// <summary>When something shown changes without a new reading: a limit starts again. A week from now when none is known.</summary>
    public DateTimeOffset NextTurn(DateTimeOffset now)
    {
        var next = now + Week;
        var week = View(now).WeeklyResets;
        if (week > now && week < next) next = week.Value;
        if (Session?.ResetsAt is { } s && s > now && s < next) next = s;
        return next;
    }

    /// <summary>How far through the window it is, 0-1.</summary>
    public static double? Pace(DateTimeOffset now, DateTimeOffset? resets, TimeSpan length) =>
        resets is { } r ? Math.Clamp(1 - (r - now) / length, 0, 1) : null;

    private void Learn(double percent, DateTimeOffset at, bool same, Func<DateTimeOffset, double> costSince)
    {
        if (same && AnchorPercent is double p && AnchorAt is { } since)
        {
            if (percent - p < RateStep) return;
            double cost = costSince?.Invoke(since) ?? 0;
            if (cost > 0)
            {
                double seen = (percent - p) / cost;
                Rate = Rate is double before ? (before + seen) / 2 : seen;
            }
        }
        (AnchorPercent, AnchorAt) = (percent, at);
    }

    private static bool SameWindow(DateTimeOffset? a, DateTimeOffset? b) =>
        a == null || b == null ? a == b : (a.Value - b.Value).Duration() < TimeSpan.FromHours(12);   // the time given can differ by a moment
}

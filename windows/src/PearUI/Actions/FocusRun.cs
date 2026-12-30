namespace PearUI.Actions;

internal enum FocusPhase { None, Work, Break }

/// <summary>Where the focus timer is: at work or in a break, until when. It knows the time it ends and not what is left, so it goes on right after sleep or a restart. Plain C# so the tests can link it.</summary>
internal readonly record struct FocusRun(FocusPhase Phase, DateTime EndUtc)
{
    public const int Longest = 240;   // minutes

    public bool Running => Phase != FocusPhase.None;

    public static int Minutes(int wanted) => Math.Clamp(wanted, 1, Longest);

    public static FocusRun Work(DateTime utc, int minutes) => new(FocusPhase.Work, utc.AddMinutes(Minutes(minutes)));

    /// <summary>
    /// Where it is at this moment. A part begins when the one before it ended, not when somebody looked. One that was missed altogether (the PC
    /// was off, or asleep) ends the timer: nobody was there for it.
    /// </summary>
    public FocusRun At(DateTime utc, int work, int pause, bool again)
    {
        if (!Running || utc < EndUtc) return this;
        var next = Following(EndUtc, work, pause, again);
        return next.Running && utc < next.EndUtc ? next : default;
    }

    /// <summary>The part that comes after this one, from <paramref name="utc"/>: used at its end, and when it is skipped.</summary>
    public FocusRun Following(DateTime utc, int work, int pause, bool again) => Phase switch
    {
        FocusPhase.Work => new(FocusPhase.Break, utc.AddMinutes(Minutes(pause))),
        FocusPhase.Break when again => Work(utc, work),
        _ => default,
    };

    /// <summary>What was saved. An end further away than the longest part means the clock was changed or the file was: then it is over.</summary>
    public static FocusRun Restore(string phase, DateTime? end, DateTime utc) =>
        Enum.TryParse(phase, out FocusPhase p) && p is FocusPhase.Work or FocusPhase.Break && end is { } at && at.ToUniversalTime() - utc <= TimeSpan.FromMinutes(Longest + 1)
            ? new(p, at.ToUniversalTime()) : default;

    /// <summary>Whole minutes to go, rounded up.</summary>
    public int MinutesLeft(DateTime utc) => (int)Math.Ceiling(Math.Max(0, (EndUtc - utc).TotalMinutes) - 1e-6);

    /// <summary>How long until the number of minutes to go changes, or this part ends.</summary>
    public TimeSpan UntilNextMinute(DateTime utc)
    {
        var left = EndUtc - utc;
        if (left <= TimeSpan.Zero) return TimeSpan.Zero;
        var part = TimeSpan.FromTicks(left.Ticks % TimeSpan.TicksPerMinute);
        return part > TimeSpan.Zero ? part : TimeSpan.FromMinutes(1);
    }

    /// <summary>"focus", "focus 50", "focus 50 10", "focus 1h": the minutes typed, null for each that was not. False when it is about something else.</summary>
    public static bool Read(string query, out int? work, out int? pause)
    {
        work = pause = null;
        string rest = ActionQuery.After(query, "focus timer") ?? ActionQuery.After(query, "focus") ?? ActionQuery.After(query, "pomodoro");
        if (rest == null) return false;
        if (rest.Length == 0) return true;
        if (!ActionQuery.Duration(rest.Replace('/', ' '), out var first, out string more)) return false;
        work = Minutes((int)Math.Round(first.TotalMinutes));
        if (more.Length == 0) return true;
        if (!ActionQuery.Duration(more, out var second, out more) || more.Length > 0) return false;
        pause = Minutes((int)Math.Round(second.TotalMinutes));
        return true;
    }
}

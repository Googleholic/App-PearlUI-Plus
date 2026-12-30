namespace PearUI.Tools;

/// <summary>Whether the PC is kept awake, and until when. Times are milliseconds of a clock that also runs while the PC sleeps.</summary>
/// <param name="Until">Null: until it is switched off.</param>
internal readonly record struct AwakePlan(bool On, long? Until)
{
    public static AwakePlan For(int? minutes, long now) => new(true, minutes is { } m ? now + m * 60_000L : null);

    /// <summary>On in any way: off. Off: on until switched off.</summary>
    public AwakePlan Toggled(long now) => On && !Over(now) ? default : For(null, now);

    public bool Over(long now) => On && Until is { } end && now >= end;

    /// <summary>How long nothing has to be done, in milliseconds; -1 = until something changes.</summary>
    public int Wait(long now) => On && Until is { } end ? (int)Math.Clamp(end - now, 0, int.MaxValue) : -1;
}

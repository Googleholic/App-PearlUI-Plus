namespace PearUI.Native;

/// <summary>The mouse wheel as a volume control. Plain C# so the tests can link it.</summary>
internal static class VolumeWheel
{
    private const double Notch = 120, PerNotch = 5;

    /// <summary>Whole percents to go up or down. What is left of a touchpad's small steps is kept in <paramref name="rest"/> for the next one.</summary>
    public static int Percents(int delta, ref double rest)
    {
        double by = delta / Notch * PerNotch;
        if (Math.Sign(by) != Math.Sign(rest)) rest = 0;   // turned round
        int whole = (int)Math.Truncate(Math.Round(rest + by, 6));
        rest = rest + by - whole;
        return whole;
    }

    /// <summary>The new level, 0 to 100, from what Windows says it is now (0 to 1).</summary>
    public static int Next(float now, int percents) => Math.Clamp((int)Math.Round(now * 100) + percents, 0, 100);

    /// <summary>Whether a row of the volume mixer belongs to a running app: the same program file, or the same name where one of the files is not known.</summary>
    public static bool Same(string appExe, string appName, string mixerExe, string mixerName) =>
        !string.IsNullOrEmpty(appExe) && !string.IsNullOrEmpty(mixerExe)
            ? string.Equals(appExe, mixerExe, StringComparison.OrdinalIgnoreCase)
            : !string.IsNullOrEmpty(appName) && string.Equals(appName, mixerName, StringComparison.CurrentCultureIgnoreCase);
}

namespace PearUI.Themes;

/// <summary>When the sun rises and sets, worked out on this PC with the usual almanac formulas (good to a minute or two). Plain C# so the tests can link it.</summary>
internal static class SunTimes
{
    /// <summary>The centre of the sun is this far from straight up when its edge touches the horizon, with the bending of the light in the air.</summary>
    private const double AtHorizon = 90.833;

    /// <summary>For one calendar day at that place, in UTC. Null while the sun stays up, or stays down, all day.</summary>
    public static (DateTime Rise, DateTime Set)? On(DateTime day, double latitude, double longitude)
    {
        if (!double.IsFinite(latitude) || !double.IsFinite(longitude) || Math.Abs(latitude) > 90 || Math.Abs(longitude) > 180) return null;
        var start = DateTime.SpecifyKind(day.Date, DateTimeKind.Utc);
        if (Minutes(start, latitude, longitude, rise: true) is not { } rise || Minutes(start, latitude, longitude, rise: false) is not { } set) return null;
        return (start.AddMinutes(rise), start.AddMinutes(set));
    }

    /// <summary>When, in UTC, a day on which the sun never sets has fully begun there. Null on every other day.</summary>
    public static DateTime? StaysUp(DateTime day, double latitude, double longitude)
    {
        if (On(day, latitude, longitude) != null || !double.IsFinite(latitude) || !double.IsFinite(longitude)) return null;
        var noon = DateTime.SpecifyKind(day.Date, DateTimeKind.Utc).AddMinutes(720 - 4 * longitude);
        return latitude * Sun(noon).Declination > 0 ? noon.AddHours(-6) : null;
    }

    /// <summary>The cosine of how far the sun turns between noon and the horizon; past 1 it stays below it, past -1 above.</summary>
    private static double Horizon(double latitude, double declination)
    {
        double lat = Rad(Math.Clamp(latitude, -89.99, 89.99));
        return Math.Cos(Rad(AtHorizon)) / (Math.Cos(lat) * Math.Cos(declination)) - Math.Tan(lat) * Math.Tan(declination);
    }

    /// <summary>Minutes from the start of the UTC day; outside 0 to 1440 where that day is well before or after UTC's.</summary>
    private static double? Minutes(DateTime start, double latitude, double longitude, bool rise)
    {
        double at = 720 - 4 * longitude;   // noon there; then again with where the sun is at the time that gave
        for (int pass = 0; pass < 3; pass++)
        {
            var (equation, declination) = Sun(start.AddMinutes(at));
            double cos = Horizon(latitude, declination);
            if (cos is > 1 or < -1) return null;
            double angle = Deg(Math.Acos(cos));
            at = 720 - 4 * (longitude + (rise ? angle : -angle)) - equation;
        }
        return at;
    }

    /// <summary>How many minutes a sundial is ahead of the clock, and how far north of the equator the sun stands (radians).</summary>
    private static (double Equation, double Declination) Sun(DateTime utc)
    {
        double t = (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays / 36525;   // centuries
        double mean = Rad((280.46646 + t * (36000.76983 + t * 0.0003032)) % 360), anomaly = Rad(357.52911 + t * (35999.05029 - 0.0001537 * t));
        double eccentricity = 0.016708634 - t * (0.000042037 + 0.0000001267 * t);
        double centre = Math.Sin(anomaly) * (1.914602 - t * (0.004817 + 0.000014 * t)) + Math.Sin(2 * anomaly) * (0.019993 - 0.000101 * t) + Math.Sin(3 * anomaly) * 0.000289;
        double node = Rad(125.04 - 1934.136 * t);
        double longitude = Rad(Deg(mean) + centre - 0.00569 - 0.00478 * Math.Sin(node));
        double tilt = Rad(23 + (26 + (21.448 - t * (46.815 + t * (0.00059 - t * 0.001813))) / 60) / 60 + 0.00256 * Math.Cos(node));
        double y = Math.Pow(Math.Tan(tilt / 2), 2);
        double equation = 4 * Deg(y * Math.Sin(2 * mean) - 2 * eccentricity * Math.Sin(anomaly) + 4 * eccentricity * y * Math.Sin(anomaly) * Math.Cos(2 * mean)
            - 0.5 * y * y * Math.Sin(4 * mean) - 1.25 * eccentricity * eccentricity * Math.Sin(2 * anomaly));
        return (equation, Math.Asin(Math.Sin(tilt) * Math.Sin(longitude)));
    }

    private static double Rad(double degrees) => degrees * Math.PI / 180;
    private static double Deg(double radians) => radians * 180 / Math.PI;
}

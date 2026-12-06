using System.Globalization;

namespace TransitPulse.Time;

/// <summary>
/// Melbourne time helpers. GTFS times are "time since noon minus 12 hours" on the service date,
/// can exceed 24:00:00 for trips after midnight, and stay correct on daylight-saving change days.
/// </summary>
public static class Melbourne
{
    public static TimeZoneInfo Zone { get; } = TimeZoneInfo.FindSystemTimeZoneById("Australia/Melbourne");

    public static DateOnly Today(DateTimeOffset now) =>
        DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now, Zone).DateTime);

    public static DateTimeOffset LocalNow(DateTimeOffset now) => TimeZoneInfo.ConvertTime(now, Zone);

    public static TimeSpan ParseGtfsTime(string hhmmss)
    {
        var parts = hhmmss.Trim().Split(':');
        if (parts.Length != 3)
            throw new FormatException($"Not a GTFS time: '{hhmmss}'");
        int Part(int i) => int.Parse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture);
        return new TimeSpan(Part(0), Part(1), Part(2));
    }

    public static string FormatGtfsTime(TimeSpan time) =>
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";

    public static DateTimeOffset ToInstant(DateOnly serviceDate, TimeSpan gtfsTime)
    {
        var noonLocal = serviceDate.ToDateTime(new TimeOnly(12, 0));
        var noon = new DateTimeOffset(noonLocal, Zone.GetUtcOffset(noonLocal));
        return noon.AddHours(-12).Add(gtfsTime).ToUniversalTime();
    }

    public static DateOnly ParseGtfsDate(string yyyymmdd) =>
        DateOnly.ParseExact(yyyymmdd.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture);
}

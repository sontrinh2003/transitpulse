namespace TransitPulse.Domain;

public static class OnTime
{
    /// <summary>Victoria's metro punctuality standard: no more than 4 min 59 s late. Early counts as on time.</summary>
    public const int MaxOnTimeDelaySeconds = 299;

    public static bool IsOnTime(int delaySeconds) => delaySeconds <= MaxOnTimeDelaySeconds;

    public static double? Percent(int onTime, int total) =>
        total == 0 ? null : Math.Round(onTime * 100.0 / total, 1, MidpointRounding.AwayFromZero);
}

using TransitPulse.Time;

namespace TransitPulse.Tests;

public class MelbourneTimeTests
{
    [Fact]
    public void ParseGtfsTime_AcceptsHoursPast24() =>
        Melbourne.ParseGtfsTime("25:10:00").ShouldBe(new TimeSpan(1, 1, 10, 0));

    [Fact]
    public void Today_UsesMelbourneDate() =>
        Melbourne.Today(DateTimeOffset.Parse("2026-12-06T13:30:00Z")).ShouldBe(new DateOnly(2026, 12, 7));

    [Fact]
    public void ToInstant_CountsFromNoonMinus12h_OnDstStartDay() =>
        Melbourne.ToInstant(new DateOnly(2026, 10, 4), TimeSpan.FromHours(10))
            .ShouldBe(DateTimeOffset.Parse("2026-10-03T23:00:00Z"));

    [Fact]
    public void ToInstant_AfterMidnightBelongsToServiceDate() =>
        Melbourne.ToInstant(new DateOnly(2026, 12, 6), Melbourne.ParseGtfsTime("25:10:00"))
            .ShouldBe(DateTimeOffset.Parse("2026-12-06T14:10:00Z"));
}

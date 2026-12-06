using TransitPulse.Domain;

namespace TransitPulse.Tests;

public class DomainTests
{
    [Theory]
    [InlineData(299, true)]
    [InlineData(300, false)]
    [InlineData(-60, true)]
    public void IsOnTime_UsesFourMinutesFiftyNineSeconds(int delay, bool expected) =>
        OnTime.IsOnTime(delay).ShouldBe(expected);

    [Fact]
    public void Percent_RoundsToOneDecimal()
    {
        OnTime.Percent(41, 50).ShouldBe(82.0);
        OnTime.Percent(2, 3).ShouldBe(66.7);
    }

    [Fact]
    public void Percent_NoArrivals_IsNull() => OnTime.Percent(0, 0).ShouldBeNull();

    [Theory]
    [InlineData(true, 20.0, SectionState.BusReplacement)]
    [InlineData(true, null, SectionState.BusReplacement)]
    [InlineData(false, 3.0, SectionState.Delayed)]
    [InlineData(false, 2.9, SectionState.Normal)]
    [InlineData(false, null, SectionState.Normal)]
    public void Classify_BusBeatsDelayBeatsNormal(bool bus, double? delay, SectionState expected) =>
        Sections.Classify(bus, delay, delayedThresholdMinutes: 3).ShouldBe(expected);

    [Fact]
    public void LineStatusOf_WorstSectionWins()
    {
        Sections.LineStatusOf([SectionState.Normal, SectionState.Delayed, SectionState.BusReplacement]).ShouldBe(LineStatus.Disrupted);
        Sections.LineStatusOf([SectionState.Normal, SectionState.Delayed]).ShouldBe(LineStatus.Delayed);
        Sections.LineStatusOf([SectionState.Normal]).ShouldBe(LineStatus.Normal);
        Sections.LineStatusOf([]).ShouldBe(LineStatus.Normal);
    }

    [Fact]
    public void DistanceMetres_FlindersToSouthernCross()
    {
        var d = Geo.DistanceMetres(-37.8183, 144.9671, -37.8184, 144.9525);
        d.ShouldBeInRange(1250, 1330);
    }

    [Theory]
    [InlineData("Flinders Street Railway Station", "Flinders Street")]
    [InlineData("Prahran Station", "Prahran")]
    [InlineData("Richmond", "Richmond")]
    public void StationDisplayName_StripsSuffix(string gtfs, string expected) =>
        Names.StationDisplayName(gtfs).ShouldBe(expected);
}

namespace TransitPulse.Domain;

public enum SectionState { Normal, Delayed, BusReplacement }

public enum LineStatus { Normal, Delayed, Disrupted }

public static class Sections
{
    /// <summary>Bus replacement beats delay, delay beats normal. No live data counts as normal.</summary>
    public static SectionState Classify(bool busReplaced, double? avgDelayMinutes, int delayedThresholdMinutes)
    {
        if (busReplaced) return SectionState.BusReplacement;
        if (avgDelayMinutes is { } delay && delay >= delayedThresholdMinutes) return SectionState.Delayed;
        return SectionState.Normal;
    }

    public static LineStatus LineStatusOf(IEnumerable<SectionState> states)
    {
        var status = LineStatus.Normal;
        foreach (var state in states)
        {
            if (state == SectionState.BusReplacement) return LineStatus.Disrupted;
            if (state == SectionState.Delayed) status = LineStatus.Delayed;
        }
        return status;
    }
}

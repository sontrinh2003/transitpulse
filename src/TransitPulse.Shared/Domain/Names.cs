namespace TransitPulse.Domain;

public static class Names
{
    private static readonly string[] Suffixes = [" Railway Station", " Station"];

    public static string StationDisplayName(string gtfsName)
    {
        var name = gtfsName.Trim();
        foreach (var suffix in Suffixes)
            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                return name[..^suffix.Length].TrimEnd();
        return name;
    }
}

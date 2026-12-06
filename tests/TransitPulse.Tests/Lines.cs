using TransitPulse.Data;

namespace TransitPulse.Tests;

/// <summary>A small slice of the real network for snapshot and alternatives tests.</summary>
public static class Lines
{
    public static StationInfo S(string id, string name, double lat, double lon) => new(id, name, lat, lon);

    public static readonly StationInfo FSS = S("FSS", "Flinders Street", -37.8183, 144.9671);
    public static readonly StationInfo RMD = S("RMD", "Richmond", -37.8240, 144.9900);
    public static readonly StationInfo SYR = S("SYR", "South Yarra", -37.8384, 144.9925);
    public static readonly StationInfo PRA = S("PRA", "Prahran", -37.8497, 144.9898);
    public static readonly StationInfo WIN = S("WIN", "Windsor", -37.8562, 144.9919);
    public static readonly StationInfo HKN = S("HKN", "Hawksburn", -37.8445, 145.0010);
    public static readonly StationInfo TOR = S("TOR", "Toorak", -37.8508, 145.0137);

    public static readonly LineInfo Sandringham = new("SHM", "Sandringham", [FSS, RMD, SYR, PRA, WIN]);
    public static readonly LineInfo Frankston = new("FKN", "Frankston", [FSS, RMD, SYR, HKN, TOR]);
}

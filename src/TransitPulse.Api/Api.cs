namespace TransitPulse.Api;

public static class Api
{
    /// <summary>Before the first Importer run or Worker poll there is nothing to show: a 503, not a crash.</summary>
    public static IResult NoData() =>
        Results.Json(new { error = "no data yet" }, statusCode: StatusCodes.Status503ServiceUnavailable);

    public static IResult NotFound(string what) => Results.NotFound(new { error = $"{what} not found" });
}

using System.Diagnostics;

namespace TransitPulse.Tests;

/// <summary>Runs the real Importer executable: exit codes are its contract with whatever runs it.</summary>
public class ImporterProcessTests(TestDb db) : IClassFixture<TestDb>
{
    private async Task<(int ExitCode, string Output)> Run(string command, string gtfsSource)
    {
        var psi = new ProcessStartInfo("dotnet", [Path.Combine(AppContext.BaseDirectory, "TransitPulse.Importer.dll"), command])
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = RepoRoot.Path,
        };
        psi.Environment["POSTGRES_CONNECTION"] = db.ConnectionString;
        psi.Environment["GTFS_SOURCE"] = gtfsSource;
        using var process = Process.Start(psi)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, await stdout + await stderr);
    }

    [Fact]
    public async Task Importer_Success_ExitsZero()
    {
        var (code, output) = await Run("all", "samples/gtfs-mini");
        output.ShouldNotContain("Unhandled exception");
        code.ShouldBe(0);
    }

    [Fact]
    public async Task Importer_BadSource_ExitsOneWithMessage()
    {
        var (code, output) = await Run("import", "nowhere");
        output.ShouldContain("GTFS source not found: nowhere");
        output.ShouldNotContain("Unhandled exception");
        code.ShouldBe(1);
    }
}

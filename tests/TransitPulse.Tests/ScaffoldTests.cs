namespace TransitPulse.Tests;

public class ScaffoldTests
{
    [Fact]
    public void Gitignore_ExcludesEnvFile()
    {
        var lines = File.ReadAllLines(Path.Combine(RepoRoot.Path, ".gitignore"));
        lines.Select(l => l.Trim()).ShouldContain(".env");
    }
}

using TransitPulse.Worker;

namespace TransitPulse.Tests.Worker;

public class BackoffTests
{
    [Fact]
    public void Backoff_DoublesToMaxAndResets()
    {
        var b = new Backoff(TimeSpan.FromSeconds(30));
        b.Next(success: false).ShouldBe(TimeSpan.FromSeconds(60));
        b.Next(success: false).ShouldBe(TimeSpan.FromSeconds(120));
        b.Next(success: false).ShouldBe(TimeSpan.FromSeconds(240));
        b.Next(success: false).ShouldBe(TimeSpan.FromMinutes(5));
        b.Next(success: false).ShouldBe(TimeSpan.FromMinutes(5));
        b.Next(success: true).ShouldBe(TimeSpan.FromSeconds(30));
    }
}

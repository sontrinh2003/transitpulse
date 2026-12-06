using Npgsql;
using TransitPulse.Data;

namespace TransitPulse.Tests.Data;

public class MigratorTests(TestDb db) : IClassFixture<TestDb>
{
    [Fact]
    public async Task Migrator_IsIdempotent()
    {
        await Migrator.ApplyAsync(db.ConnectionString);
        await using var cmd = db.DataSource.CreateCommand("select count(*) from schema_migrations where version = '0001_initial'");
        ((long)(await cmd.ExecuteScalarAsync())!).ShouldBe(1);
    }
}

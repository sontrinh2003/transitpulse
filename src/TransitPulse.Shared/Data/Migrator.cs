using System.Reflection;
using Npgsql;

namespace TransitPulse.Data;

/// <summary>Applies the embedded SQL migrations in name order, each exactly once.</summary>
public static class Migrator
{
    private const long LockKey = 7_042_027;

    public static async Task<IReadOnlyList<string>> ApplyAsync(string connectionString, CancellationToken ct = default)
    {
        await using var conn = new NpgsqlConnection(connectionString);
        await conn.OpenAsync(ct);

        // Two Importers starting at once must not apply the same migration twice.
        await Exec(conn, $"select pg_advisory_lock({LockKey})", ct);
        try
        {
            await Exec(conn, "create table if not exists schema_migrations (version text primary key, applied_at timestamptz not null default now())", ct);

            var applied = new List<string>();
            var assembly = typeof(Migrator).Assembly;
            foreach (var resource in assembly.GetManifestResourceNames()
                         .Where(n => n.Contains(".Data.Migrations.") && n.EndsWith(".sql"))
                         .Order(StringComparer.Ordinal))
            {
                var version = VersionOf(resource);
                await using (var check = new NpgsqlCommand("select 1 from schema_migrations where version = @v", conn))
                {
                    check.Parameters.AddWithValue("v", version);
                    if (await check.ExecuteScalarAsync(ct) is not null) continue;
                }

                await using var tx = await conn.BeginTransactionAsync(ct);
                await using (var cmd = new NpgsqlCommand(await Read(assembly, resource), conn, tx))
                    await cmd.ExecuteNonQueryAsync(ct);
                await using (var record = new NpgsqlCommand("insert into schema_migrations (version) values (@v)", conn, tx))
                {
                    record.Parameters.AddWithValue("v", version);
                    await record.ExecuteNonQueryAsync(ct);
                }
                await tx.CommitAsync(ct);
                applied.Add(version);
            }
            return applied;
        }
        finally
        {
            await Exec(conn, $"select pg_advisory_unlock({LockKey})", CancellationToken.None);
        }
    }

    private static string VersionOf(string resource)
    {
        var withoutExt = resource[..^".sql".Length];
        return withoutExt[(withoutExt.LastIndexOf(".Migrations.", StringComparison.Ordinal) + ".Migrations.".Length)..];
    }

    private static async Task<string> Read(Assembly assembly, string resource)
    {
        await using var stream = assembly.GetManifestResourceStream(resource)!;
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    private static async Task Exec(NpgsqlConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

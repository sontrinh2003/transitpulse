using Npgsql;

namespace TransitPulse.Data;

public static class Db
{
    public static NpgsqlDataSource Create(string connectionString) => NpgsqlDataSource.Create(connectionString);
}

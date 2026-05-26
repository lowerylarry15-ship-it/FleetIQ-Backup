using FleetIQ.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Tests;

public class MigrationRegressionTests
{
    [Fact]
    public async Task MigrateAsync_CreatesCoreTables()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"fleetiq-migration-tests-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={dbPath}";
        var factory = new TestDbContextFactory(connectionString);

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
        }

        await using var conn = new SqliteConnection(connectionString);
        await conn.OpenAsync();

        var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table';";
            await using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add(reader.GetString(0));
            }
        }

        Assert.Contains("Vehicles", tables);
        Assert.Contains("Trips", tables);
        Assert.Contains("BackupHistories", tables);
        Assert.Contains("VehicleValueSnapshots", tables);
        Assert.Contains("VehicleMarketComps", tables);

        File.Delete(dbPath);
    }
}

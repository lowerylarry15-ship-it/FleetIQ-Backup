using FleetIQ.Models;
using FleetIQ.Data;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class DatabaseBackupService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<string> GetDatabasePathAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var dataSource = db.Database.GetDbConnection().DataSource;
        return ResolveDatabasePath(dataSource);
    }

    public async Task<DatabaseBackupFile> BuildBackupAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var dataSource = db.Database.GetDbConnection().DataSource;
        var databasePath = ResolveDatabasePath(dataSource);

        var backupFileName = $"FleetIQ_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.db";
        var tempBackupPath = Path.Combine(Path.GetTempPath(), backupFileName);
        var backupDateTime = DateTime.Now;

        try
        {
            // VACUUM INTO creates a consistent SQLite backup copy without mutating the current database.
            await db.Database.ExecuteSqlInterpolatedAsync($"VACUUM INTO {tempBackupPath}");

            var bytes = await File.ReadAllBytesAsync(tempBackupPath);
            db.BackupHistories.Add(new BackupHistory
            {
                BackupDateTime = backupDateTime,
                BackupFileName = backupFileName,
                BackupType = "SQLite Database",
                FileSizeBytes = bytes.LongLength,
                Notes = "Created from the Data Management backup download."
            });
            await db.SaveChangesAsync();

            return new DatabaseBackupFile
            {
                FileName = backupFileName,
                DatabasePath = databasePath,
                Base64Content = Convert.ToBase64String(bytes),
                FileSizeBytes = bytes.LongLength
            };
        }
        finally
        {
            if (File.Exists(tempBackupPath))
            {
                File.Delete(tempBackupPath);
            }
        }
    }

    private static string ResolveDatabasePath(string dataSource)
    {
        if (string.IsNullOrWhiteSpace(dataSource))
        {
            return "Unknown";
        }

        if (Path.IsPathRooted(dataSource))
        {
            return dataSource;
        }

        return Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), dataSource));
    }
}

public class DatabaseBackupFile
{
    public string FileName { get; set; } = string.Empty;
    public string DatabasePath { get; set; } = string.Empty;
    public string Base64Content { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
}

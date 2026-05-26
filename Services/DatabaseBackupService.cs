using FleetIQ.Models;
using FleetIQ.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class DatabaseBackupService(IDbContextFactory<AppDbContext> dbFactory, ILogger<DatabaseBackupService> logger)
{
    private const int BackupHistoryRetentionCount = 100;

    public async Task<string> GetDatabasePathAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var dataSource = db.Database.GetDbConnection().DataSource;
        return ResolveDatabasePath(dataSource);
    }

    public async Task<DatabaseBackupFile> BuildBackupAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var dataSource = db.Database.GetDbConnection().DataSource;
        var databasePath = ResolveDatabasePath(dataSource);

        var backupFileName = $"FleetIQ_Backup_{DateTime.Now:yyyyMMdd_HHmmss}.db";
        var tempBackupPath = Path.Combine(Path.GetTempPath(), backupFileName);
        var backupDateTime = DateTime.UtcNow;

        try
        {
            // VACUUM INTO creates a consistent SQLite backup copy without mutating the current database.
            await db.Database.ExecuteSqlInterpolatedAsync($"VACUUM INTO {tempBackupPath}", cancellationToken);

            await VerifyBackupAsync(tempBackupPath, cancellationToken);
            var checksum = await ComputeChecksumAsync(tempBackupPath, cancellationToken);

            var bytes = await File.ReadAllBytesAsync(tempBackupPath, cancellationToken);
            db.BackupHistories.Add(new BackupHistory
            {
                BackupDateTime = backupDateTime,
                BackupFileName = backupFileName,
                BackupType = "SQLite Database",
                FileSizeBytes = bytes.LongLength,
                Notes = $"Created from the Data Management backup download. SHA256={checksum}."
            });
            await PruneOldBackupHistoryAsync(db, cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            logger.LogInformation("Database backup generated. File={FileName}, SizeBytes={SizeBytes}", backupFileName, bytes.LongLength);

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

    private static async Task VerifyBackupAsync(string backupPath, CancellationToken cancellationToken)
    {
        var fileInfo = new FileInfo(backupPath);
        if (!fileInfo.Exists || fileInfo.Length == 0)
        {
            throw new InvalidOperationException("Backup verification failed: backup file was not created or is empty.");
        }

        await using var conn = new SqliteConnection($"Data Source={backupPath};Mode=ReadOnly");
        await conn.OpenAsync(cancellationToken);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA integrity_check;";
        var result = Convert.ToString(await cmd.ExecuteScalarAsync(cancellationToken));
        if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Backup verification failed: integrity check result was '{result}'.");
        }
    }

    private static async Task<string> ComputeChecksumAsync(string path, CancellationToken cancellationToken)
    {
        using var sha256 = System.Security.Cryptography.SHA256.Create();
        await using var stream = File.OpenRead(path);
        var hash = await sha256.ComputeHashAsync(stream, cancellationToken);
        return Convert.ToHexString(hash);
    }

    private static async Task PruneOldBackupHistoryAsync(AppDbContext db, CancellationToken cancellationToken)
    {
        var oldRows = await db.BackupHistories
            .OrderByDescending(b => b.BackupDateTime)
            .Skip(BackupHistoryRetentionCount - 1)
            .ToListAsync(cancellationToken);

        if (oldRows.Count > 0)
        {
            db.BackupHistories.RemoveRange(oldRows);
        }
    }
}

public class DatabaseBackupFile
{
    public string FileName { get; set; } = string.Empty;
    public string DatabasePath { get; set; } = string.Empty;
    public string Base64Content { get; set; } = string.Empty;
    public long FileSizeBytes { get; set; }
}

using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class BackupHistory
{
    public int Id { get; set; }

    public DateTime BackupDateTime { get; set; }

    [MaxLength(260)]
    public string BackupFileName { get; set; } = string.Empty;

    [MaxLength(80)]
    public string BackupType { get; set; } = string.Empty;

    public long? FileSizeBytes { get; set; }

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;
}
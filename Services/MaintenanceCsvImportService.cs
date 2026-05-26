using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class MaintenanceCsvImportService(IDbContextFactory<AppDbContext> dbFactory)
{
    private static readonly string[] RequiredHeaders =
    {
        "Vehicle",
        "ServiceName",
        "Status",
        "DueDate",
        "CompletedDate",
        "DueMileage",
        "CompletedMileage",
        "Notes"
    };

    public async Task<MaintenanceImportPreview> BuildPreviewAsync(string csvContent)
    {
        var preview = new MaintenanceImportPreview();
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            preview.FileError = "The uploaded file is empty.";
            return preview;
        }

        var lines = csvContent
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');

        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            preview.FileError = "CSV header row is missing.";
            return preview;
        }

        var headers = ParseCsvLine(lines[0]);
        var headerIndex = BuildHeaderIndex(headers);

        var missingHeaders = RequiredHeaders
            .Where(h => !headerIndex.ContainsKey(h))
            .ToList();

        if (missingHeaders.Count > 0)
        {
            preview.FileError = $"CSV is missing required header(s): {string.Join(", ", missingHeaders)}.";
            return preview;
        }

        await using var db = await dbFactory.CreateDbContextAsync();
        var vehicles = await db.Vehicles
            .AsNoTracking()
            .OrderBy(v => v.Id)
            .ToListAsync();
        var existingMaintenanceRecords = await db.MaintenanceRecords
            .AsNoTracking()
            .ToListAsync();

        var byDisplayName = vehicles
            .GroupBy(v => Normalize($"{v.Year} {v.Make} {v.Model}"))
            .ToDictionary(g => g.Key, g => g.First());

        var byLicense = vehicles
            .Where(v => !string.IsNullOrWhiteSpace(v.LicensePlate))
            .GroupBy(v => Normalize(v.LicensePlate))
            .ToDictionary(g => g.Key, g => g.First());

        var byVin = vehicles
            .Where(v => !string.IsNullOrWhiteSpace(v.Vin))
            .GroupBy(v => Normalize(v.Vin))
            .ToDictionary(g => g.Key, g => g.First());

        var vehicleMatchSet = new HashSet<int>();

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var rowNumber = i + 1;
            var values = ParseCsvLine(line);
            var row = new MaintenanceImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = GetValue(values, headerIndex, "Vehicle"),
                ServiceName = GetValue(values, headerIndex, "ServiceName"),
                Notes = GetValue(values, headerIndex, "Notes")
            };

            var errors = new List<string>();

            var matchedVehicle = FindVehicle(row.SourceVehicle, byDisplayName, byLicense, byVin);
            if (matchedVehicle is null)
            {
                errors.Add("Vehicle could not be matched by display name, license plate, or VIN.");
            }
            else
            {
                row.MatchedVehicleId = matchedVehicle.Id;
                row.MatchedVehicleName = $"{matchedVehicle.Year} {matchedVehicle.Make} {matchedVehicle.Model}";
                vehicleMatchSet.Add(matchedVehicle.Id);
            }

            if (string.IsNullOrWhiteSpace(row.ServiceName))
            {
                errors.Add("ServiceName is required.");
            }

            var statusRaw = GetValue(values, headerIndex, "Status");
            if (!TryParseMaintenanceStatus(statusRaw, out var status))
            {
                errors.Add("Status must be one of: Good, Due Soon, Overdue, Completed, In Shop.");
            }
            else
            {
                row.Status = status;
            }

            if (!TryParseOptionalDate(GetValue(values, headerIndex, "DueDate"), out var dueDate))
            {
                errors.Add("DueDate must be a valid date when provided.");
            }
            else
            {
                row.DueDate = dueDate;
            }

            if (!TryParseOptionalDate(GetValue(values, headerIndex, "CompletedDate"), out var completedDate))
            {
                errors.Add("CompletedDate must be a valid date when provided.");
            }
            else
            {
                row.CompletedDate = completedDate;
            }

            if (row.DueDate.HasValue && row.CompletedDate.HasValue && row.CompletedDate.Value.Date < row.DueDate.Value.Date)
            {
                errors.Add("CompletedDate cannot be before DueDate when both are provided.");
            }

            if (!TryParseOptionalNonNegativeInt(GetValue(values, headerIndex, "DueMileage"), out var dueMileage))
            {
                errors.Add("DueMileage must be a non-negative whole number when provided.");
            }
            else
            {
                row.DueMileage = dueMileage;
            }

            if (!TryParseOptionalNonNegativeInt(GetValue(values, headerIndex, "CompletedMileage"), out var completedMileage))
            {
                errors.Add("CompletedMileage must be a non-negative whole number when provided.");
            }
            else
            {
                row.CompletedMileage = completedMileage;
            }

            if (errors.Count == 0)
            {
                if (IsPossibleDuplicate(row, existingMaintenanceRecords))
                {
                    row.WarningMessage = "Possible duplicate already exists.";
                    preview.DuplicateRows.Add(row);
                }
                else
                {
                    preview.ValidRows.Add(row);
                }
            }
            else
            {
                row.ErrorMessage = string.Join(" ", errors);
                preview.InvalidRows.Add(row);
            }
        }

        preview.NumberOfVehiclesMatched = vehicleMatchSet.Count;
        return preview;
    }

    public async Task<MaintenanceImportResult> ImportValidRowsAsync(List<MaintenanceImportRow> validRows)
    {
        if (validRows.Count == 0)
        {
            return new MaintenanceImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync();

        foreach (var row in validRows)
        {
            if (!row.MatchedVehicleId.HasValue || string.IsNullOrWhiteSpace(row.ServiceName))
            {
                continue;
            }

            var notes = row.Notes ?? string.Empty;
            if (row.Status.HasValue)
            {
                var statusText = row.Status.Value switch
                {
                    MaintenanceStatus.DueSoon => "Due Soon",
                    MaintenanceStatus.InShop => "In Shop",
                    _ => row.Status.Value.ToString()
                };

                notes = string.IsNullOrWhiteSpace(notes)
                    ? $"Imported Status: {statusText}"
                    : $"Imported Status: {statusText}. {notes}";
            }

            db.MaintenanceRecords.Add(new MaintenanceRecord
            {
                VehicleId = row.MatchedVehicleId.Value,
                ServiceName = row.ServiceName.Trim(),
                NextDueDate = row.DueDate.HasValue ? DateOnly.FromDateTime(row.DueDate.Value) : null,
                LastCompletedDate = row.CompletedDate.HasValue ? DateOnly.FromDateTime(row.CompletedDate.Value) : null,
                NextDueMileage = row.DueMileage,
                LastCompletedMileage = row.CompletedMileage,
                Notes = notes
            });
        }

        var importedCount = await db.SaveChangesAsync();
        return new MaintenanceImportResult { ImportedCount = importedCount };
    }

    private static Dictionary<string, int> BuildHeaderIndex(List<string> headers)
    {
        var index = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headers.Count; i++)
        {
            var key = headers[i].Trim();
            if (!index.ContainsKey(key))
            {
                index[key] = i;
            }
        }

        return index;
    }

    private static Vehicle? FindVehicle(
        string rawValue,
        IReadOnlyDictionary<string, Vehicle> byDisplayName,
        IReadOnlyDictionary<string, Vehicle> byLicense,
        IReadOnlyDictionary<string, Vehicle> byVin)
    {
        var normalized = Normalize(rawValue);
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return null;
        }

        if (byDisplayName.TryGetValue(normalized, out var byNameMatch))
        {
            return byNameMatch;
        }

        if (byLicense.TryGetValue(normalized, out var byLicenseMatch))
        {
            return byLicenseMatch;
        }

        if (byVin.TryGetValue(normalized, out var byVinMatch))
        {
            return byVinMatch;
        }

        return null;
    }

    private static string GetValue(IReadOnlyList<string> values, IReadOnlyDictionary<string, int> headerIndex, string key)
    {
        if (!headerIndex.TryGetValue(key, out var index))
        {
            return string.Empty;
        }

        if (index < 0 || index >= values.Count)
        {
            return string.Empty;
        }

        return values[index].Trim();
    }

    private static bool TryParseOptionalDate(string value, out DateTime? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var dt)
            || DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out dt))
        {
            parsed = dt;
            return true;
        }

        return false;
    }

    private static bool TryParseOptionalNonNegativeInt(string value, out int? parsed)
    {
        parsed = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return true;
        }

        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var num)
            && !int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out num))
        {
            return false;
        }

        if (num < 0)
        {
            return false;
        }

        parsed = num;
        return true;
    }

    private static bool TryParseMaintenanceStatus(string value, out MaintenanceStatus parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var normalized = Normalize(value);
        return normalized switch
        {
            "good" => SetStatus(MaintenanceStatus.Good, out parsed),
            "duesoon" => SetStatus(MaintenanceStatus.DueSoon, out parsed),
            "overdue" => SetStatus(MaintenanceStatus.Overdue, out parsed),
            "completed" => SetStatus(MaintenanceStatus.Completed, out parsed),
            "inshop" => SetStatus(MaintenanceStatus.InShop, out parsed),
            _ => false
        };
    }

    private static bool SetStatus(MaintenanceStatus status, out MaintenanceStatus parsed)
    {
        parsed = status;
        return true;
    }

    private static bool IsPossibleDuplicate(MaintenanceImportRow row, IReadOnlyList<MaintenanceRecord> existingMaintenanceRecords)
    {
        if (!row.MatchedVehicleId.HasValue || string.IsNullOrWhiteSpace(row.ServiceName))
        {
            return false;
        }

        var normalizedServiceName = Normalize(row.ServiceName);
        if (string.IsNullOrWhiteSpace(normalizedServiceName))
        {
            return false;
        }

        foreach (var record in existingMaintenanceRecords)
        {
            if (record.VehicleId != row.MatchedVehicleId.Value || Normalize(record.ServiceName) != normalizedServiceName)
            {
                continue;
            }

            if (row.DueDate.HasValue)
            {
                if (!record.NextDueDate.HasValue || record.NextDueDate.Value != DateOnly.FromDateTime(row.DueDate.Value))
                {
                    continue;
                }
            }

            if (row.CompletedDate.HasValue)
            {
                if (!record.LastCompletedDate.HasValue || record.LastCompletedDate.Value != DateOnly.FromDateTime(row.CompletedDate.Value))
                {
                    continue;
                }
            }

            if (row.DueMileage.HasValue)
            {
                if (!record.NextDueMileage.HasValue || record.NextDueMileage.Value != row.DueMileage.Value)
                {
                    continue;
                }
            }

            if (row.CompletedMileage.HasValue)
            {
                if (!record.LastCompletedMileage.HasValue || record.LastCompletedMileage.Value != row.CompletedMileage.Value)
                {
                    continue;
                }
            }

            return true;
        }

        return false;
    }

    private static string Normalize(string value)
    {
        return new string(value
            .Trim()
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    private static List<string> ParseCsvLine(string line)
    {
        var values = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;

        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];

            if (c == '"')
            {
                if (inQuotes && i + 1 < line.Length && line[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else
                {
                    inQuotes = !inQuotes;
                }

                continue;
            }

            if (c == ',' && !inQuotes)
            {
                values.Add(current.ToString());
                current.Clear();
                continue;
            }

            current.Append(c);
        }

        values.Add(current.ToString());
        return values;
    }
}

public class MaintenanceImportPreview
{
    public string FileError { get; set; } = string.Empty;
    public List<MaintenanceImportRow> ValidRows { get; set; } = new();
    public List<MaintenanceImportRow> DuplicateRows { get; set; } = new();
    public List<MaintenanceImportRow> InvalidRows { get; set; } = new();
    public int NumberOfVehiclesMatched { get; set; }
}

public class MaintenanceImportRow
{
    public int RowNumber { get; set; }
    public string SourceVehicle { get; set; } = string.Empty;
    public int? MatchedVehicleId { get; set; }
    public string MatchedVehicleName { get; set; } = string.Empty;
    public string ServiceName { get; set; } = string.Empty;
    public MaintenanceStatus? Status { get; set; }
    public DateTime? DueDate { get; set; }
    public DateTime? CompletedDate { get; set; }
    public int? DueMileage { get; set; }
    public int? CompletedMileage { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string WarningMessage { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
}

public class MaintenanceImportResult
{
    public int ImportedCount { get; set; }
}

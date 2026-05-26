using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class MaintenanceCsvImportService(IDbContextFactory<AppDbContext> dbFactory, ILogger<MaintenanceCsvImportService> logger)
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

    public async Task<MaintenanceImportPreview> BuildPreviewAsync(string csvContent, CancellationToken cancellationToken = default)
    {
        var preview = new MaintenanceImportPreview();
        if (string.IsNullOrWhiteSpace(csvContent))
        {
            preview.FileError = "MISSING_REQUIRED_VALUE: The uploaded file is empty.";
            return preview;
        }

        var lines = CsvImportSupport.SplitLines(csvContent);

        if (lines.Length == 0 || string.IsNullOrWhiteSpace(lines[0]))
        {
            preview.FileError = "MISSING_REQUIRED_VALUE: CSV header row is missing.";
            return preview;
        }

        var headers = CsvImportSupport.ParseCsvLine(lines[0]);
        var headerIndex = CsvImportSupport.BuildHeaderIndex(headers);

        var missingHeaders = RequiredHeaders
            .Where(h => !headerIndex.ContainsKey(h))
            .ToList();

        if (missingHeaders.Count > 0)
        {
            preview.FileError = $"MISSING_REQUIRED_VALUE: CSV is missing required header(s): {string.Join(", ", missingHeaders)}.";
            return preview;
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var vehicles = await db.Vehicles
            .AsNoTracking()
            .OrderBy(v => v.Id)
            .ToListAsync(cancellationToken);

        var vehicleLookup = CsvImportSupport.BuildVehicleLookup(vehicles);
        var vehicleMatchSet = new HashSet<int>();
        var provisionalValidRows = new List<MaintenanceImportRow>();

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var rowNumber = i + 1;
            var values = CsvImportSupport.ParseCsvLine(line);
            var row = new MaintenanceImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = CsvImportSupport.GetValue(values, headerIndex, "Vehicle"),
                ServiceName = CsvImportSupport.GetValue(values, headerIndex, "ServiceName"),
                Notes = CsvImportSupport.GetValue(values, headerIndex, "Notes")
            };

            var errors = new List<ImportRowError>();

            var matchedVehicle = vehicleLookup.FindVehicle(row.SourceVehicle);
            if (matchedVehicle is null)
            {
                errors.Add(new ImportRowError(ImportErrorCode.UnmatchedVehicle, "Vehicle could not be matched by display name, license plate, or VIN."));
            }
            else
            {
                row.MatchedVehicleId = matchedVehicle.Id;
                row.MatchedVehicleName = $"{matchedVehicle.Year} {matchedVehicle.Make} {matchedVehicle.Model}";
                vehicleMatchSet.Add(matchedVehicle.Id);
            }

            if (string.IsNullOrWhiteSpace(row.ServiceName))
            {
                errors.Add(new ImportRowError(ImportErrorCode.MissingRequiredValue, "ServiceName is required."));
            }

            var statusRaw = CsvImportSupport.GetValue(values, headerIndex, "Status");
            if (!TryParseMaintenanceStatus(statusRaw, out var status))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidEnumValue, "Status must be one of: Good, Due Soon, Overdue, Completed, In Shop."));
            }
            else
            {
                row.Status = status;
            }

            if (!TryParseOptionalDate(CsvImportSupport.GetValue(values, headerIndex, "DueDate"), out var dueDate))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "DueDate must be a valid date when provided."));
            }
            else
            {
                row.DueDate = dueDate;
            }

            if (!TryParseOptionalDate(CsvImportSupport.GetValue(values, headerIndex, "CompletedDate"), out var completedDate))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "CompletedDate must be a valid date when provided."));
            }
            else
            {
                row.CompletedDate = completedDate;
            }

            if (row.DueDate.HasValue && row.CompletedDate.HasValue && row.CompletedDate.Value.Date < row.DueDate.Value.Date)
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDateRange, "CompletedDate cannot be before DueDate when both are provided."));
            }

            if (!TryParseOptionalNonNegativeInt(CsvImportSupport.GetValue(values, headerIndex, "DueMileage"), out var dueMileage))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "DueMileage must be a non-negative whole number when provided."));
            }
            else
            {
                row.DueMileage = dueMileage;
            }

            if (!TryParseOptionalNonNegativeInt(CsvImportSupport.GetValue(values, headerIndex, "CompletedMileage"), out var completedMileage))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "CompletedMileage must be a non-negative whole number when provided."));
            }
            else
            {
                row.CompletedMileage = completedMileage;
            }

            if (errors.Count == 0)
            {
                provisionalValidRows.Add(row);
            }
            else
            {
                row.ErrorCodes = errors.Select(e => e.Code).Distinct().ToList();
                row.ErrorMessage = CsvImportSupport.BuildErrorMessage(errors);
                preview.InvalidRows.Add(row);
            }
        }

        await ClassifyDuplicatesAsync(db, provisionalValidRows, preview, cancellationToken);
        preview.NumberOfVehiclesMatched = vehicleMatchSet.Count;

        logger.LogInformation(
            "Maintenance preview built. Valid={ValidCount}, Duplicates={DuplicateCount}, Invalid={InvalidCount}, VehiclesMatched={VehiclesMatched}",
            preview.ValidRows.Count,
            preview.DuplicateRows.Count,
            preview.InvalidRows.Count,
            preview.NumberOfVehiclesMatched);

        return preview;
    }

    public async Task<MaintenanceImportResult> ImportValidRowsAsync(List<MaintenanceImportRow> validRows, CancellationToken cancellationToken = default)
    {
        if (validRows.Count == 0)
        {
            return new MaintenanceImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var addedRows = 0;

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
            addedRows++;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Maintenance rows imported in transaction. Added={AddedRows}", addedRows);
        return new MaintenanceImportResult { ImportedCount = addedRows };
    }

    private static async Task ClassifyDuplicatesAsync(
        AppDbContext db,
        List<MaintenanceImportRow> provisionalValidRows,
        MaintenanceImportPreview preview,
        CancellationToken cancellationToken)
    {
        if (provisionalValidRows.Count == 0)
        {
            return;
        }

        var vehicleIds = provisionalValidRows
            .Where(r => r.MatchedVehicleId.HasValue)
            .Select(r => r.MatchedVehicleId!.Value)
            .Distinct()
            .ToList();

        var serviceNames = provisionalValidRows
            .Select(r => CsvImportSupport.Normalize(r.ServiceName ?? string.Empty))
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Distinct()
            .ToList();

        var candidates = await db.MaintenanceRecords
            .AsNoTracking()
            .Where(m => vehicleIds.Contains(m.VehicleId))
            .Where(m => serviceNames.Contains(CsvImportSupport.Normalize(m.ServiceName)))
            .ToListAsync(cancellationToken);

        foreach (var row in provisionalValidRows)
        {
            if (!row.MatchedVehicleId.HasValue || string.IsNullOrWhiteSpace(row.ServiceName))
            {
                preview.ValidRows.Add(row);
                continue;
            }

            var normalizedServiceName = CsvImportSupport.Normalize(row.ServiceName);
            var isDuplicate = candidates.Any(record =>
                record.VehicleId == row.MatchedVehicleId.Value &&
                CsvImportSupport.Normalize(record.ServiceName) == normalizedServiceName &&
                (!row.DueDate.HasValue || (record.NextDueDate.HasValue && record.NextDueDate.Value == DateOnly.FromDateTime(row.DueDate.Value))) &&
                (!row.CompletedDate.HasValue || (record.LastCompletedDate.HasValue && record.LastCompletedDate.Value == DateOnly.FromDateTime(row.CompletedDate.Value))) &&
                (!row.DueMileage.HasValue || (record.NextDueMileage.HasValue && record.NextDueMileage.Value == row.DueMileage.Value)) &&
                (!row.CompletedMileage.HasValue || (record.LastCompletedMileage.HasValue && record.LastCompletedMileage.Value == row.CompletedMileage.Value)));

            if (isDuplicate)
            {
                row.WarningMessage = "DUPLICATE_ROW: Possible duplicate already exists.";
                preview.DuplicateRows.Add(row);
            }
            else
            {
                preview.ValidRows.Add(row);
            }
        }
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

        var normalized = CsvImportSupport.Normalize(value);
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
    public List<string> ErrorCodes { get; set; } = new();
}

public class MaintenanceImportResult
{
    public int ImportedCount { get; set; }
}

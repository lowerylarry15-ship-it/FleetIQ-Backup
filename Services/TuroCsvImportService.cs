using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class TuroCsvImportService(IDbContextFactory<AppDbContext> dbFactory, ILogger<TuroCsvImportService> logger)
{
    private static readonly string[] RequiredHeaders =
    {
        "Vehicle",
        "BookingDate",
        "TripStartDate",
        "TripEndDate",
        "GrossTripPrice",
        "TuroPayout",
        "Reimbursements",
        "MilesDriven",
        "DeliveryEnabled",
        "AirportDeliveryEnabled",
        "GuestNotes"
    };

    public async Task<TuroTripImportPreview> BuildPreviewAsync(string csvContent, CancellationToken cancellationToken = default)
    {
        var preview = new TuroTripImportPreview();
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
        var provisionalValidRows = new List<TuroTripImportRow>();

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var rowNumber = i + 1;
            var values = CsvImportSupport.ParseCsvLine(line);
            var row = new TuroTripImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = CsvImportSupport.GetValue(values, headerIndex, "Vehicle")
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

            if (!TryParseRequiredDate(CsvImportSupport.GetValue(values, headerIndex, "BookingDate"), out var bookingDate))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "BookingDate is required and must be a valid date."));
            }
            else
            {
                row.BookingDate = bookingDate;
            }

            if (!TryParseRequiredDate(CsvImportSupport.GetValue(values, headerIndex, "TripStartDate"), out var tripStartDate))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "TripStartDate is required and must be a valid date."));
            }
            else
            {
                row.TripStartDate = tripStartDate;
            }

            if (!TryParseRequiredDate(CsvImportSupport.GetValue(values, headerIndex, "TripEndDate"), out var tripEndDate))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "TripEndDate is required and must be a valid date."));
            }
            else
            {
                row.TripEndDate = tripEndDate;
            }

            if (row.TripStartDate.HasValue && row.TripEndDate.HasValue && row.TripEndDate.Value.Date < row.TripStartDate.Value.Date)
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDateRange, "TripEndDate cannot be before TripStartDate."));
            }

            if (!TryParseNonNegativeDecimal(CsvImportSupport.GetValue(values, headerIndex, "GrossTripPrice"), out var grossTripPrice))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "GrossTripPrice must be a valid non-negative amount."));
            }
            else
            {
                row.GrossTripPrice = grossTripPrice;
            }

            if (!TryParseNonNegativeDecimal(CsvImportSupport.GetValue(values, headerIndex, "TuroPayout"), out var turoPayout))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "TuroPayout must be a valid non-negative amount."));
            }
            else
            {
                row.TuroPayout = turoPayout;
            }

            if (!TryParseNonNegativeDecimal(CsvImportSupport.GetValue(values, headerIndex, "Reimbursements"), out var reimbursements))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "Reimbursements must be a valid non-negative amount."));
            }
            else
            {
                row.Reimbursements = reimbursements;
            }

            if (!TryParseNonNegativeInt(CsvImportSupport.GetValue(values, headerIndex, "MilesDriven"), out var milesDriven))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "MilesDriven must be a valid non-negative whole number."));
            }
            else
            {
                row.MilesDriven = milesDriven;
            }

            if (!TryParseBool(CsvImportSupport.GetValue(values, headerIndex, "DeliveryEnabled"), out var deliveryEnabled))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidBoolean, "DeliveryEnabled must be true/false, yes/no, or 1/0."));
            }
            else
            {
                row.DeliveryEnabled = deliveryEnabled;
            }

            if (!TryParseBool(CsvImportSupport.GetValue(values, headerIndex, "AirportDeliveryEnabled"), out var airportDeliveryEnabled))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidBoolean, "AirportDeliveryEnabled must be true/false, yes/no, or 1/0."));
            }
            else
            {
                row.AirportDeliveryEnabled = airportDeliveryEnabled;
            }

            row.GuestNotes = CsvImportSupport.GetValue(values, headerIndex, "GuestNotes");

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
        preview.TotalEstimatedPayout = preview.ValidRows.Sum(r => r.TuroPayout ?? 0m);

        logger.LogInformation(
            "Turo preview built. Valid={ValidCount}, Duplicates={DuplicateCount}, Invalid={InvalidCount}, VehiclesMatched={VehiclesMatched}",
            preview.ValidRows.Count,
            preview.DuplicateRows.Count,
            preview.InvalidRows.Count,
            preview.NumberOfVehiclesMatched);

        return preview;
    }

    public async Task<TuroTripImportResult> ImportValidRowsAsync(List<TuroTripImportRow> validRows, CancellationToken cancellationToken = default)
    {
        if (validRows.Count == 0)
        {
            return new TuroTripImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var addedRows = 0;

        foreach (var row in validRows)
        {
            if (!row.MatchedVehicleId.HasValue ||
                !row.BookingDate.HasValue ||
                !row.TripStartDate.HasValue ||
                !row.TripEndDate.HasValue ||
                !row.GrossTripPrice.HasValue ||
                !row.TuroPayout.HasValue ||
                !row.Reimbursements.HasValue ||
                !row.MilesDriven.HasValue ||
                !row.DeliveryEnabled.HasValue ||
                !row.AirportDeliveryEnabled.HasValue)
            {
                continue;
            }

            db.Trips.Add(new Trip
            {
                VehicleId = row.MatchedVehicleId.Value,
                BookingDate = row.BookingDate.Value,
                StartDate = row.TripStartDate.Value,
                EndDate = row.TripEndDate.Value,
                GrossTripPrice = row.GrossTripPrice.Value,
                TuroPayout = row.TuroPayout.Value,
                Reimbursements = row.Reimbursements.Value,
                MilesDriven = row.MilesDriven.Value,
                DeliveryEnabled = row.DeliveryEnabled.Value,
                AirportDeliveryEnabled = row.AirportDeliveryEnabled.Value,
                Notes = row.GuestNotes ?? string.Empty
            });
            addedRows++;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Turo rows imported in transaction. Added={AddedRows}", addedRows);
        return new TuroTripImportResult { ImportedCount = addedRows };
    }

    private static async Task ClassifyDuplicatesAsync(
        AppDbContext db,
        List<TuroTripImportRow> provisionalValidRows,
        TuroTripImportPreview preview,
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

        var startMin = provisionalValidRows.Where(r => r.TripStartDate.HasValue).Min(r => r.TripStartDate!.Value).Date;
        var startMax = provisionalValidRows.Where(r => r.TripStartDate.HasValue).Max(r => r.TripStartDate!.Value).Date;
        var endMin = provisionalValidRows.Where(r => r.TripEndDate.HasValue).Min(r => r.TripEndDate!.Value).Date;
        var endMax = provisionalValidRows.Where(r => r.TripEndDate.HasValue).Max(r => r.TripEndDate!.Value).Date;

        var candidateTrips = await db.Trips
            .AsNoTracking()
            .Where(t => vehicleIds.Contains(t.VehicleId))
            .Where(t => t.StartDate >= startMin && t.StartDate <= startMax)
            .Where(t => t.EndDate >= endMin && t.EndDate <= endMax)
            .ToListAsync(cancellationToken);

        var baseKeys = candidateTrips
            .Select(t => $"{t.VehicleId}|{t.StartDate.Date:yyyyMMdd}|{t.EndDate.Date:yyyyMMdd}|{t.TuroPayout}")
            .ToHashSet(StringComparer.Ordinal);

        var mileageKeys = candidateTrips
            .Select(t => $"{t.VehicleId}|{t.StartDate.Date:yyyyMMdd}|{t.EndDate.Date:yyyyMMdd}|{t.TuroPayout}|{t.MilesDriven}")
            .ToHashSet(StringComparer.Ordinal);

        foreach (var row in provisionalValidRows)
        {
            if (!row.MatchedVehicleId.HasValue || !row.TripStartDate.HasValue || !row.TripEndDate.HasValue || !row.TuroPayout.HasValue)
            {
                preview.ValidRows.Add(row);
                continue;
            }

            var baseKey = $"{row.MatchedVehicleId.Value}|{row.TripStartDate.Value.Date:yyyyMMdd}|{row.TripEndDate.Value.Date:yyyyMMdd}|{row.TuroPayout.Value}";
            var mileageKey = row.MilesDriven.HasValue
                ? $"{baseKey}|{row.MilesDriven.Value}"
                : string.Empty;

            var isDuplicate = row.MilesDriven.HasValue
                ? mileageKeys.Contains(mileageKey)
                : baseKeys.Contains(baseKey);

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

    private static bool TryParseRequiredDate(string value, out DateTime parsed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = default;
            return false;
        }

        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out parsed)
               || DateTime.TryParse(value, CultureInfo.CurrentCulture, DateTimeStyles.AssumeLocal, out parsed);
    }

    private static bool TryParseNonNegativeDecimal(string value, out decimal parsed)
    {
        if (!decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowCurrencySymbol, CultureInfo.InvariantCulture, out parsed)
            && !decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowCurrencySymbol, CultureInfo.CurrentCulture, out parsed))
        {
            return false;
        }

        return parsed >= 0m;
    }

    private static bool TryParseNonNegativeInt(string value, out int parsed)
    {
        if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
            && !int.TryParse(value, NumberStyles.Integer, CultureInfo.CurrentCulture, out parsed))
        {
            return false;
        }

        return parsed >= 0;
    }

    private static bool TryParseBool(string value, out bool parsed)
    {
        if (bool.TryParse(value, out parsed))
        {
            return true;
        }

        var normalized = value.Trim().ToLowerInvariant();
        if (normalized is "1" or "yes" or "y")
        {
            parsed = true;
            return true;
        }

        if (normalized is "0" or "no" or "n")
        {
            parsed = false;
            return true;
        }

        parsed = false;
        return false;
    }
}

public class TuroTripImportPreview
{
    public string FileError { get; set; } = string.Empty;
    public List<TuroTripImportRow> ValidRows { get; set; } = new();
    public List<TuroTripImportRow> DuplicateRows { get; set; } = new();
    public List<TuroTripImportRow> InvalidRows { get; set; } = new();
    public decimal TotalEstimatedPayout { get; set; }
    public int NumberOfVehiclesMatched { get; set; }
}

public class TuroTripImportRow
{
    public int RowNumber { get; set; }
    public string SourceVehicle { get; set; } = string.Empty;
    public int? MatchedVehicleId { get; set; }
    public string MatchedVehicleName { get; set; } = string.Empty;
    public DateTime? BookingDate { get; set; }
    public DateTime? TripStartDate { get; set; }
    public DateTime? TripEndDate { get; set; }
    public decimal? GrossTripPrice { get; set; }
    public decimal? TuroPayout { get; set; }
    public decimal? Reimbursements { get; set; }
    public int? MilesDriven { get; set; }
    public bool? DeliveryEnabled { get; set; }
    public bool? AirportDeliveryEnabled { get; set; }
    public string GuestNotes { get; set; } = string.Empty;
    public string WarningMessage { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public List<string> ErrorCodes { get; set; } = new();
}

public class TuroTripImportResult
{
    public int ImportedCount { get; set; }
}

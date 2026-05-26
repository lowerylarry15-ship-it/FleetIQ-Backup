using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class ExpenseCsvImportService(IDbContextFactory<AppDbContext> dbFactory, ILogger<ExpenseCsvImportService> logger)
{
    private static readonly string[] RequiredHeaders =
    {
        "Vehicle",
        "Date",
        "Category",
        "Vendor",
        "Amount",
        "Notes"
    };

    public async Task<ExpenseImportPreview> BuildPreviewAsync(string csvContent, CancellationToken cancellationToken = default)
    {
        var preview = new ExpenseImportPreview();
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
        var provisionalValidRows = new List<ExpenseImportRow>();

        for (var i = 1; i < lines.Length; i++)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var rowNumber = i + 1;
            var values = CsvImportSupport.ParseCsvLine(line);
            var row = new ExpenseImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = CsvImportSupport.GetValue(values, headerIndex, "Vehicle"),
                Vendor = CsvImportSupport.GetValue(values, headerIndex, "Vendor"),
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

            if (!TryParseRequiredDate(CsvImportSupport.GetValue(values, headerIndex, "Date"), out var date))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidDate, "Date is required and must be a valid date."));
            }
            else
            {
                row.Date = date;
            }

            var categoryRaw = CsvImportSupport.GetValue(values, headerIndex, "Category");
            if (!TryParseExpenseCategory(categoryRaw, out var category))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidEnumValue, "Category is required and must be a valid ExpenseCategory value."));
            }
            else
            {
                row.Category = category;
            }

            if (!TryParsePositiveDecimal(CsvImportSupport.GetValue(values, headerIndex, "Amount"), out var amount))
            {
                errors.Add(new ImportRowError(ImportErrorCode.InvalidNumber, "Amount is required and must be greater than 0."));
            }
            else
            {
                row.Amount = amount;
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
        preview.TotalEstimatedAmount = preview.ValidRows.Sum(r => r.Amount ?? 0m);

        logger.LogInformation(
            "Expense preview built. Valid={ValidCount}, Duplicates={DuplicateCount}, Invalid={InvalidCount}, VehiclesMatched={VehiclesMatched}",
            preview.ValidRows.Count,
            preview.DuplicateRows.Count,
            preview.InvalidRows.Count,
            preview.NumberOfVehiclesMatched);

        return preview;
    }

    public async Task<ExpenseImportResult> ImportValidRowsAsync(List<ExpenseImportRow> validRows, CancellationToken cancellationToken = default)
    {
        if (validRows.Count == 0)
        {
            return new ExpenseImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var addedRows = 0;

        foreach (var row in validRows)
        {
            if (!row.MatchedVehicleId.HasValue || !row.Date.HasValue || !row.Category.HasValue || !row.Amount.HasValue)
            {
                continue;
            }

            db.Expenses.Add(new Expense
            {
                VehicleId = row.MatchedVehicleId.Value,
                Date = row.Date.Value,
                Category = row.Category.Value,
                Vendor = row.Vendor ?? string.Empty,
                Amount = row.Amount.Value,
                Notes = row.Notes ?? string.Empty
            });
            addedRows++;
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        logger.LogInformation("Expense rows imported in transaction. Added={AddedRows}", addedRows);
        return new ExpenseImportResult { ImportedCount = addedRows };
    }

    private static async Task ClassifyDuplicatesAsync(
        AppDbContext db,
        List<ExpenseImportRow> provisionalValidRows,
        ExpenseImportPreview preview,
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

        var dateMin = provisionalValidRows.Where(r => r.Date.HasValue).Min(r => r.Date!.Value).Date;
        var dateMax = provisionalValidRows.Where(r => r.Date.HasValue).Max(r => r.Date!.Value).Date;

        var candidates = await db.Expenses
            .AsNoTracking()
            .Where(e => vehicleIds.Contains(e.VehicleId))
            .Where(e => e.Date >= dateMin && e.Date <= dateMax)
            .ToListAsync(cancellationToken);

        var exactKeys = candidates
            .Select(e => $"{e.VehicleId}|{e.Date.Date:yyyyMMdd}|{e.Category}|{e.Amount}|{CsvImportSupport.Normalize(e.Vendor ?? string.Empty)}")
            .ToHashSet(StringComparer.Ordinal);

        var fallbackKeys = candidates
            .Select(e => $"{e.VehicleId}|{e.Date.Date:yyyyMMdd}|{e.Category}|{e.Amount}")
            .ToHashSet(StringComparer.Ordinal);

        foreach (var row in provisionalValidRows)
        {
            if (!row.MatchedVehicleId.HasValue || !row.Date.HasValue || !row.Category.HasValue || !row.Amount.HasValue)
            {
                preview.ValidRows.Add(row);
                continue;
            }

            var vendorNormalized = CsvImportSupport.Normalize(row.Vendor ?? string.Empty);
            var exactKey = $"{row.MatchedVehicleId.Value}|{row.Date.Value.Date:yyyyMMdd}|{row.Category.Value}|{row.Amount.Value}|{vendorNormalized}";
            var fallbackKey = $"{row.MatchedVehicleId.Value}|{row.Date.Value.Date:yyyyMMdd}|{row.Category.Value}|{row.Amount.Value}";

            var isDuplicate = !string.IsNullOrWhiteSpace(vendorNormalized)
                ? exactKeys.Contains(exactKey)
                : fallbackKeys.Contains(fallbackKey);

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

    private static bool TryParsePositiveDecimal(string value, out decimal parsed)
    {
        if (!decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowCurrencySymbol, CultureInfo.InvariantCulture, out parsed)
            && !decimal.TryParse(value, NumberStyles.Number | NumberStyles.AllowCurrencySymbol, CultureInfo.CurrentCulture, out parsed))
        {
            return false;
        }

        return parsed > 0m;
    }

    private static bool TryParseExpenseCategory(string value, out ExpenseCategory parsed)
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (Enum.TryParse<ExpenseCategory>(value, true, out parsed))
        {
            return true;
        }

        var normalized = CsvImportSupport.Normalize(value);
        foreach (var option in Enum.GetValues<ExpenseCategory>())
        {
            if (CsvImportSupport.Normalize(option.ToString()) == normalized)
            {
                parsed = option;
                return true;
            }
        }

        return false;
    }
}

public class ExpenseImportPreview
{
    public string FileError { get; set; } = string.Empty;
    public List<ExpenseImportRow> ValidRows { get; set; } = new();
    public List<ExpenseImportRow> DuplicateRows { get; set; } = new();
    public List<ExpenseImportRow> InvalidRows { get; set; } = new();
    public decimal TotalEstimatedAmount { get; set; }
    public int NumberOfVehiclesMatched { get; set; }
}

public class ExpenseImportRow
{
    public int RowNumber { get; set; }
    public string SourceVehicle { get; set; } = string.Empty;
    public int? MatchedVehicleId { get; set; }
    public string MatchedVehicleName { get; set; } = string.Empty;
    public DateTime? Date { get; set; }
    public ExpenseCategory? Category { get; set; }
    public string Vendor { get; set; } = string.Empty;
    public decimal? Amount { get; set; }
    public string Notes { get; set; } = string.Empty;
    public string WarningMessage { get; set; } = string.Empty;
    public string ErrorMessage { get; set; } = string.Empty;
    public List<string> ErrorCodes { get; set; } = new();
}

public class ExpenseImportResult
{
    public int ImportedCount { get; set; }
}

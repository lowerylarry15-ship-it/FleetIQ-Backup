using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class ExpenseCsvImportService(IDbContextFactory<AppDbContext> dbFactory)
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

    public async Task<ExpenseImportPreview> BuildPreviewAsync(string csvContent)
    {
        var preview = new ExpenseImportPreview();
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
        var existingExpenses = await db.Expenses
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
            var row = new ExpenseImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = GetValue(values, headerIndex, "Vehicle"),
                Vendor = GetValue(values, headerIndex, "Vendor"),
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

            if (!TryParseRequiredDate(GetValue(values, headerIndex, "Date"), out var date))
            {
                errors.Add("Date is required and must be a valid date.");
            }
            else
            {
                row.Date = date;
            }

            var categoryRaw = GetValue(values, headerIndex, "Category");
            if (!TryParseExpenseCategory(categoryRaw, out var category))
            {
                errors.Add("Category is required and must be a valid ExpenseCategory value.");
            }
            else
            {
                row.Category = category;
            }

            if (!TryParsePositiveDecimal(GetValue(values, headerIndex, "Amount"), out var amount))
            {
                errors.Add("Amount is required and must be greater than 0.");
            }
            else
            {
                row.Amount = amount;
            }

            if (errors.Count == 0)
            {
                if (IsPossibleDuplicate(row, existingExpenses))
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
        preview.TotalEstimatedAmount = preview.ValidRows.Sum(r => r.Amount ?? 0m);

        return preview;
    }

    public async Task<ExpenseImportResult> ImportValidRowsAsync(List<ExpenseImportRow> validRows)
    {
        if (validRows.Count == 0)
        {
            return new ExpenseImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync();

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
        }

        var importedCount = await db.SaveChangesAsync();
        return new ExpenseImportResult { ImportedCount = importedCount };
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

        var normalized = Normalize(value);
        foreach (var option in Enum.GetValues<ExpenseCategory>())
        {
            if (Normalize(option.ToString()) == normalized)
            {
                parsed = option;
                return true;
            }
        }

        return false;
    }

    private static bool IsPossibleDuplicate(ExpenseImportRow row, IReadOnlyList<Expense> existingExpenses)
    {
        if (!row.MatchedVehicleId.HasValue || !row.Date.HasValue || !row.Category.HasValue || !row.Amount.HasValue)
        {
            return false;
        }

        foreach (var expense in existingExpenses)
        {
            if (expense.VehicleId != row.MatchedVehicleId.Value ||
                expense.Date.Date != row.Date.Value.Date ||
                expense.Category != row.Category.Value ||
                expense.Amount != row.Amount.Value)
            {
                continue;
            }

            if (!string.IsNullOrWhiteSpace(row.Vendor) &&
                !string.Equals(expense.Vendor?.Trim(), row.Vendor.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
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
}

public class ExpenseImportResult
{
    public int ImportedCount { get; set; }
}

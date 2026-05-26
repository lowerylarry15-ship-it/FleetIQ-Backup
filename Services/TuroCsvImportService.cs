using System.Globalization;
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class TuroCsvImportService(IDbContextFactory<AppDbContext> dbFactory)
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

    public async Task<TuroTripImportPreview> BuildPreviewAsync(string csvContent)
    {
        var preview = new TuroTripImportPreview();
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
        var existingTrips = await db.Trips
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
            var row = new TuroTripImportRow
            {
                RowNumber = rowNumber,
                SourceVehicle = GetValue(values, headerIndex, "Vehicle")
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

            if (!TryParseRequiredDate(GetValue(values, headerIndex, "BookingDate"), out var bookingDate))
            {
                errors.Add("BookingDate is required and must be a valid date.");
            }
            else
            {
                row.BookingDate = bookingDate;
            }

            if (!TryParseRequiredDate(GetValue(values, headerIndex, "TripStartDate"), out var tripStartDate))
            {
                errors.Add("TripStartDate is required and must be a valid date.");
            }
            else
            {
                row.TripStartDate = tripStartDate;
            }

            if (!TryParseRequiredDate(GetValue(values, headerIndex, "TripEndDate"), out var tripEndDate))
            {
                errors.Add("TripEndDate is required and must be a valid date.");
            }
            else
            {
                row.TripEndDate = tripEndDate;
            }

            if (row.TripStartDate.HasValue && row.TripEndDate.HasValue && row.TripEndDate.Value.Date < row.TripStartDate.Value.Date)
            {
                errors.Add("TripEndDate cannot be before TripStartDate.");
            }

            if (!TryParseNonNegativeDecimal(GetValue(values, headerIndex, "GrossTripPrice"), out var grossTripPrice))
            {
                errors.Add("GrossTripPrice must be a valid non-negative amount.");
            }
            else
            {
                row.GrossTripPrice = grossTripPrice;
            }

            if (!TryParseNonNegativeDecimal(GetValue(values, headerIndex, "TuroPayout"), out var turoPayout))
            {
                errors.Add("TuroPayout must be a valid non-negative amount.");
            }
            else
            {
                row.TuroPayout = turoPayout;
            }

            if (!TryParseNonNegativeDecimal(GetValue(values, headerIndex, "Reimbursements"), out var reimbursements))
            {
                errors.Add("Reimbursements must be a valid non-negative amount.");
            }
            else
            {
                row.Reimbursements = reimbursements;
            }

            if (!TryParseNonNegativeInt(GetValue(values, headerIndex, "MilesDriven"), out var milesDriven))
            {
                errors.Add("MilesDriven must be a valid non-negative whole number.");
            }
            else
            {
                row.MilesDriven = milesDriven;
            }

            if (!TryParseBool(GetValue(values, headerIndex, "DeliveryEnabled"), out var deliveryEnabled))
            {
                errors.Add("DeliveryEnabled must be true/false, yes/no, or 1/0.");
            }
            else
            {
                row.DeliveryEnabled = deliveryEnabled;
            }

            if (!TryParseBool(GetValue(values, headerIndex, "AirportDeliveryEnabled"), out var airportDeliveryEnabled))
            {
                errors.Add("AirportDeliveryEnabled must be true/false, yes/no, or 1/0.");
            }
            else
            {
                row.AirportDeliveryEnabled = airportDeliveryEnabled;
            }

            row.GuestNotes = GetValue(values, headerIndex, "GuestNotes");

            if (errors.Count == 0)
            {
                if (IsPossibleDuplicate(row, existingTrips))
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
        preview.TotalEstimatedPayout = preview.ValidRows.Sum(r => r.TuroPayout ?? 0m);

        return preview;
    }

    public async Task<TuroTripImportResult> ImportValidRowsAsync(List<TuroTripImportRow> validRows)
    {
        if (validRows.Count == 0)
        {
            return new TuroTripImportResult { ImportedCount = 0 };
        }

        await using var db = await dbFactory.CreateDbContextAsync();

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
        }

        var importedCount = await db.SaveChangesAsync();
        return new TuroTripImportResult { ImportedCount = importedCount };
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

    private static bool IsPossibleDuplicate(TuroTripImportRow row, IReadOnlyList<Trip> existingTrips)
    {
        if (!row.MatchedVehicleId.HasValue || !row.TripStartDate.HasValue || !row.TripEndDate.HasValue || !row.TuroPayout.HasValue)
        {
            return false;
        }

        foreach (var trip in existingTrips)
        {
            if (trip.VehicleId != row.MatchedVehicleId.Value)
            {
                continue;
            }

            if (trip.StartDate.Date != row.TripStartDate.Value.Date ||
                trip.EndDate.Date != row.TripEndDate.Value.Date ||
                trip.TuroPayout != row.TuroPayout.Value)
            {
                continue;
            }

            if (row.MilesDriven.HasValue && trip.MilesDriven != row.MilesDriven.Value)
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
}

public class TuroTripImportResult
{
    public int ImportedCount { get; set; }
}

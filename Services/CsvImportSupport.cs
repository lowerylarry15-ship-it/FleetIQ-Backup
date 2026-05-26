using System.Text;
using FleetIQ.Models;

namespace FleetIQ.Services;

public static class CsvImportSupport
{
    public static string[] SplitLines(string csvContent)
    {
        return csvContent
            .Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace('\r', '\n')
            .Split('\n');
    }

    public static Dictionary<string, int> BuildHeaderIndex(List<string> headers)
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

    public static string GetValue(IReadOnlyList<string> values, IReadOnlyDictionary<string, int> headerIndex, string key)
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

    public static string Normalize(string value)
    {
        return new string(value
            .Trim()
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray());
    }

    public static List<string> ParseCsvLine(string line)
    {
        var values = new List<string>();
        var current = new StringBuilder();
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

    public static VehicleLookup BuildVehicleLookup(IEnumerable<Vehicle> vehicles)
    {
        var vehicleList = vehicles.ToList();

        var byDisplayName = vehicleList
            .GroupBy(v => Normalize($"{v.Year} {v.Make} {v.Model}"))
            .ToDictionary(g => g.Key, g => g.First());

        var byLicense = vehicleList
            .Where(v => !string.IsNullOrWhiteSpace(v.LicensePlate))
            .GroupBy(v => Normalize(v.LicensePlate))
            .ToDictionary(g => g.Key, g => g.First());

        var byVin = vehicleList
            .Where(v => !string.IsNullOrWhiteSpace(v.Vin))
            .GroupBy(v => Normalize(v.Vin))
            .ToDictionary(g => g.Key, g => g.First());

        return new VehicleLookup(byDisplayName, byLicense, byVin);
    }

    public static string BuildErrorMessage(List<ImportRowError> errors)
    {
        return string.Join(" ", errors.Select(e => $"{e.Code}: {e.Message}"));
    }
}

public sealed class VehicleLookup(
    IReadOnlyDictionary<string, Vehicle> byDisplayName,
    IReadOnlyDictionary<string, Vehicle> byLicense,
    IReadOnlyDictionary<string, Vehicle> byVin)
{
    public Vehicle? FindVehicle(string rawValue)
    {
        var normalized = CsvImportSupport.Normalize(rawValue);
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
}

public enum ImportErrorCode
{
    MissingRequiredValue,
    InvalidDate,
    InvalidNumber,
    InvalidEnumValue,
    InvalidBoolean,
    UnmatchedVehicle,
    InvalidDateRange
}

public sealed class ImportRowError(ImportErrorCode code, string message)
{
    public string Code { get; } = code.ToString().ToUpperInvariant();
    public string Message { get; } = message;
}

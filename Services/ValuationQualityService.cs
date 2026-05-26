using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class ValuationQualityService(IDbContextFactory<AppDbContext> dbFactory)
{
    private const int SnapshotStaleDays = 90;
    private const int MileageDifferenceWarningThreshold = 5000;

    public async Task<List<VehicleValuationQualityResult>> GetFleetValuationQualityAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var vehicles = await db.Vehicles
            .Include(v => v.ValueSnapshots)
                .ThenInclude(s => s.MarketComps)
            .AsSplitQuery()
            .AsNoTracking()
            .OrderBy(v => v.Make)
            .ThenBy(v => v.Model)
            .ToListAsync();

        return vehicles.Select(BuildQualityResult).ToList();
    }

    public async Task<VehicleValuationQualityResult?> GetVehicleValuationQualityAsync(int vehicleId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var vehicle = await db.Vehicles
            .Include(v => v.ValueSnapshots)
                .ThenInclude(s => s.MarketComps)
            .AsSplitQuery()
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == vehicleId);

        return vehicle is null ? null : BuildQualityResult(vehicle);
    }

    private static VehicleValuationQualityResult BuildQualityResult(Vehicle vehicle)
    {
        var result = new VehicleValuationQualityResult
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}"
        };

        var latestSnapshot = vehicle.ValueSnapshots
            .OrderByDescending(v => v.SnapshotDate)
            .FirstOrDefault();

        var hasMarketComps = vehicle.ValueSnapshots.Any(v => v.MarketComps.Any());
        result.HasMarketComps = hasMarketComps;

        if (latestSnapshot is null)
        {
            result.Issues.Add(new ValuationQualityIssue(
                "NO_VALUE_SNAPSHOT",
                ValuationQualityLevel.Critical,
                "No value snapshot exists."));

            if (!hasMarketComps)
            {
                result.Issues.Add(new ValuationQualityIssue(
                    "NO_MARKET_COMPS",
                    ValuationQualityLevel.Warning,
                    "Vehicle has no market comps."));
            }

            result.Status = ValuationQualityLevel.Critical;
            return result;
        }

        result.LatestSnapshotDate = latestSnapshot.SnapshotDate;
        result.LatestValueSource = latestSnapshot.ValueSource;
        result.LatestSourceDate = latestSnapshot.SourceDate;
        result.LatestConfidenceLevel = latestSnapshot.ConfidenceLevel;

        var daysOld = DateOnly.FromDateTime(DateTime.Today).DayNumber - latestSnapshot.SnapshotDate.DayNumber;
        if (daysOld > SnapshotStaleDays)
        {
            result.Issues.Add(new ValuationQualityIssue(
                "STALE_SNAPSHOT",
                ValuationQualityLevel.Warning,
                $"Latest value snapshot is older than {SnapshotStaleDays} days."));
        }

        if (string.IsNullOrWhiteSpace(latestSnapshot.ValueSource))
        {
            result.Issues.Add(new ValuationQualityIssue(
                "MISSING_VALUE_SOURCE",
                ValuationQualityLevel.Warning,
                "Latest value snapshot has no value source."));
        }

        if (!latestSnapshot.SourceDate.HasValue)
        {
            result.Issues.Add(new ValuationQualityIssue(
                "MISSING_SOURCE_DATE",
                ValuationQualityLevel.Warning,
                "Latest value snapshot has no source date."));
        }

        if (string.IsNullOrWhiteSpace(latestSnapshot.ConfidenceLevel))
        {
            result.Issues.Add(new ValuationQualityIssue(
                "MISSING_CONFIDENCE",
                ValuationQualityLevel.Warning,
                "Latest value snapshot has no confidence level."));
        }

        if (!hasMarketComps)
        {
            result.Issues.Add(new ValuationQualityIssue(
                "NO_MARKET_COMPS",
                ValuationQualityLevel.Warning,
                "Vehicle has no market comps."));
        }

        var valuationMileage = latestSnapshot.SourceMileage ?? latestSnapshot.Mileage;
        var mileageDifference = Math.Abs(vehicle.CurrentMileage - valuationMileage);
        result.ValuationMileage = valuationMileage;
        result.MileageDifference = mileageDifference;

        if (mileageDifference > MileageDifferenceWarningThreshold)
        {
            result.Issues.Add(new ValuationQualityIssue(
                "MILEAGE_MISMATCH",
                ValuationQualityLevel.Warning,
                $"Latest valuation mileage differs by more than {MileageDifferenceWarningThreshold:N0} miles."));
        }

        result.Status = ResolveStatus(result.Issues);
        return result;
    }

    private static ValuationQualityLevel ResolveStatus(List<ValuationQualityIssue> issues)
    {
        if (issues.Any(i => i.Level == ValuationQualityLevel.Critical))
        {
            return ValuationQualityLevel.Critical;
        }

        if (issues.Any(i => i.Level == ValuationQualityLevel.Warning))
        {
            return ValuationQualityLevel.Warning;
        }

        return ValuationQualityLevel.Good;
    }
}

public enum ValuationQualityLevel
{
    Good,
    Warning,
    Critical
}

public sealed record ValuationQualityIssue(string Code, ValuationQualityLevel Level, string Message);

public class VehicleValuationQualityResult
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public ValuationQualityLevel Status { get; set; } = ValuationQualityLevel.Good;
    public DateOnly? LatestSnapshotDate { get; set; }
    public string? LatestValueSource { get; set; }
    public DateOnly? LatestSourceDate { get; set; }
    public string? LatestConfidenceLevel { get; set; }
    public int? ValuationMileage { get; set; }
    public int? MileageDifference { get; set; }
    public bool HasMarketComps { get; set; }
    public List<ValuationQualityIssue> Issues { get; set; } = new();

    public bool HasStaleOrMissingValuation => Issues.Any(i => i.Code is "NO_VALUE_SNAPSHOT" or "STALE_SNAPSHOT");
}
using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class DataQualityService(IDbContextFactory<AppDbContext> dbFactory, AppSettingsService appSettingsService)
{
    public async Task<DataQualityReport> GetReportAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var settings = await appSettingsService.GetSettingsAsync();

        var vehicles = await db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.MaintenanceRecords)
            .Include(v => v.ValueSnapshots)
            .Include(v => v.ListingSettingSnapshots)
            .AsSplitQuery()
            .AsNoTracking()
            .OrderBy(v => v.Make)
            .ThenBy(v => v.Model)
            .ToListAsync();

        var today = DateOnly.FromDateTime(DateTime.Today);
        var rows = vehicles.Select(v => BuildVehicleRow(v, today)).ToList();

        var totalVehicles = rows.Count;
        var vehiclesReady = rows.Count(r => r.Status == DataQualityLevel.Good);
        var needingAttention = rows.Count(r => r.Status != DataQualityLevel.Good);
        var criticalIssues = rows.Sum(r => r.CriticalIssueCount);

        var report = new DataQualityReport
        {
            TotalVehiclesChecked = totalVehicles,
            VehiclesReadyForReliableAnalysis = vehiclesReady,
            VehiclesNeedingAttention = needingAttention,
            CriticalIssues = criticalIssues,
            VehicleRows = rows
        };

        report.Recommendations = BuildRecommendations(report, settings);
        return report;
    }

    private static VehicleDataQualityRow BuildVehicleRow(Vehicle vehicle, DateOnly today)
    {
        var issues = new List<VehicleDataIssue>();

        AddIssue(issues, "Missing VIN", string.IsNullOrWhiteSpace(vehicle.Vin), DataQualityLevel.Warning, "VIN is missing.");
        AddIssue(issues, "Missing license plate", string.IsNullOrWhiteSpace(vehicle.LicensePlate), DataQualityLevel.Warning, "License plate is missing.");
        AddIssue(issues, "Missing purchase price", vehicle.PurchasePrice <= 0m, DataQualityLevel.Critical, "Purchase price is missing or zero.");
        AddIssue(issues, "Missing monthly payment", vehicle.MonthlyPayment <= 0m, DataQualityLevel.Critical, "Monthly payment is missing or zero.");
        AddIssue(issues, "Missing insurance monthly cost", vehicle.InsuranceMonthly <= 0m, DataQualityLevel.Critical, "Insurance monthly cost is missing or zero.");
        AddIssue(issues, "Missing current mileage", vehicle.CurrentMileage <= 0, DataQualityLevel.Warning, "Current mileage is missing or zero.");
        AddIssue(issues, "Missing value/depreciation snapshot", !vehicle.ValueSnapshots.Any(), DataQualityLevel.Warning, "No value snapshot found.");
        AddIssue(issues, "Missing listing settings snapshot", !vehicle.ListingSettingSnapshots.Any(), DataQualityLevel.Warning, "No listing settings snapshot found.");
        AddIssue(issues, "No trips recorded", !vehicle.Trips.Any(), DataQualityLevel.Warning, "No trips recorded yet.");
        AddIssue(issues, "No expenses recorded", !vehicle.Expenses.Any(), DataQualityLevel.Warning, "No expenses recorded yet.");
        AddIssue(issues, "No maintenance records", !vehicle.MaintenanceRecords.Any(), DataQualityLevel.Warning, "No maintenance records found.");

        AddIssue(
            issues,
            "Registration expiration missing or expired",
            !vehicle.RegistrationExpiration.HasValue,
            DataQualityLevel.Warning,
            "Registration expiration date is missing.");

        AddIssue(
            issues,
            "Registration expiration missing or expired",
            vehicle.RegistrationExpiration.HasValue && vehicle.RegistrationExpiration.Value < today,
            DataQualityLevel.Critical,
            $"Registration expired on {vehicle.RegistrationExpiration:yyyy-MM-dd}.");

        AddIssue(
            issues,
            "Inspection expiration missing or expired",
            !vehicle.InspectionExpiration.HasValue,
            DataQualityLevel.Warning,
            "Inspection expiration date is missing.");

        AddIssue(
            issues,
            "Inspection expiration missing or expired",
            vehicle.InspectionExpiration.HasValue && vehicle.InspectionExpiration.Value < today,
            DataQualityLevel.Critical,
            $"Inspection expired on {vehicle.InspectionExpiration:yyyy-MM-dd}.");

        var status = DataQualityLevel.Good;
        if (issues.Any(i => i.Level == DataQualityLevel.Critical))
        {
            status = DataQualityLevel.Critical;
        }
        else if (issues.Any(i => i.Level == DataQualityLevel.Warning))
        {
            status = DataQualityLevel.Warning;
        }

        return new VehicleDataQualityRow
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            Status = status,
            WarningIssueCount = issues.Count(i => i.Level == DataQualityLevel.Warning),
            CriticalIssueCount = issues.Count(i => i.Level == DataQualityLevel.Critical),
            Issues = issues
        };
    }

    private static void AddIssue(List<VehicleDataIssue> issues, string checkName, bool shouldAdd, DataQualityLevel level, string details)
    {
        if (!shouldAdd)
        {
            return;
        }

        issues.Add(new VehicleDataIssue
        {
            CheckName = checkName,
            Level = level,
            Details = details
        });
    }

    private static DataQualityRecommendations BuildRecommendations(DataQualityReport report, AppSetting settings)
    {
        var criticalItems = report.VehicleRows
            .SelectMany(r => r.Issues.Where(i => i.Level == DataQualityLevel.Critical))
            .GroupBy(i => i.CheckName)
            .Select(g => new { CheckName = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count)
            .ToList();

        var firstFix = criticalItems.Count > 0
            ? $"Fix critical items first. Highest impact: {criticalItems[0].CheckName} ({criticalItems[0].Count} vehicle(s))."
            : "No critical blockers detected. Address warning-level setup gaps to improve analytics confidence.";

        var setupVehicles = report.VehicleRows
            .Where(r => r.Status != DataQualityLevel.Good)
            .Select(r => r.VehicleName)
            .ToList();

        var setupNeeded = setupVehicles.Count == 0
            ? "All vehicles are setup-complete based on current checklist rules."
            : string.Join(", ", setupVehicles.Take(6)) + (setupVehicles.Count > 6 ? " (and more)." : ".");

        var reliability = $"Before Profit Intelligence is reliable, each vehicle should have purchase price, monthly payment, insurance, current mileage, at least one value snapshot, at least one listing settings snapshot, and baseline trips/expenses. Due-soon maintenance is currently evaluated at {settings.MaintenanceDueSoonMileageThreshold} miles or {settings.MaintenanceDueSoonDaysThreshold} days from due date.";

        return new DataQualityRecommendations
        {
            WhatToFixFirst = firstFix,
            VehiclesNeedingSetup = setupNeeded,
            ProfitIntelligenceDataRequirements = reliability
        };
    }
}

public class DataQualityReport
{
    public int TotalVehiclesChecked { get; set; }
    public int VehiclesReadyForReliableAnalysis { get; set; }
    public int VehiclesNeedingAttention { get; set; }
    public int CriticalIssues { get; set; }
    public List<VehicleDataQualityRow> VehicleRows { get; set; } = new();
    public DataQualityRecommendations Recommendations { get; set; } = new();
}

public class VehicleDataQualityRow
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public DataQualityLevel Status { get; set; }
    public int WarningIssueCount { get; set; }
    public int CriticalIssueCount { get; set; }
    public List<VehicleDataIssue> Issues { get; set; } = new();
}

public class VehicleDataIssue
{
    public string CheckName { get; set; } = string.Empty;
    public DataQualityLevel Level { get; set; }
    public string Details { get; set; } = string.Empty;
}

public class DataQualityRecommendations
{
    public string WhatToFixFirst { get; set; } = string.Empty;
    public string VehiclesNeedingSetup { get; set; } = string.Empty;
    public string ProfitIntelligenceDataRequirements { get; set; } = string.Empty;
}

public enum DataQualityLevel
{
    Good,
    Warning,
    Critical
}

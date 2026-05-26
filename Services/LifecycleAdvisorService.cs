using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class LifecycleAdvisorService(IDbContextFactory<AppDbContext> dbFactory, AppSettingsService appSettingsService, VehicleImageService vehicleImageService)
{
    public async Task<List<LifecycleAdvisorRow>> GetLifecycleRowsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var settings = await appSettingsService.GetSettingsAsync();

        var vehicles = await db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.MaintenanceRecords)
            .Include(v => v.ValueSnapshots)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync();

        return vehicles
            .Select(v => BuildRow(v, settings, vehicleImageService))
            .OrderByDescending(r => r.TrueProfit)
            .ToList();
    }

    private static LifecycleAdvisorRow BuildRow(Vehicle vehicle, AppSetting settings, VehicleImageService vehicleImageService)
    {
        var totalTuroPayout = vehicle.Trips.Sum(t => t.TuroPayout);
        var totalIncome = vehicle.Trips.Sum(t => t.TotalIncome);
        var tripMiles = vehicle.Trips.Sum(t => t.MilesDriven);
        var totalTrips = vehicle.Trips.Count;

        // Assumption: reserves are included as operating costs in lifecycle profitability.
        var expenseActual = vehicle.Expenses.Sum(e => e.Amount);
        var repairReserve = tripMiles * settings.DefaultRepairReservePerMile;
        var cleaningReserve = totalTrips * settings.DefaultCleaningCostPerTrip;
        var totalExpenses = expenseActual + repairReserve + cleaningReserve;

        var latestSnapshot = vehicle.ValueSnapshots
            .OrderByDescending(v => v.SnapshotDate)
            .FirstOrDefault();

        var latestMarketValue = GetLatestMarketValue(latestSnapshot);
        // Assumption: when no market snapshot exists, depreciation falls back to configured per-mile rate.
        var estimatedDepreciation = EstimateTotalDepreciation(vehicle, latestMarketValue, tripMiles, settings.DefaultDepreciationPerMile);
        var monthlyDepreciation = EstimateMonthlyDepreciation(vehicle, estimatedDepreciation);

        var monthsOwned = Math.Max(1, ((DateTime.Today.Year - vehicle.PurchaseDate.Year) * 12) + DateTime.Today.Month - vehicle.PurchaseDate.Month + 1);
        var fixedCostsToDate = EstimateAllocatedFixedCosts(vehicle, totalTrips, tripMiles, monthsOwned, settings);

        var trueProfit = totalIncome - totalExpenses - fixedCostsToDate - estimatedDepreciation;
        var profitPerMile = tripMiles > 0 ? trueProfit / tripMiles : 0m;

        var maintenanceStatus = GetWorstMaintenanceStatus(vehicle, settings.MaintenanceDueSoonMileageThreshold, settings.MaintenanceDueSoonDaysThreshold);
        var maintenanceRisk = GetMaintenanceRiskLabel(maintenanceStatus);

        var loanBalance = (decimal?)null;
        var equity = latestMarketValue - (loanBalance ?? 0m);

        var recent = CalculatePeriodProfit(vehicle, DateTime.Today.AddDays(-30), DateTime.Today, monthlyDepreciation, settings);
        var previous = CalculatePeriodProfit(vehicle, DateTime.Today.AddDays(-60), DateTime.Today.AddDays(-30), monthlyDepreciation, settings);
        var profitDeclining = previous > 0m && recent < previous * 0.8m;

        var utilization = CalculateRecentUtilization(vehicle, 30);

        var recommendation = GetRecommendation(
            trueProfit,
            maintenanceStatus,
            estimatedDepreciation,
            totalTuroPayout,
            latestMarketValue,
            vehicle.PurchasePrice,
            profitDeclining,
            utilization);

        return new LifecycleAdvisorRow
        {
            PreferredCurrencySymbol = settings.PreferredCurrencySymbol,
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            VehicleImagePath = vehicleImageService.GetVehicleImagePath(vehicle),
            CurrentMileage = vehicle.CurrentMileage,
            TotalTuroPayout = totalTuroPayout,
            TotalExpenses = totalExpenses,
            EstimatedDepreciation = estimatedDepreciation,
            TrueProfit = trueProfit,
            ProfitPerMile = profitPerMile,
            LatestMarketValue = latestMarketValue,
            LoanBalance = loanBalance,
            EstimatedEquity = equity,
            MaintenanceRisk = maintenanceRisk,
            Recommendation = recommendation,
            UtilizationRate = utilization
        };
    }

    private static decimal GetLatestMarketValue(VehicleValueSnapshot? latestSnapshot)
    {
        if (latestSnapshot is null)
        {
            return 0m;
        }

        if (latestSnapshot.TradeInValue > 0m && latestSnapshot.PrivatePartyValue > 0m)
        {
            return Math.Round((latestSnapshot.TradeInValue + latestSnapshot.PrivatePartyValue) / 2m, 2);
        }

        return latestSnapshot.TradeInValue > 0m ? latestSnapshot.TradeInValue : latestSnapshot.PrivatePartyValue;
    }

    private static decimal EstimateTotalDepreciation(Vehicle vehicle, decimal latestMarketValue, int tripMiles, decimal defaultDepreciationPerMile)
    {
        if (vehicle.PurchasePrice > 0m && latestMarketValue > 0m)
        {
            return Math.Max(0m, vehicle.PurchasePrice - latestMarketValue);
        }

        return Math.Round(tripMiles * defaultDepreciationPerMile, 2);
    }

    private static decimal EstimateMonthlyDepreciation(Vehicle vehicle, decimal totalDepreciation)
    {
        var monthsOwned = Math.Max(1, ((DateTime.Today.Year - vehicle.PurchaseDate.Year) * 12) + DateTime.Today.Month - vehicle.PurchaseDate.Month + 1);
        return Math.Round(totalDepreciation / monthsOwned, 2);
    }

    private static MaintenanceStatus GetWorstMaintenanceStatus(Vehicle vehicle, int dueSoonMileageThreshold, int dueSoonDaysThreshold)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var statuses = vehicle.MaintenanceRecords
            .Select(m => GetMaintenanceStatus(m, vehicle.CurrentMileage, today, dueSoonMileageThreshold, dueSoonDaysThreshold))
            .ToList();

        if (statuses.Contains(MaintenanceStatus.Overdue))
        {
            return MaintenanceStatus.Overdue;
        }

        if (statuses.Contains(MaintenanceStatus.DueSoon))
        {
            return MaintenanceStatus.DueSoon;
        }

        return MaintenanceStatus.Good;
    }

    private static MaintenanceStatus GetMaintenanceStatus(
        MaintenanceRecord record,
        int currentMileage,
        DateOnly today,
        int dueSoonMileageThreshold,
        int dueSoonDaysThreshold)
    {
        var overdueByMileage = record.NextDueMileage.HasValue && currentMileage >= record.NextDueMileage.Value;
        var overdueByDate = record.NextDueDate.HasValue && today >= record.NextDueDate.Value;

        if (overdueByMileage || overdueByDate)
        {
            return MaintenanceStatus.Overdue;
        }

        var dueSoonByMileage = record.NextDueMileage.HasValue
            && currentMileage >= record.NextDueMileage.Value - dueSoonMileageThreshold;

        var dueSoonByDate = record.NextDueDate.HasValue
            && today >= record.NextDueDate.Value.AddDays(-dueSoonDaysThreshold);

        if (dueSoonByMileage || dueSoonByDate)
        {
            return MaintenanceStatus.DueSoon;
        }

        return MaintenanceStatus.Good;
    }

    private static string GetMaintenanceRiskLabel(MaintenanceStatus status)
    {
        return status switch
        {
            MaintenanceStatus.Overdue => "High",
            MaintenanceStatus.DueSoon => "Due Soon",
            _ => "Low"
        };
    }

    private static decimal CalculatePeriodProfit(Vehicle vehicle, DateTime periodStart, DateTime periodEnd, decimal monthlyDepreciation, AppSetting settings)
    {
        var periodTrips = vehicle.Trips
            .Where(t => t.StartDate >= periodStart && t.StartDate < periodEnd)
            .ToList();

        var periodIncome = periodTrips.Sum(t => t.TotalIncome);

        var periodExpenses = vehicle.Expenses
            .Where(e => e.Date >= periodStart && e.Date < periodEnd)
            .Sum(e => e.Amount);

        var periodMiles = periodTrips.Sum(t => t.MilesDriven);
        var repairReserve = periodMiles * settings.DefaultRepairReservePerMile;
        var cleaningReserve = periodTrips.Count * settings.DefaultCleaningCostPerTrip;

        var days = Math.Max(1, (periodEnd.Date - periodStart.Date).Days);
        var periodMonths = Math.Max(1, (int)Math.Round(days / 30m, MidpointRounding.AwayFromZero));
        var fixedCosts = EstimateAllocatedFixedCosts(vehicle, periodTrips.Count, periodMiles, periodMonths, settings);

        return periodIncome - periodExpenses - repairReserve - cleaningReserve - fixedCosts - monthlyDepreciation;
    }

    private static decimal EstimateAllocatedFixedCosts(Vehicle vehicle, int tripCount, int milesDriven, int periodMonths, AppSetting settings)
    {
        var insuranceMultiplier = GetAllocationMultiplier(settings.DefaultMonthlyInsuranceAllocationMethod, tripCount, milesDriven);
        var paymentMultiplier = GetAllocationMultiplier(settings.DefaultMonthlyPaymentAllocationMethod, tripCount, milesDriven);

        var insuranceCost = vehicle.InsuranceMonthly * periodMonths * insuranceMultiplier;
        var paymentCost = vehicle.MonthlyPayment * periodMonths * paymentMultiplier;
        return insuranceCost + paymentCost;
    }

    private static decimal GetAllocationMultiplier(string method, int tripCount, int milesDriven)
    {
        var normalized = (method ?? string.Empty).Trim().ToLowerInvariant();

        return normalized switch
        {
            "per trip" => tripCount > 0 ? 1m : 0m,
            "per mile" => milesDriven > 0 ? 1m : 0m,
            "even split" => 1m,
            _ => 1m
        };
    }

    private static decimal CalculateRecentUtilization(Vehicle vehicle, int days)
    {
        var start = DateTime.Today.AddDays(-days);
        var tripDays = vehicle.Trips
            .Where(t => t.StartDate >= start)
            .Sum(t => t.TripDays);

        return days > 0 ? Math.Round((decimal)tripDays / days, 2) : 0m;
    }

    private static string GetRecommendation(
        decimal trueProfit,
        MaintenanceStatus maintenanceStatus,
        decimal estimatedDepreciation,
        decimal totalTuroPayout,
        decimal latestMarketValue,
        decimal purchasePrice,
        bool profitDeclining,
        decimal utilization)
    {
        var depreciationHigh = totalTuroPayout > 0m
            ? estimatedDepreciation >= totalTuroPayout * 0.35m
            : estimatedDepreciation > 6000m;

        var marketValueStrong = purchasePrice > 0m && latestMarketValue >= purchasePrice * 0.75m;
        var lowOrNegativeProfit = trueProfit <= 500m;
        var strongTrueProfit = trueProfit >= 2500m;
        var highUtilization = utilization >= 0.65m;

        if (strongTrueProfit && highUtilization)
        {
            return "Consider buying similar vehicle";
        }

        if (lowOrNegativeProfit && depreciationHigh)
        {
            return "Review for replacement";
        }

        if (marketValueStrong && profitDeclining)
        {
            return "Consider selling";
        }

        if (trueProfit > 0m && maintenanceStatus == MaintenanceStatus.Good)
        {
            return "Keep";
        }

        if (trueProfit > 0m && maintenanceStatus == MaintenanceStatus.DueSoon)
        {
            return "Keep, but service soon";
        }

        if (maintenanceStatus == MaintenanceStatus.Overdue)
        {
            return "Service immediately, then reassess";
        }

        return "Monitor";
    }
}

public class LifecycleAdvisorRow
{
    public string PreferredCurrencySymbol { get; set; } = "$";
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public string VehicleImagePath { get; set; } = "/images/vehicles/default-vehicle.svg";
    public int CurrentMileage { get; set; }
    public decimal TotalTuroPayout { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal EstimatedDepreciation { get; set; }
    public decimal TrueProfit { get; set; }
    public decimal ProfitPerMile { get; set; }
    public decimal LatestMarketValue { get; set; }
    public decimal? LoanBalance { get; set; }
    public decimal EstimatedEquity { get; set; }
    public string MaintenanceRisk { get; set; } = "Low";
    public string Recommendation { get; set; } = "Monitor";
    public decimal UtilizationRate { get; set; }
}

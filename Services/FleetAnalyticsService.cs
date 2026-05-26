using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class FleetAnalyticsService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<DashboardSummary> GetDashboardSummaryAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var vehicles = await LoadVehicles(db, cancellationToken);
        var scorecards = vehicles.Select(BuildScorecard).ToList();

        return new DashboardSummary
        {
            TotalRevenue = scorecards.Sum(v => v.MonthlyRevenue),
            TotalExpenses = scorecards.Sum(v => v.MonthlyExpenses),
            TotalDepreciation = scorecards.Sum(v => v.EstimatedMonthlyDepreciation),
            TrueProfit = scorecards.Sum(v => v.TrueMonthlyProfit),
            ActiveVehicleCount = vehicles.Count(v => v.Status == VehicleStatus.Active),
            MaintenanceDueCount = scorecards.Count(v => v.MaintenanceStatus is MaintenanceStatus.DueSoon or MaintenanceStatus.Overdue),
            BestVehicleName = scorecards.OrderByDescending(v => v.TrueMonthlyProfit).FirstOrDefault()?.VehicleName ?? "N/A",
            WorstVehicleName = scorecards.OrderBy(v => v.TrueMonthlyProfit).FirstOrDefault()?.VehicleName ?? "N/A"
        };
    }

    public async Task<List<VehicleScorecard>> GetVehicleScorecardsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var vehicles = await LoadVehicles(db, cancellationToken);
        return vehicles.Select(BuildScorecard).OrderByDescending(v => v.TrueMonthlyProfit).ToList();
    }

    private static Task<List<Vehicle>> LoadVehicles(AppDbContext db, CancellationToken cancellationToken)
    {
        return db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.MaintenanceRecords)
            .Include(v => v.ListingSettingSnapshots)
            .Include(v => v.ValueSnapshots)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync(cancellationToken);
    }

    private static VehicleScorecard BuildScorecard(Vehicle vehicle)
    {
        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var nextMonth = monthStart.AddMonths(1);
        var currentMonthTrips = vehicle.Trips.Where(t => t.StartDate >= monthStart && t.StartDate < nextMonth).ToList();
        var currentMonthExpenses = vehicle.Expenses.Where(e => e.Date >= monthStart && e.Date < nextMonth).ToList();

        var revenue = currentMonthTrips.Sum(t => t.TotalIncome);
        var tripMiles = currentMonthTrips.Sum(t => t.MilesDriven);
        var expenses = currentMonthExpenses.Sum(e => e.Amount);
        var depreciation = EstimateMonthlyDepreciation(vehicle);
        var fixedCosts = vehicle.MonthlyPayment + vehicle.InsuranceMonthly;
        var trueProfit = revenue - expenses - fixedCosts - depreciation;
        var profitPerMile = tripMiles > 0 ? trueProfit / tripMiles : 0;
        var maintenanceStatus = GetWorstMaintenanceStatus(vehicle);
        var latestListingSnapshot = vehicle.ListingSettingSnapshots
            .OrderByDescending(s => s.SnapshotDate)
            .FirstOrDefault();

        return new VehicleScorecard
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            Status = vehicle.Status,
            CurrentMileage = vehicle.CurrentMileage,
            MonthlyRevenue = revenue,
            MonthlyExpenses = expenses,
            FixedCosts = fixedCosts,
            EstimatedMonthlyDepreciation = depreciation,
            TrueMonthlyProfit = trueProfit,
            TripMiles = tripMiles,
            ProfitPerMile = profitPerMile,
            MaintenanceStatus = maintenanceStatus,
            Equity = EstimateEquity(vehicle),
            LatestDailyPrice = latestListingSnapshot?.DailyPrice ?? 0m,
            LatestWeekendPrice = latestListingSnapshot?.WeekendPrice ?? 0m,
            HasLatestListingSnapshot = latestListingSnapshot is not null
        };
    }

    private static MaintenanceStatus GetWorstMaintenanceStatus(Vehicle vehicle)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var statuses = vehicle.MaintenanceRecords.Select(m => m.GetStatus(vehicle.CurrentMileage, today)).ToList();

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

    private static decimal EstimateMonthlyDepreciation(Vehicle vehicle)
    {
        var currentValue = vehicle.ValueSnapshots
            .OrderByDescending(v => v.SnapshotDate)
            .FirstOrDefault()?.TradeInValue ?? 0m;

        if (vehicle.PurchasePrice <= 0 || currentValue <= 0 || currentValue >= vehicle.PurchasePrice)
        {
            return 0m;
        }

        var monthsOwned = Math.Max(1, ((DateTime.Today.Year - vehicle.PurchaseDate.Year) * 12) + DateTime.Today.Month - vehicle.PurchaseDate.Month);
        return Math.Round((vehicle.PurchasePrice - currentValue) / monthsOwned, 2);
    }

    private static decimal EstimateEquity(Vehicle vehicle)
    {
        var currentValue = vehicle.ValueSnapshots
            .OrderByDescending(v => v.SnapshotDate)
            .FirstOrDefault()?.TradeInValue ?? 0m;

        // MVP assumption: monthly payment is not enough to calculate true loan payoff yet.
        // Add a Loan table later for accurate payoff and equity.
        return currentValue;
    }
}

public class DashboardSummary
{
    public decimal TotalRevenue { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal TotalDepreciation { get; set; }
    public decimal TrueProfit { get; set; }
    public int ActiveVehicleCount { get; set; }
    public int MaintenanceDueCount { get; set; }
    public string BestVehicleName { get; set; } = "N/A";
    public string WorstVehicleName { get; set; } = "N/A";
}

public class VehicleScorecard
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public VehicleStatus Status { get; set; }
    public int CurrentMileage { get; set; }
    public decimal MonthlyRevenue { get; set; }
    public decimal MonthlyExpenses { get; set; }
    public decimal FixedCosts { get; set; }
    public decimal EstimatedMonthlyDepreciation { get; set; }
    public decimal TrueMonthlyProfit { get; set; }
    public int TripMiles { get; set; }
    public decimal ProfitPerMile { get; set; }
    public MaintenanceStatus MaintenanceStatus { get; set; }
    public decimal Equity { get; set; }
    public decimal LatestDailyPrice { get; set; }
    public decimal LatestWeekendPrice { get; set; }
    public bool HasLatestListingSnapshot { get; set; }
}

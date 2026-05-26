using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class DashboardService(IDbContextFactory<AppDbContext> dbFactory, AppSettingsService appSettingsService, VehicleImageService vehicleImageService, ILogger<DashboardService> logger)
{
    public async Task<DashboardReport> GetDashboardReportAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);
        var settings = await appSettingsService.GetSettingsAsync(cancellationToken);

        var vehicles = await db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.MaintenanceRecords)
            .Include(v => v.ListingSettingSnapshots)
            .Include(v => v.ValueSnapshots)
            .AsSplitQuery()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        var nextMonth = monthStart.AddMonths(1);

        var scorecards = vehicles.Select(v => BuildVehicleMonthScorecard(v, monthStart, nextMonth, settings, vehicleImageService)).ToList();

        var maintenanceDueSoonVehicles = scorecards
            .Where(v => v.MaintenanceStatus == MaintenanceStatus.DueSoon)
            .OrderByDescending(v => v.TrueProfit)
            .ToList();

        var overdueMaintenanceVehicles = scorecards
            .Where(v => v.MaintenanceStatus == MaintenanceStatus.Overdue)
            .OrderBy(v => v.TrueProfit)
            .ToList();

        var vehiclesLosingMoney = scorecards
            .Where(v => v.TrueProfit < 0m)
            .OrderBy(v => v.TrueProfit)
            .ToList();

        var vehiclesMissingData = vehicles
            .Where(HasMissingData)
            .Select(v => new MissingDataVehicle
            {
                VehicleId = v.Id,
                VehicleName = $"{v.Year} {v.Make} {v.Model}",
                VehicleImagePath = vehicleImageService.GetVehicleImagePath(v),
                MissingNotes = BuildMissingDataNotes(v)
            })
            .OrderBy(v => v.VehicleName)
            .ToList();

        var totalPayout = scorecards.Sum(v => v.MonthlyTuroPayout);
        var totalExpenses = scorecards.Sum(v => v.MonthlyExpenses);
        var totalTrueProfit = scorecards.Sum(v => v.TrueProfit);
        var totalMiles = scorecards.Sum(v => v.TripMiles);
        var totalTrips = scorecards.Sum(v => v.TripsThisMonth);
        var totalBookedDays = scorecards.Sum(v => v.BookedDaysThisMonth);

        var bestVehicleCard = scorecards.OrderByDescending(v => v.TrueProfit).FirstOrDefault();
        var worstVehicleCard = scorecards.OrderBy(v => v.TrueProfit).FirstOrDefault();

        var bestVehicle = bestVehicleCard?.VehicleName ?? "N/A";
        var worstVehicle = worstVehicleCard?.VehicleName ?? "N/A";

        var report = new DashboardReport
        {
            PreferredCurrencySymbol = settings.PreferredCurrencySymbol,
            TotalActiveVehicles = vehicles.Count(v => v.Status == VehicleStatus.Active),
            MonthlyTuroPayout = totalPayout,
            MonthlyExpenses = totalExpenses,
            MonthlyTrueProfit = totalTrueProfit,
            ProfitPerMile = totalMiles > 0 ? totalTrueProfit / totalMiles : 0m,
            TripsThisMonth = totalTrips,
            BookedDaysThisMonth = totalBookedDays,
            MaintenanceDueSoonCount = maintenanceDueSoonVehicles.Count,
            OverdueMaintenanceCount = overdueMaintenanceVehicles.Count,
            BestPerformingVehicleId = bestVehicleCard?.VehicleId,
            BestPerformingVehicle = bestVehicle,
            WorstPerformingVehicleId = worstVehicleCard?.VehicleId,
            WorstPerformingVehicle = worstVehicle,
            MaintenanceDueSoon = maintenanceDueSoonVehicles,
            OverdueMaintenance = overdueMaintenanceVehicles,
            VehiclesLosingMoney = vehiclesLosingMoney,
            VehiclesMissingData = vehiclesMissingData,
            RecommendedNextActions = BuildNextActions(
                maintenanceDueSoonVehicles.Count,
                overdueMaintenanceVehicles.Count,
                vehiclesLosingMoney.Count,
                vehiclesMissingData.Count,
                totalTrueProfit,
                bestVehicle)
        };

        logger.LogInformation("Dashboard report generated. Vehicles={Vehicles}, Trips={Trips}, Profit={Profit}", vehicles.Count, totalTrips, totalTrueProfit);
        return report;
    }

    private static VehicleMonthScorecard BuildVehicleMonthScorecard(Vehicle vehicle, DateTime monthStart, DateTime nextMonth, AppSetting settings, VehicleImageService vehicleImageService)
    {
        var monthTrips = vehicle.Trips
            .Where(t => t.StartDate >= monthStart && t.StartDate < nextMonth)
            .ToList();

        var monthExpenses = vehicle.Expenses
            .Where(e => e.Date >= monthStart && e.Date < nextMonth)
            .ToList();

        var monthlyPayout = monthTrips.Sum(t => t.TuroPayout);
        var monthlyIncome = monthTrips.Sum(t => t.TotalIncome);
        var tripMiles = monthTrips.Sum(t => t.MilesDriven);

        // Assumption: reserve and cleaning defaults are treated as operating costs when calculating true profit.
        var expenseActual = monthExpenses.Sum(e => e.Amount);
        var repairReserve = tripMiles * settings.DefaultRepairReservePerMile;
        var cleaningReserve = monthTrips.Count * settings.DefaultCleaningCostPerTrip;
        var monthlyExpenses = expenseActual + repairReserve + cleaningReserve;

        var fixedCosts = EstimateAllocatedFixedCosts(vehicle, monthTrips.Count, tripMiles, 1, settings);

        // Assumption: when value snapshot is unavailable, depreciation falls back to per-mile default.
        var depreciation = EstimateMonthlyDepreciation(vehicle, tripMiles, settings.DefaultDepreciationPerMile);
        var trueProfit = monthlyIncome - monthlyExpenses - fixedCosts - depreciation;

        return new VehicleMonthScorecard
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            VehicleImagePath = vehicleImageService.GetVehicleImagePath(vehicle),
            MonthlyTuroPayout = monthlyPayout,
            MonthlyExpenses = monthlyExpenses,
            TrueProfit = trueProfit,
            TripMiles = tripMiles,
            TripsThisMonth = monthTrips.Count,
            BookedDaysThisMonth = monthTrips.Sum(t => t.TripDays),
            MaintenanceStatus = GetWorstMaintenanceStatus(vehicle, settings.MaintenanceDueSoonMileageThreshold, settings.MaintenanceDueSoonDaysThreshold)
        };
    }

    private static decimal EstimateMonthlyDepreciation(Vehicle vehicle, int periodMiles, decimal defaultDepreciationPerMile)
    {
        var currentValue = vehicle.ValueSnapshots
            .OrderByDescending(v => v.SnapshotDate)
            .FirstOrDefault()?.TradeInValue ?? 0m;

        if (vehicle.PurchasePrice > 0m && currentValue > 0m && currentValue < vehicle.PurchasePrice)
        {
            var monthsOwned = Math.Max(1, ((DateTime.Today.Year - vehicle.PurchaseDate.Year) * 12) + DateTime.Today.Month - vehicle.PurchaseDate.Month + 1);
            return Math.Round((vehicle.PurchasePrice - currentValue) / monthsOwned, 2);
        }

        return Math.Round(periodMiles * defaultDepreciationPerMile, 2);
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

    private static bool HasMissingData(Vehicle vehicle)
    {
        return string.IsNullOrWhiteSpace(vehicle.Vin)
            || !vehicle.ValueSnapshots.Any()
            || !vehicle.ListingSettingSnapshots.Any();
    }

    private static string BuildMissingDataNotes(Vehicle vehicle)
    {
        var missing = new List<string>();

        if (string.IsNullOrWhiteSpace(vehicle.Vin))
        {
            missing.Add("VIN");
        }

        if (!vehicle.ValueSnapshots.Any())
        {
            missing.Add("value snapshot");
        }

        if (!vehicle.ListingSettingSnapshots.Any())
        {
            missing.Add("listing settings snapshot");
        }

        return string.Join(", ", missing);
    }

    private static List<DashboardActionItem> BuildNextActions(
        int dueSoonCount,
        int overdueCount,
        int losingMoneyCount,
        int missingDataCount,
        decimal totalTrueProfit,
        string bestVehicle)
    {
        var actions = new List<DashboardActionItem>();

        if (overdueCount > 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = $"Resolve {overdueCount} overdue maintenance vehicle(s) immediately.",
                Href = "/maintenance-records"
            });
        }

        if (dueSoonCount > 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = $"Schedule service for {dueSoonCount} vehicle(s) due soon.",
                Href = "/maintenance-records"
            });
        }

        if (losingMoneyCount > 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = $"Review pricing and costs for {losingMoneyCount} vehicle(s) losing money this month.",
                Href = "/lifecycle-advisor"
            });
        }

        if (missingDataCount > 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = $"Fill missing VIN, value, or listing data for {missingDataCount} vehicle(s).",
                Href = "/data-quality"
            });
        }

        if (totalTrueProfit > 0m && bestVehicle != "N/A")
        {
            actions.Add(new DashboardActionItem
            {
                Text = $"Apply successful pricing and listing patterns from {bestVehicle}.",
                Href = "/profit-intelligence"
            });
        }

        if (actions.Count > 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = "Review monthly performance details and owner actions.",
                Href = "/monthly-reports"
            });
        }

        if (actions.Count == 0)
        {
            actions.Add(new DashboardActionItem
            {
                Text = "No urgent actions detected. Continue monitoring daily operations and monthly trends.",
                Href = "/monthly-reports"
            });
        }

        return actions;
    }
}

public class DashboardReport
{
    public string PreferredCurrencySymbol { get; set; } = "$";
    public int TotalActiveVehicles { get; set; }
    public decimal MonthlyTuroPayout { get; set; }
    public decimal MonthlyExpenses { get; set; }
    public decimal MonthlyTrueProfit { get; set; }
    public decimal ProfitPerMile { get; set; }
    public int TripsThisMonth { get; set; }
    public int BookedDaysThisMonth { get; set; }
    public int MaintenanceDueSoonCount { get; set; }
    public int OverdueMaintenanceCount { get; set; }
    public int? BestPerformingVehicleId { get; set; }
    public string BestPerformingVehicle { get; set; } = "N/A";
    public int? WorstPerformingVehicleId { get; set; }
    public string WorstPerformingVehicle { get; set; } = "N/A";
    public List<VehicleMonthScorecard> MaintenanceDueSoon { get; set; } = new();
    public List<VehicleMonthScorecard> OverdueMaintenance { get; set; } = new();
    public List<VehicleMonthScorecard> VehiclesLosingMoney { get; set; } = new();
    public List<MissingDataVehicle> VehiclesMissingData { get; set; } = new();
    public List<DashboardActionItem> RecommendedNextActions { get; set; } = new();
}

public class DashboardActionItem
{
    public string Text { get; set; } = string.Empty;
    public string? Href { get; set; }
}

public class VehicleMonthScorecard
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public string VehicleImagePath { get; set; } = "/images/vehicles/default-vehicle.svg";
    public decimal MonthlyTuroPayout { get; set; }
    public decimal MonthlyExpenses { get; set; }
    public decimal TrueProfit { get; set; }
    public int TripMiles { get; set; }
    public int TripsThisMonth { get; set; }
    public int BookedDaysThisMonth { get; set; }
    public MaintenanceStatus MaintenanceStatus { get; set; }
}

public class MissingDataVehicle
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public string VehicleImagePath { get; set; } = "/images/vehicles/default-vehicle.svg";
    public string MissingNotes { get; set; } = string.Empty;
}

using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class MonthlyReportService(IDbContextFactory<AppDbContext> dbFactory, AppSettingsService appSettingsService)
{
    public async Task<List<VehicleFilterOption>> GetVehicleFilterOptionsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        return await db.Vehicles
            .AsNoTracking()
            .OrderBy(v => v.Make)
            .ThenBy(v => v.Model)
            .Select(v => new VehicleFilterOption(v.Id, $"{v.Year} {v.Make} {v.Model}"))
            .ToListAsync();
    }

    public async Task<List<int>> GetAvailableYearsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var tripYears = await db.Trips
            .AsNoTracking()
            .Select(t => t.StartDate.Year)
            .Distinct()
            .ToListAsync();

        var expenseYears = await db.Expenses
            .AsNoTracking()
            .Select(e => e.Date.Year)
            .Distinct()
            .ToListAsync();

        var years = tripYears
            .Concat(expenseYears)
            .Append(DateTime.Today.Year)
            .Distinct()
            .OrderByDescending(y => y)
            .ToList();

        return years;
    }

    public async Task<MonthlyOwnerReport> GetMonthlyReportAsync(int year, int month, int? vehicleId = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var settings = await appSettingsService.GetSettingsAsync();

        var vehiclesQuery = db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.MaintenanceRecords)
            .Include(v => v.ValueSnapshots)
            .AsSplitQuery()
            .AsNoTracking();

        if (vehicleId.HasValue)
        {
            vehiclesQuery = vehiclesQuery.Where(v => v.Id == vehicleId.Value);
        }

        var vehicles = await vehiclesQuery.ToListAsync();
        var monthStart = new DateTime(year, month, 1);
        var monthEnd = monthStart.AddMonths(1);

        var rows = vehicles.Select(v => BuildVehicleRow(v, monthStart, monthEnd, settings)).ToList();

        var totalPayout = rows.Sum(r => r.TotalTuroPayout);
        var totalReimbursements = rows.Sum(r => r.TotalReimbursements);
        var totalIncome = rows.Sum(r => r.TotalIncome);
        var totalExpenses = rows.Sum(r => r.TotalExpenses);
        var estimatedDepreciation = rows.Sum(r => r.EstimatedDepreciation);
        var estimatedFixedCosts = rows.Sum(r => r.EstimatedFixedCosts);
        var trueProfit = rows.Sum(r => r.TrueProfit);
        var totalMiles = rows.Sum(r => r.TotalMiles);
        var profitPerMile = totalMiles > 0 ? trueProfit / totalMiles : 0m;
        var tripCount = rows.Sum(r => r.Trips);
        var totalBookedDays = rows.Sum(r => r.BookedDays);

        var dueSoonCount = 0;
        var overdueCount = 0;
        var today = DateOnly.FromDateTime(DateTime.Today);

        foreach (var vehicle in vehicles)
        {
            foreach (var record in vehicle.MaintenanceRecords)
            {
                var status = GetMaintenanceStatus(
                    record,
                    vehicle.CurrentMileage,
                    today,
                    settings.MaintenanceDueSoonMileageThreshold,
                    settings.MaintenanceDueSoonDaysThreshold);

                if (status == MaintenanceStatus.DueSoon)
                {
                    dueSoonCount++;
                }
                else if (status == MaintenanceStatus.Overdue)
                {
                    overdueCount++;
                }
            }
        }

        var orderedRows = rows.OrderByDescending(r => r.TrueProfit).ToList();
        var bestVehicle = orderedRows.FirstOrDefault()?.VehicleName ?? "N/A";
        var worstVehicle = orderedRows.LastOrDefault()?.VehicleName ?? "N/A";

        var actions = BuildOwnerActions(trueProfit, dueSoonCount, overdueCount, rows, monthStart);

        return new MonthlyOwnerReport
        {
            PreferredCurrencySymbol = settings.PreferredCurrencySymbol,
            Year = year,
            Month = month,
            VehicleFilterId = vehicleId,
            TotalTuroPayout = totalPayout,
            TotalReimbursements = totalReimbursements,
            TotalIncome = totalIncome,
            TotalExpenses = totalExpenses,
            EstimatedDepreciation = estimatedDepreciation,
            EstimatedFixedCosts = estimatedFixedCosts,
            TrueProfit = trueProfit,
            ProfitPerMile = profitPerMile,
            NumberOfTrips = tripCount,
            TotalBookedDays = totalBookedDays,
            BestPerformingVehicle = bestVehicle,
            WorstPerformingVehicle = worstVehicle,
            MaintenanceDueSoon = dueSoonCount,
            OverdueMaintenance = overdueCount,
            RecommendedOwnerActions = actions,
            VehicleRows = orderedRows
        };
    }

    private static MonthlyVehicleReportRow BuildVehicleRow(Vehicle vehicle, DateTime monthStart, DateTime monthEnd, AppSetting settings)
    {
        var monthTrips = vehicle.Trips
            .Where(t => t.StartDate >= monthStart && t.StartDate < monthEnd)
            .ToList();

        var monthExpenses = vehicle.Expenses
            .Where(e => e.Date >= monthStart && e.Date < monthEnd)
            .ToList();

        var payout = monthTrips.Sum(t => t.TuroPayout);
        var reimbursements = monthTrips.Sum(t => t.Reimbursements);
        var income = monthTrips.Sum(t => t.TotalIncome);
        var miles = monthTrips.Sum(t => t.MilesDriven);

        // Assumption: reserve and cleaning defaults are treated as monthly operating costs.
        var expenseActual = monthExpenses.Sum(e => e.Amount);
        var repairReserve = miles * settings.DefaultRepairReservePerMile;
        var cleaningReserve = monthTrips.Count * settings.DefaultCleaningCostPerTrip;
        var expenses = expenseActual + repairReserve + cleaningReserve;

        // Assumption: fallback depreciation uses configured per-mile value when market value is unavailable.
        var depreciation = EstimateMonthlyDepreciation(vehicle, miles, settings.DefaultDepreciationPerMile);
        var fixedCosts = EstimateAllocatedFixedCosts(vehicle, monthTrips.Count, miles, 1, settings);
        var trueProfit = income - expenses - depreciation - fixedCosts;

        var profitPerMile = miles > 0 ? trueProfit / miles : 0m;
        var bookedDays = monthTrips.Sum(t => t.TripDays);

        var maintenanceStatus = GetWorstMaintenanceStatus(vehicle, settings.MaintenanceDueSoonMileageThreshold, settings.MaintenanceDueSoonDaysThreshold);
        var recommendation = GetVehicleRecommendation(trueProfit, maintenanceStatus);

        return new MonthlyVehicleReportRow
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            Trips = monthTrips.Count,
            BookedDays = bookedDays,
            TotalTuroPayout = payout,
            TotalReimbursements = reimbursements,
            TotalIncome = income,
            TotalExpenses = expenses,
            EstimatedDepreciation = depreciation,
            EstimatedFixedCosts = fixedCosts,
            TrueProfit = trueProfit,
            TotalMiles = miles,
            ProfitPerMile = profitPerMile,
            Recommendation = recommendation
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

    private static string GetVehicleRecommendation(decimal trueProfit, MaintenanceStatus maintenanceStatus)
    {
        if (maintenanceStatus == MaintenanceStatus.Overdue)
        {
            return "Service now, then reassess";
        }

        if (trueProfit > 0m && maintenanceStatus == MaintenanceStatus.Good)
        {
            return "Keep current strategy";
        }

        if (trueProfit > 0m && maintenanceStatus == MaintenanceStatus.DueSoon)
        {
            return "Profitable, schedule service soon";
        }

        if (trueProfit <= 0m)
        {
            return "Review pricing and replacement options";
        }

        return "Monitor";
    }

    private static List<string> BuildOwnerActions(decimal trueProfit, int dueSoonCount, int overdueCount, List<MonthlyVehicleReportRow> rows, DateTime monthStart)
    {
        var actions = new List<string>();

        if (overdueCount > 0)
        {
            actions.Add($"Resolve {overdueCount} overdue maintenance item(s) before increasing bookings.");
        }

        if (dueSoonCount > 0)
        {
            actions.Add($"Schedule {dueSoonCount} due-soon maintenance item(s) this month.");
        }

        if (trueProfit < 0m)
        {
            actions.Add("True profit is negative. Tighten discounts, review costs, and evaluate replacement candidates.");
        }
        else if (trueProfit > 0m)
        {
            actions.Add("Fleet is profitable this period. Double down on top-performing vehicle listing strategy.");
        }

        var weakest = rows.OrderBy(r => r.TrueProfit).FirstOrDefault();
        if (weakest is not null && weakest.TrueProfit < 0m)
        {
            actions.Add($"Review {weakest.VehicleName} pricing, utilization, and trip quality; it is the weakest performer.");
        }

        var best = rows.OrderByDescending(r => r.TrueProfit).FirstOrDefault();
        if (best is not null && best.TrueProfit > 0m)
        {
            actions.Add($"Replicate successful settings from {best.VehicleName} where possible.");
        }

        if (actions.Count == 0)
        {
            actions.Add($"No major alerts for {monthStart:MMMM yyyy}. Continue tracking trips, costs, and maintenance.");
        }

        return actions;
    }
}

public class MonthlyOwnerReport
{
    public string PreferredCurrencySymbol { get; set; } = "$";
    public int Year { get; set; }
    public int Month { get; set; }
    public int? VehicleFilterId { get; set; }
    public decimal TotalTuroPayout { get; set; }
    public decimal TotalReimbursements { get; set; }
    public decimal TotalIncome { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal EstimatedDepreciation { get; set; }
    public decimal EstimatedFixedCosts { get; set; }
    public decimal TrueProfit { get; set; }
    public decimal ProfitPerMile { get; set; }
    public int NumberOfTrips { get; set; }
    public int TotalBookedDays { get; set; }
    public string BestPerformingVehicle { get; set; } = "N/A";
    public string WorstPerformingVehicle { get; set; } = "N/A";
    public int MaintenanceDueSoon { get; set; }
    public int OverdueMaintenance { get; set; }
    public List<string> RecommendedOwnerActions { get; set; } = new();
    public List<MonthlyVehicleReportRow> VehicleRows { get; set; } = new();
}

public class MonthlyVehicleReportRow
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public int Trips { get; set; }
    public int BookedDays { get; set; }
    public decimal TotalTuroPayout { get; set; }
    public decimal TotalReimbursements { get; set; }
    public decimal TotalIncome { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal EstimatedDepreciation { get; set; }
    public decimal EstimatedFixedCosts { get; set; }
    public decimal TrueProfit { get; set; }
    public int TotalMiles { get; set; }
    public decimal ProfitPerMile { get; set; }
    public string Recommendation { get; set; } = "Monitor";
}

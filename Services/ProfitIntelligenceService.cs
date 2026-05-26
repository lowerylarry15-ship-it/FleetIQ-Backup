using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class ProfitIntelligenceService(IDbContextFactory<AppDbContext> dbFactory, AppSettingsService appSettingsService)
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

    public async Task<ProfitIntelligenceReport> GetReportAsync(int? vehicleId = null, DateTime? startDate = null, DateTime? endDate = null)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var settings = await appSettingsService.GetSettingsAsync();

        var vehicleQuery = db.Vehicles
            .Include(v => v.Trips)
            .Include(v => v.Expenses)
            .Include(v => v.ListingSettingSnapshots)
            .Include(v => v.ValueSnapshots)
            .AsSplitQuery()
            .AsNoTracking();

        if (vehicleId.HasValue)
        {
            vehicleQuery = vehicleQuery.Where(v => v.Id == vehicleId.Value);
        }

        var vehicles = await vehicleQuery.ToListAsync();

        var vehicleRows = new List<VehiclePerformanceRow>();
        var tripPoints = new List<TripProfitPoint>();
        var listingSnapshotsByVehicle = new Dictionary<int, List<ListingSettingSnapshot>>();

        var rangeStart = startDate?.Date;
        var rangeEnd = endDate?.Date;

        foreach (var vehicle in vehicles)
        {
            var filteredTrips = vehicle.Trips
                .Where(t => IsInDateRange(t.StartDate, rangeStart, rangeEnd))
                .ToList();

            var filteredExpenses = vehicle.Expenses
                .Where(e => IsInDateRange(e.Date, rangeStart, rangeEnd))
                .ToList();

            var filteredListingSnapshots = vehicle.ListingSettingSnapshots
                .Where(s => !rangeStart.HasValue && !rangeEnd.HasValue || IsInDateRange(s.SnapshotDate, rangeStart, rangeEnd))
                .ToList();

            listingSnapshotsByVehicle[vehicle.Id] = filteredListingSnapshots;

            var row = BuildVehicleRow(vehicle, filteredTrips, filteredExpenses, settings);
            vehicleRows.Add(row);

            foreach (var point in BuildTripProfitPoints(vehicle, filteredTrips, row.TotalCosts))
            {
                tripPoints.Add(point);
            }
        }

        var daysOfWeek = BuildDaysOfWeekRows(tripPoints);
        var monthlyRows = BuildMonthRows(tripPoints);
        var tripLengthRows = BuildTripLengthRows(tripPoints);
        var listingInsights = BuildListingInsights(vehicleRows, vehicles, listingSnapshotsByVehicle, tripPoints, tripLengthRows);

        return new ProfitIntelligenceReport
        {
            PreferredCurrencySymbol = settings.PreferredCurrencySymbol,
            BestPerformingVehicles = vehicleRows.OrderByDescending(v => v.TrueProfit).ToList(),
            BestDaysOfWeek = daysOfWeek,
            BestMonths = monthlyRows,
            TripLengthAnalysis = tripLengthRows,
            MostProfitableTripLength = tripLengthRows.OrderByDescending(r => r.AverageTrueProfit).FirstOrDefault()?.TripLengthGroup ?? "N/A",
            ListingSettingInsights = listingInsights
        };
    }

    private static bool IsInDateRange(DateTime value, DateTime? rangeStart, DateTime? rangeEnd)
    {
        var date = value.Date;
        if (rangeStart.HasValue && date < rangeStart.Value)
        {
            return false;
        }

        if (rangeEnd.HasValue && date > rangeEnd.Value)
        {
            return false;
        }

        return true;
    }

    private static VehiclePerformanceRow BuildVehicleRow(Vehicle vehicle, List<Trip> trips, List<Expense> expenses, AppSetting settings)
    {
        var totalPayout = trips.Sum(t => t.TuroPayout);
        var totalIncome = trips.Sum(t => t.TotalIncome);
        var totalMiles = trips.Sum(t => t.MilesDriven);
        var totalTrips = trips.Count;

        // Assumption: reserve and cleaning defaults are folded into total costs for profit intelligence outputs.
        var expenseActual = expenses.Sum(e => e.Amount);
        var repairReserve = totalMiles * settings.DefaultRepairReservePerMile;
        var cleaningReserve = totalTrips * settings.DefaultCleaningCostPerTrip;
        var totalExpenses = expenseActual + repairReserve + cleaningReserve;

        var latestValueSnapshot = vehicle.ValueSnapshots.OrderByDescending(v => v.SnapshotDate).FirstOrDefault();
        var latestMarketValue = GetLatestMarketValue(latestValueSnapshot);

        // Assumption: if market value snapshot is missing, use per-mile depreciation fallback.
        var depreciation = EstimateDepreciation(vehicle.PurchasePrice, latestMarketValue, totalMiles, settings.DefaultDepreciationPerMile);
        var monthsOwned = Math.Max(1, ((DateTime.Today.Year - vehicle.PurchaseDate.Year) * 12) + DateTime.Today.Month - vehicle.PurchaseDate.Month + 1);
        var fixedCostsToDate = EstimateAllocatedFixedCosts(vehicle, totalTrips, totalMiles, monthsOwned, settings);
        var totalCosts = totalExpenses + fixedCostsToDate + depreciation;

        var trueProfit = totalIncome - totalCosts;
        var profitPerTrip = totalTrips > 0 ? trueProfit / totalTrips : 0m;
        var profitPerMile = totalMiles > 0 ? trueProfit / totalMiles : 0m;

        var daysOwned = Math.Max(1, (DateTime.Today.Date - vehicle.PurchaseDate.ToDateTime(TimeOnly.MinValue).Date).Days + 1);
        var utilizedDays = trips.Sum(t => t.TripDays);
        var utilizationEstimate = Math.Min(1m, Math.Round((decimal)utilizedDays / daysOwned, 2));

        return new VehiclePerformanceRow
        {
            VehicleId = vehicle.Id,
            VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
            TotalPayout = totalPayout,
            TotalExpenses = totalExpenses,
            TrueProfit = trueProfit,
            ProfitPerTrip = profitPerTrip,
            ProfitPerMile = profitPerMile,
            UtilizationEstimate = utilizationEstimate,
            TotalCosts = totalCosts
        };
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

    private static List<TripProfitPoint> BuildTripProfitPoints(Vehicle vehicle, List<Trip> trips, decimal totalCosts)
    {
        var points = new List<TripProfitPoint>();
        var totalMiles = trips.Sum(t => t.MilesDriven);
        var totalTrips = Math.Max(1, trips.Count);

        foreach (var trip in trips)
        {
            decimal allocatedCost;
            if (totalMiles > 0 && trip.MilesDriven > 0)
            {
                allocatedCost = totalCosts * trip.MilesDriven / totalMiles;
            }
            else
            {
                allocatedCost = totalCosts / totalTrips;
            }

            var trueProfit = trip.TotalIncome - allocatedCost;
            var profitPerMile = trip.MilesDriven > 0 ? trueProfit / trip.MilesDriven : 0m;

            points.Add(new TripProfitPoint
            {
                VehicleId = vehicle.Id,
                VehicleName = $"{vehicle.Year} {vehicle.Make} {vehicle.Model}",
                StartDayOfWeek = trip.StartDate.DayOfWeek,
                StartMonth = trip.StartDate.Month,
                TripDays = trip.TripDays,
                Payout = trip.TuroPayout,
                TrueProfit = trueProfit,
                ProfitPerMile = profitPerMile,
                DeliveryEnabled = trip.DeliveryEnabled,
                AirportDeliveryEnabled = trip.AirportDeliveryEnabled
            });
        }

        return points;
    }

    private static List<DayOfWeekPerformanceRow> BuildDaysOfWeekRows(List<TripProfitPoint> tripPoints)
    {
        return tripPoints
            .GroupBy(t => t.StartDayOfWeek)
            .Select(g => new DayOfWeekPerformanceRow
            {
                DayOfWeek = g.Key.ToString(),
                AveragePayout = g.Average(t => t.Payout),
                AverageTrueProfit = g.Average(t => t.TrueProfit),
                TripCount = g.Count()
            })
            .OrderByDescending(r => r.AverageTrueProfit)
            .ToList();
    }

    private static List<MonthPerformanceRow> BuildMonthRows(List<TripProfitPoint> tripPoints)
    {
        return tripPoints
            .GroupBy(t => t.StartMonth)
            .Select(g => new MonthPerformanceRow
            {
                Month = System.Globalization.CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(g.Key),
                TotalPayout = g.Sum(t => t.Payout),
                AverageTrueProfit = g.Average(t => t.TrueProfit),
                TripCount = g.Count()
            })
            .OrderByDescending(r => r.AverageTrueProfit)
            .ToList();
    }

    private static List<TripLengthPerformanceRow> BuildTripLengthRows(List<TripProfitPoint> tripPoints)
    {
        return tripPoints
            .GroupBy(t => GetTripLengthGroup(t.TripDays))
            .Select(g => new TripLengthPerformanceRow
            {
                TripLengthGroup = g.Key,
                AveragePayout = g.Average(t => t.Payout),
                AverageTrueProfit = g.Average(t => t.TrueProfit),
                AverageProfitPerMile = g.Average(t => t.ProfitPerMile),
                TripCount = g.Count()
            })
            .OrderByDescending(r => r.AverageTrueProfit)
            .ToList();
    }

    private static List<ListingInsightRow> BuildListingInsights(
        List<VehiclePerformanceRow> vehicleRows,
        List<Vehicle> vehicles,
        Dictionary<int, List<ListingSettingSnapshot>> listingSnapshotsByVehicle,
        List<TripProfitPoint> tripPoints,
        List<TripLengthPerformanceRow> tripLengthRows)
    {
        var insights = new List<ListingInsightRow>();
        var longTripGroup = tripLengthRows.FirstOrDefault(r => r.TripLengthGroup == "8+ days");

        foreach (var vehicle in vehicles)
        {
            var row = vehicleRows.First(v => v.VehicleId == vehicle.Id);
            var latestSnapshot = listingSnapshotsByVehicle[vehicle.Id]
                .OrderByDescending(s => s.SnapshotDate)
                .FirstOrDefault();

            if (latestSnapshot is null)
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "No listing setting snapshots yet. Add one to unlock optimizer suggestions."
                });
                continue;
            }

            var vehicleTrips = tripPoints.Where(t => t.VehicleId == vehicle.Id).ToList();
            var deliveryTrips = vehicleTrips.Where(t => t.DeliveryEnabled).ToList();
            var nonDeliveryTrips = vehicleTrips.Where(t => !t.DeliveryEnabled).ToList();
            var airportTrips = vehicleTrips.Where(t => t.AirportDeliveryEnabled).ToList();
            var nonAirportTrips = vehicleTrips.Where(t => !t.AirportDeliveryEnabled).ToList();

            if (latestSnapshot.WeekendPrice <= latestSnapshot.DailyPrice * 1.12m && row.TrueProfit > 0m)
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "Raise weekend pricing. Weekend rate is close to daily while the vehicle is profitable."
                });
            }

            if (latestSnapshot.EarlyBirdDiscountPercent >= 10m && row.UtilizationEstimate >= 0.55m)
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "Reduce weekday discounting. Early-bird discount is high despite strong utilization."
                });
            }

            if ((latestSnapshot.WeeklyDiscountPercent >= 15m || latestSnapshot.MonthlyDiscountPercent >= 30m) && row.ProfitPerTrip < 120m)
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "Review weekly/monthly discounts. Discount depth may be compressing trip-level profit."
                });
            }

            if (deliveryTrips.Count >= 2 && nonDeliveryTrips.Count >= 2)
            {
                var deliveryProfit = deliveryTrips.Average(t => t.TrueProfit);
                var nonDeliveryProfit = nonDeliveryTrips.Average(t => t.TrueProfit);

                if (deliveryProfit > nonDeliveryProfit * 1.1m)
                {
                    insights.Add(new ListingInsightRow
                    {
                        VehicleName = row.VehicleName,
                        Insight = "Delivery appears profitable. Delivery trips are outperforming non-delivery trips."
                    });
                }
            }

            if (latestSnapshot.AirportDeliveryEnabled && airportTrips.Count >= 2 && nonAirportTrips.Count >= 2)
            {
                var airportProfit = airportTrips.Average(t => t.TrueProfit);
                var nonAirportProfit = nonAirportTrips.Average(t => t.TrueProfit);

                if (airportProfit < nonAirportProfit * 0.85m)
                {
                    insights.Add(new ListingInsightRow
                    {
                        VehicleName = row.VehicleName,
                        Insight = "Airport delivery may need price review. Airport trips are trailing baseline profit."
                    });
                }
            }

            if (longTripGroup is not null && longTripGroup.AverageProfitPerMile < row.ProfitPerMile * 0.8m)
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "Long trips may be lowering profit per mile. Reassess long-trip discounts and mileage limits."
                });
            }

            if (!insights.Any(i => i.VehicleName == row.VehicleName))
            {
                insights.Add(new ListingInsightRow
                {
                    VehicleName = row.VehicleName,
                    Insight = "Listing settings look balanced based on current trip performance."
                });
            }
        }

        return insights;
    }

    private static decimal GetLatestMarketValue(VehicleValueSnapshot? latestSnapshot)
    {
        if (latestSnapshot is null)
        {
            return 0m;
        }

        if (latestSnapshot.TradeInValue > 0m && latestSnapshot.PrivatePartyValue > 0m)
        {
            return (latestSnapshot.TradeInValue + latestSnapshot.PrivatePartyValue) / 2m;
        }

        return latestSnapshot.TradeInValue > 0m ? latestSnapshot.TradeInValue : latestSnapshot.PrivatePartyValue;
    }

    private static decimal EstimateDepreciation(decimal purchasePrice, decimal latestMarketValue, int milesDriven, decimal defaultDepreciationPerMile)
    {
        if (purchasePrice > 0m && latestMarketValue > 0m)
        {
            return Math.Max(0m, purchasePrice - latestMarketValue);
        }

        return Math.Round(milesDriven * defaultDepreciationPerMile, 2);
    }

    private static string GetTripLengthGroup(int tripDays)
    {
        if (tripDays <= 1)
        {
            return "1 day";
        }

        if (tripDays <= 3)
        {
            return "2-3 days";
        }

        if (tripDays <= 7)
        {
            return "4-7 days";
        }

        return "8+ days";
    }
}

public record VehicleFilterOption(int Id, string Name);

public class ProfitIntelligenceReport
{
    public string PreferredCurrencySymbol { get; set; } = "$";
    public List<VehiclePerformanceRow> BestPerformingVehicles { get; set; } = new();
    public List<DayOfWeekPerformanceRow> BestDaysOfWeek { get; set; } = new();
    public List<MonthPerformanceRow> BestMonths { get; set; } = new();
    public List<TripLengthPerformanceRow> TripLengthAnalysis { get; set; } = new();
    public string MostProfitableTripLength { get; set; } = "N/A";
    public List<ListingInsightRow> ListingSettingInsights { get; set; } = new();
}

public class VehiclePerformanceRow
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public decimal TotalPayout { get; set; }
    public decimal TotalExpenses { get; set; }
    public decimal TrueProfit { get; set; }
    public decimal ProfitPerTrip { get; set; }
    public decimal ProfitPerMile { get; set; }
    public decimal UtilizationEstimate { get; set; }
    public decimal TotalCosts { get; set; }
}

public class DayOfWeekPerformanceRow
{
    public string DayOfWeek { get; set; } = string.Empty;
    public decimal AveragePayout { get; set; }
    public decimal AverageTrueProfit { get; set; }
    public int TripCount { get; set; }
}

public class MonthPerformanceRow
{
    public string Month { get; set; } = string.Empty;
    public decimal TotalPayout { get; set; }
    public decimal AverageTrueProfit { get; set; }
    public int TripCount { get; set; }
}

public class TripLengthPerformanceRow
{
    public string TripLengthGroup { get; set; } = string.Empty;
    public decimal AveragePayout { get; set; }
    public decimal AverageTrueProfit { get; set; }
    public decimal AverageProfitPerMile { get; set; }
    public int TripCount { get; set; }
}

public class ListingInsightRow
{
    public string VehicleName { get; set; } = string.Empty;
    public string Insight { get; set; } = string.Empty;
}

public class TripProfitPoint
{
    public int VehicleId { get; set; }
    public string VehicleName { get; set; } = string.Empty;
    public DayOfWeek StartDayOfWeek { get; set; }
    public int StartMonth { get; set; }
    public int TripDays { get; set; }
    public decimal Payout { get; set; }
    public decimal TrueProfit { get; set; }
    public decimal ProfitPerMile { get; set; }
    public bool DeliveryEnabled { get; set; }
    public bool AirportDeliveryEnabled { get; set; }
}

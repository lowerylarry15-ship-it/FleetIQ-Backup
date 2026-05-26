using FleetIQ.Models;
using Microsoft.Extensions.Logging;

namespace FleetIQ.Services;

public class RecommendationService(FleetAnalyticsService analyticsService, ILogger<RecommendationService> logger)
{
    public async Task<List<Recommendation>> GetRecommendationsAsync(CancellationToken cancellationToken = default)
    {
        var scorecards = await analyticsService.GetVehicleScorecardsAsync(cancellationToken);
        var recommendations = new List<Recommendation>();

        foreach (var vehicle in scorecards)
        {
            if (vehicle.MaintenanceStatus == MaintenanceStatus.Overdue)
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Maintenance overdue: {vehicle.VehicleName}",
                    Category = "Maintenance",
                    Severity = RecommendationSeverity.Critical,
                    Confidence = 0.95m,
                    Reasoning = "This vehicle has maintenance that is past due by mileage or date. Pause or limit bookings until the service is completed."
                });
            }
            else if (vehicle.MaintenanceStatus == MaintenanceStatus.DueSoon)
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Maintenance due soon: {vehicle.VehicleName}",
                    Category = "Maintenance",
                    Severity = RecommendationSeverity.Warning,
                    Confidence = 0.85m,
                    Reasoning = "This vehicle is approaching a mileage or date-based maintenance threshold. Avoid long trips that could push the vehicle overdue."
                });
            }

            if (vehicle.TrueMonthlyProfit > 0 && vehicle.MaintenanceStatus == MaintenanceStatus.Good)
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Keep this car: {vehicle.VehicleName}",
                    Category = "Ownership",
                    Severity = RecommendationSeverity.Positive,
                    Confidence = 0.78m,
                    Reasoning = "This vehicle is profitable after current-month revenue, expenses, fixed costs, and estimated depreciation. It is a candidate to keep in the fleet and continue monitoring."
                });
            }

            if (vehicle.HasLatestListingSnapshot && vehicle.LatestWeekendPrice <= vehicle.LatestDailyPrice * 1.25m)
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Raise weekend pricing: {vehicle.VehicleName}",
                    Category = "Pricing",
                    Severity = RecommendationSeverity.Warning,
                    Confidence = 0.72m,
                    Reasoning = "Weekend pricing is close to the daily rate. A modest weekend premium can improve revenue on peak-demand days without materially affecting occupancy."
                });
            }

            if (vehicle.EstimatedMonthlyDepreciation > 0 && (vehicle.TrueMonthlyProfit <= 0 || vehicle.EstimatedMonthlyDepreciation >= vehicle.MonthlyRevenue * 0.25m))
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Review depreciation: {vehicle.VehicleName}",
                    Category = "Depreciation",
                    Severity = RecommendationSeverity.Info,
                    Confidence = 0.73m,
                    Reasoning = "Estimated depreciation is taking a meaningful share of monthly revenue or pushing the vehicle into low-profit territory. Recheck value trend, purchase timing, and expected holding period."
                });
            }

            if (vehicle.TrueMonthlyProfit <= 0)
            {
                recommendations.Add(new Recommendation
                {
                    VehicleId = vehicle.VehicleId,
                    Title = $"Consider replacing vehicle if true profit is low: {vehicle.VehicleName}",
                    Category = "Profit",
                    Severity = RecommendationSeverity.Critical,
                    Confidence = 0.84m,
                    Reasoning = "This vehicle is not covering current-month expenses, fixed costs, and estimated depreciation. If this pattern continues, replacing it with a better-performing vehicle may improve fleet profit."
                });
            }
        }

        if (recommendations.Count == 0)
        {
            recommendations.Add(new Recommendation
            {
                Title = "Fleet is stable",
                Category = "Summary",
                Severity = RecommendationSeverity.Positive,
                Confidence = 0.65m,
                Reasoning = "No major maintenance or profitability alerts were detected from the current sample data. Continue tracking trips, expenses, and depreciation to improve recommendation quality."
            });
        }

        logger.LogInformation("Generated {Count} recommendations from {VehicleCount} vehicles.", recommendations.Count, scorecards.Count);
        return recommendations;
    }
}

using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class ValuationResearchService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<ValuationResearchData> GetResearchDataAsync(int? vehicleId)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var vehicles = await db.Vehicles
            .AsNoTracking()
            .OrderBy(v => v.Make)
            .ThenBy(v => v.Model)
            .Select(v => new VehicleSelectionOption(
                v.Id,
                $"{v.Year} {v.Make} {v.Model} ({(string.IsNullOrWhiteSpace(v.LicensePlate) ? "No plate" : v.LicensePlate)})"))
            .ToListAsync();

        if (vehicles.Count == 0)
        {
            return new ValuationResearchData();
        }

        var selectedId = vehicleId.HasValue && vehicles.Any(v => v.Id == vehicleId.Value)
            ? vehicleId.Value
            : vehicles[0].Id;

        var selectedVehicle = await db.Vehicles
            .AsNoTracking()
            .FirstOrDefaultAsync(v => v.Id == selectedId);

        return new ValuationResearchData
        {
            Vehicles = vehicles,
            SelectedVehicle = selectedVehicle
        };
    }

    public async Task<int> CreateSnapshotFromResearchAsync(VehicleValueSnapshot snapshot, IReadOnlyCollection<VehicleMarketComp> comps)
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        db.VehicleValueSnapshots.Add(snapshot);
        await db.SaveChangesAsync();

        if (comps.Count > 0)
        {
            foreach (var comp in comps)
            {
                comp.VehicleValueSnapshotId = snapshot.Id;
                db.VehicleMarketComps.Add(comp);
            }

            await db.SaveChangesAsync();
        }

        return snapshot.Id;
    }

    public static ValuationCompSummary BuildCompSummary(IEnumerable<VehicleMarketComp> comps)
    {
        var prices = comps
            .Select(c => c.ListingPrice)
            .Where(price => price > 0m)
            .OrderBy(price => price)
            .ToList();

        if (prices.Count == 0)
        {
            return new ValuationCompSummary();
        }

        var average = prices.Average();
        var median = prices.Count % 2 == 1
            ? prices[prices.Count / 2]
            : (prices[(prices.Count / 2) - 1] + prices[prices.Count / 2]) / 2m;

        var conservative = prices[Math.Max(0, (int)Math.Floor((prices.Count - 1) * 0.25m))];
        var optimistic = prices[Math.Max(0, (int)Math.Floor((prices.Count - 1) * 0.75m))];

        return new ValuationCompSummary
        {
            Count = prices.Count,
            AverageListingPrice = Math.Round(average, 2),
            MedianListingPrice = Math.Round(median, 2),
            LowestListingPrice = prices[0],
            HighestListingPrice = prices[^1],
            ConservativeMarketValue = Math.Round(conservative, 2),
            EstimatedMarketValue = Math.Round(median, 2),
            OptimisticMarketValue = Math.Round(optimistic, 2)
        };
    }

    public static List<ResearchLink> BuildResearchLinks(Vehicle vehicle)
    {
        var year = Uri.EscapeDataString(vehicle.Year.ToString());
        var make = Uri.EscapeDataString(vehicle.Make ?? string.Empty);
        var model = Uri.EscapeDataString(vehicle.Model ?? string.Empty);
        var vin = Uri.EscapeDataString(vehicle.Vin ?? string.Empty);
        var query = Uri.EscapeDataString($"{vehicle.Year} {vehicle.Make} {vehicle.Model}".Trim());

        return
        [
            new ResearchLink("Kelley Blue Book", $"https://www.kbb.com/car-values/?vehicleid=&intent=trade-in-sell&year={year}&make={make}&model={model}"),
            new ResearchLink("Edmunds", $"https://www.edmunds.com/appraisal/?make={make}&model={model}&year={year}"),
            new ResearchLink("J.D. Power / NADA", $"https://www.jdpower.com/cars/{year}/{make}/{model}"),
            new ResearchLink("Cars.com Search", $"https://www.cars.com/shopping/results/?keyword={query}"),
            new ResearchLink("AutoTrader Search", $"https://www.autotrader.com/cars-for-sale/all-cars?searchRadius=0&keywordPhrases={query}"),
            new ResearchLink("CarGurus Search", $"https://www.cargurus.com/Cars/inventorylisting/viewDetailsFilterViewInventoryListing.action?zip=00000&distance=50000&sourceContext=carGurusHomePageModel&entitySelectingHelper.selectedEntity=d0&keyword={query}"),
            new ResearchLink("NHTSA VIN Decoder", string.IsNullOrWhiteSpace(vin)
                ? "https://vpic.nhtsa.dot.gov/decoder/"
                : $"https://vpic.nhtsa.dot.gov/decoder/Decoder?VIN={vin}")
        ];
    }
}

public class ValuationResearchData
{
    public List<VehicleSelectionOption> Vehicles { get; set; } = new();
    public Vehicle? SelectedVehicle { get; set; }
}

public sealed record VehicleSelectionOption(int Id, string Name);
public sealed record ResearchLink(string Label, string Url);

public class ValuationCompSummary
{
    public int Count { get; set; }
    public decimal AverageListingPrice { get; set; }
    public decimal MedianListingPrice { get; set; }
    public decimal LowestListingPrice { get; set; }
    public decimal HighestListingPrice { get; set; }
    public decimal ConservativeMarketValue { get; set; }
    public decimal EstimatedMarketValue { get; set; }
    public decimal OptimisticMarketValue { get; set; }
}

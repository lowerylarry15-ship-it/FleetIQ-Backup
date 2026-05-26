using System.Globalization;
using System.Text;
using FleetIQ.Data;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class DataExportService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<List<DataExportFile>> BuildAllExportsAsync()
    {
        return new List<DataExportFile>
        {
            await BuildVehiclesCsvAsync(),
            await BuildTripsCsvAsync(),
            await BuildExpensesCsvAsync(),
            await BuildMaintenanceRecordsCsvAsync(),
            await BuildVehicleValueSnapshotsCsvAsync(),
            await BuildListingSettingSnapshotsCsvAsync()
        };
    }

    public async Task<DataExportFile> BuildVehiclesCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.Vehicles
            .AsNoTracking()
            .OrderBy(v => v.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,Year,Make,Model,VIN,LicensePlate,CurrentMileage,PurchasePrice,PurchaseDate,MonthlyPayment,InsuranceMonthly,Status,RegistrationExpiration,InspectionExpiration");

        foreach (var row in rows)
        {
            sb.AppendLine(string.Join(",",
                row.Id,
                row.Year,
                Csv(row.Make),
                Csv(row.Model),
                Csv(row.Vin),
                Csv(row.LicensePlate),
                row.CurrentMileage,
                Dec(row.PurchasePrice),
                row.PurchaseDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Dec(row.MonthlyPayment),
                Dec(row.InsuranceMonthly),
                Csv(row.Status.ToString()),
                Csv(row.RegistrationExpiration?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.InspectionExpiration?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty)));
        }

        return new DataExportFile("FleetIQ_Vehicles.csv", sb.ToString());
    }

    public async Task<DataExportFile> BuildTripsCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.Trips
            .AsNoTracking()
            .Include(t => t.Vehicle)
            .OrderBy(t => t.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,VehicleId,Vehicle,BookingDate,StartDate,EndDate,GrossTripPrice,TuroPayout,Reimbursements,TotalIncome,MilesDriven,TripDays,DeliveryEnabled,AirportDeliveryEnabled,Notes");

        foreach (var row in rows)
        {
            var vehicleName = row.Vehicle is null ? string.Empty : $"{row.Vehicle.Year} {row.Vehicle.Make} {row.Vehicle.Model}";
            sb.AppendLine(string.Join(",",
                row.Id,
                row.VehicleId,
                Csv(vehicleName),
                row.BookingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                row.StartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                row.EndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Dec(row.GrossTripPrice),
                Dec(row.TuroPayout),
                Dec(row.Reimbursements),
                Dec(row.TotalIncome),
                row.MilesDriven,
                row.TripDays,
                row.DeliveryEnabled,
                row.AirportDeliveryEnabled,
                Csv(row.Notes)));
        }

        return new DataExportFile("FleetIQ_Trips.csv", sb.ToString());
    }

    public async Task<DataExportFile> BuildExpensesCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.Expenses
            .AsNoTracking()
            .Include(e => e.Vehicle)
            .OrderBy(e => e.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,VehicleId,Vehicle,Date,Category,Vendor,Amount,Notes");

        foreach (var row in rows)
        {
            var vehicleName = row.Vehicle is null ? string.Empty : $"{row.Vehicle.Year} {row.Vehicle.Make} {row.Vehicle.Model}";
            sb.AppendLine(string.Join(",",
                row.Id,
                row.VehicleId,
                Csv(vehicleName),
                row.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Csv(row.Category.ToString()),
                Csv(row.Vendor),
                Dec(row.Amount),
                Csv(row.Notes)));
        }

        return new DataExportFile("FleetIQ_Expenses.csv", sb.ToString());
    }

    public async Task<DataExportFile> BuildMaintenanceRecordsCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.MaintenanceRecords
            .AsNoTracking()
            .Include(m => m.Vehicle)
            .OrderBy(m => m.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,VehicleId,Vehicle,ServiceName,LastCompletedDate,LastCompletedMileage,DueEveryMiles,DueEveryMonths,NextDueMileage,NextDueDate,Notes");

        foreach (var row in rows)
        {
            var vehicleName = row.Vehicle is null ? string.Empty : $"{row.Vehicle.Year} {row.Vehicle.Make} {row.Vehicle.Model}";
            sb.AppendLine(string.Join(",",
                row.Id,
                row.VehicleId,
                Csv(vehicleName),
                Csv(row.ServiceName),
                Csv(row.LastCompletedDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.LastCompletedMileage?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.DueEveryMiles?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.DueEveryMonths?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.NextDueMileage?.ToString(CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.NextDueDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? string.Empty),
                Csv(row.Notes)));
        }

        return new DataExportFile("FleetIQ_MaintenanceRecords.csv", sb.ToString());
    }

    public async Task<DataExportFile> BuildVehicleValueSnapshotsCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.VehicleValueSnapshots
            .AsNoTracking()
            .Include(v => v.Vehicle)
            .OrderBy(v => v.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,VehicleId,Vehicle,SnapshotDate,Mileage,TradeInValue,PrivatePartyValue,Source,Notes");

        foreach (var row in rows)
        {
            var vehicleName = row.Vehicle is null ? string.Empty : $"{row.Vehicle.Year} {row.Vehicle.Make} {row.Vehicle.Model}";
            sb.AppendLine(string.Join(",",
                row.Id,
                row.VehicleId,
                Csv(vehicleName),
                row.SnapshotDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                row.Mileage,
                Dec(row.TradeInValue),
                Dec(row.PrivatePartyValue),
                Csv(row.Source),
                Csv(row.Notes)));
        }

        return new DataExportFile("FleetIQ_VehicleValueSnapshots.csv", sb.ToString());
    }

    public async Task<DataExportFile> BuildListingSettingSnapshotsCsvAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        var rows = await db.ListingSettingSnapshots
            .AsNoTracking()
            .Include(l => l.Vehicle)
            .OrderBy(l => l.Id)
            .ToListAsync();

        var sb = new StringBuilder();
        sb.AppendLine("Id,VehicleId,Vehicle,SnapshotDate,DailyPrice,WeekendPrice,DynamicPricingEnabled,EarlyBirdDiscountPercent,WeeklyDiscountPercent,MonthlyDiscountPercent,MinimumTripDays,AdvanceNoticeHours,TripBufferHours,DeliveryEnabled,AirportDeliveryEnabled,MileageLimitPerDay,EarningsPlan,AvailabilityStatus,Notes");

        foreach (var row in rows)
        {
            var vehicleName = row.Vehicle is null ? string.Empty : $"{row.Vehicle.Year} {row.Vehicle.Make} {row.Vehicle.Model}";
            sb.AppendLine(string.Join(",",
                row.Id,
                row.VehicleId,
                Csv(vehicleName),
                row.SnapshotDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Dec(row.DailyPrice),
                Dec(row.WeekendPrice),
                row.DynamicPricingEnabled,
                Dec(row.EarlyBirdDiscountPercent),
                Dec(row.WeeklyDiscountPercent),
                Dec(row.MonthlyDiscountPercent),
                row.MinimumTripDays,
                row.AdvanceNoticeHours,
                row.TripBufferHours,
                row.DeliveryEnabled,
                row.AirportDeliveryEnabled,
                row.MileageLimitPerDay,
                Csv(row.EarningsPlan),
                Csv(row.AvailabilityStatus),
                Csv(row.Notes)));
        }

        return new DataExportFile("FleetIQ_ListingSettingSnapshots.csv", sb.ToString());
    }

    private static string Csv(string value)
    {
        var safe = value ?? string.Empty;
        return '"' + safe.Replace("\"", "\"\"") + '"';
    }

    private static string Dec(decimal value)
    {
        return value.ToString("0.00", CultureInfo.InvariantCulture);
    }
}

public sealed record DataExportFile(string FileName, string Content);

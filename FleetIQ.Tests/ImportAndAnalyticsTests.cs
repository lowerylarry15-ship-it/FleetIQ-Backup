using FleetIQ.Data;
using FleetIQ.Models;
using FleetIQ.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace FleetIQ.Tests;

public class ImportAndAnalyticsTests
{
    [Fact]
    public async Task TuroPreview_FlagsDuplicateRow_WithoutLoadingAllTripsInMemory()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"fleetiq-tests-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={dbPath}";
        var factory = new TestDbContextFactory(connectionString);

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
            var vehicle = new Vehicle
            {
                Year = 2022,
                Make = "Tesla",
                Model = "Model 3",
                Vin = "TESTVIN123",
                LicensePlate = "ABC123",
                PurchasePrice = 35000m,
                MonthlyPayment = 500m,
                InsuranceMonthly = 120m
            };
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync();

            db.Trips.Add(new Trip
            {
                VehicleId = vehicle.Id,
                BookingDate = new DateTime(2026, 1, 1),
                StartDate = new DateTime(2026, 1, 2),
                EndDate = new DateTime(2026, 1, 4),
                GrossTripPrice = 400m,
                TuroPayout = 300m,
                Reimbursements = 20m,
                MilesDriven = 250
            });
            await db.SaveChangesAsync();
        }

        var service = new TuroCsvImportService(factory, NullLogger<TuroCsvImportService>.Instance);
        var csv = """
            Vehicle,BookingDate,TripStartDate,TripEndDate,GrossTripPrice,TuroPayout,Reimbursements,MilesDriven,DeliveryEnabled,AirportDeliveryEnabled,GuestNotes
            2022 Tesla Model 3,2026-01-01,2026-01-02,2026-01-04,400,300,20,250,true,false,duplicate candidate
            """;

        var preview = await service.BuildPreviewAsync(csv);

        Assert.Empty(preview.InvalidRows);
        Assert.Empty(preview.ValidRows);
        Assert.Single(preview.DuplicateRows);

        File.Delete(dbPath);
    }

    [Fact]
    public async Task FleetAnalytics_ComputesSummary_FromCurrentMonthData()
    {
        var dbPath = Path.Combine(Path.GetTempPath(), $"fleetiq-tests-{Guid.NewGuid():N}.db");
        var connectionString = $"Data Source={dbPath}";
        var factory = new TestDbContextFactory(connectionString);

        var monthStart = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);

        await using (var db = await factory.CreateDbContextAsync())
        {
            await db.Database.MigrateAsync();
            var vehicle = new Vehicle
            {
                Year = 2021,
                Make = "Toyota",
                Model = "Camry",
                PurchasePrice = 25000m,
                PurchaseDate = DateOnly.FromDateTime(monthStart.AddYears(-1)),
                MonthlyPayment = 200m,
                InsuranceMonthly = 100m,
                CurrentMileage = 42000,
                Status = VehicleStatus.Active
            };
            db.Vehicles.Add(vehicle);
            await db.SaveChangesAsync();

            db.Trips.Add(new Trip
            {
                VehicleId = vehicle.Id,
                BookingDate = monthStart,
                StartDate = monthStart.AddDays(1),
                EndDate = monthStart.AddDays(3),
                GrossTripPrice = 450m,
                TuroPayout = 350m,
                Reimbursements = 20m,
                MilesDriven = 200
            });

            db.Expenses.Add(new Expense
            {
                VehicleId = vehicle.Id,
                Date = monthStart.AddDays(2),
                Category = ExpenseCategory.Cleaning,
                Amount = 50m
            });

            db.VehicleValueSnapshots.Add(new VehicleValueSnapshot
            {
                VehicleId = vehicle.Id,
                SnapshotDate = DateOnly.FromDateTime(monthStart),
                TradeInValue = 22000m,
                RetailValue = 24000m
            });

            await db.SaveChangesAsync();
        }

        var service = new FleetAnalyticsService(factory);
        var summary = await service.GetDashboardSummaryAsync();

        Assert.Equal(370m, summary.TotalRevenue);
        Assert.Equal(50m, summary.TotalExpenses);
        Assert.Equal(1, summary.ActiveVehicleCount);

        File.Delete(dbPath);
    }
}

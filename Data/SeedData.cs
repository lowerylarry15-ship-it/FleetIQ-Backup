using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Data;

public static class SeedData
{
    public static async Task InitializeAsync(AppDbContext db)
    {
        if (await db.Vehicles.AnyAsync())
        {
            return;
        }

        var camry = new Vehicle
        {
            Year = 2021,
            Make = "Toyota",
            Model = "Camry",
            Vin = "SAMPLEVIN000001",
            LicensePlate = "TURO101",
            CurrentMileage = 48200,
            PurchasePrice = 23500m,
            PurchaseDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-18)),
            MonthlyPayment = 389m,
            InsuranceMonthly = 155m,
            Status = VehicleStatus.Active,
            RegistrationExpiration = DateOnly.FromDateTime(DateTime.Today.AddMonths(5)),
            InspectionExpiration = DateOnly.FromDateTime(DateTime.Today.AddMonths(8))
        };

        var rav4 = new Vehicle
        {
            Year = 2022,
            Make = "Toyota",
            Model = "RAV4",
            Vin = "SAMPLEVIN000002",
            LicensePlate = "TURO202",
            CurrentMileage = 36100,
            PurchasePrice = 30200m,
            PurchaseDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-10)),
            MonthlyPayment = 515m,
            InsuranceMonthly = 184m,
            Status = VehicleStatus.Active,
            RegistrationExpiration = DateOnly.FromDateTime(DateTime.Today.AddMonths(7)),
            InspectionExpiration = DateOnly.FromDateTime(DateTime.Today.AddMonths(11))
        };

        db.Vehicles.AddRange(camry, rav4);
        await db.SaveChangesAsync();

        db.Trips.AddRange(
            new Trip { VehicleId = camry.Id, BookingDate = DateTime.Today.AddDays(-31), StartDate = DateTime.Today.AddDays(-21), EndDate = DateTime.Today.AddDays(-18), GrossTripPrice = 330m, TuroPayout = 251m, Reimbursements = 12m, MilesDriven = 315, DeliveryEnabled = false },
            new Trip { VehicleId = camry.Id, BookingDate = DateTime.Today.AddDays(-12), StartDate = DateTime.Today.AddDays(-8), EndDate = DateTime.Today.AddDays(-6), GrossTripPrice = 240m, TuroPayout = 184m, Reimbursements = 0m, MilesDriven = 188, DeliveryEnabled = true, AirportDeliveryEnabled = true },
            new Trip { VehicleId = rav4.Id, BookingDate = DateTime.Today.AddDays(-19), StartDate = DateTime.Today.AddDays(-10), EndDate = DateTime.Today.AddDays(-7), GrossTripPrice = 465m, TuroPayout = 361m, Reimbursements = 22m, MilesDriven = 276, DeliveryEnabled = true, AirportDeliveryEnabled = true },
            new Trip { VehicleId = rav4.Id, BookingDate = DateTime.Today.AddDays(-9), StartDate = DateTime.Today.AddDays(-4), EndDate = DateTime.Today.AddDays(-2), GrossTripPrice = 310m, TuroPayout = 238m, Reimbursements = 0m, MilesDriven = 155, DeliveryEnabled = false }
        );

        db.Expenses.AddRange(
            new Expense { VehicleId = camry.Id, Date = DateTime.Today.AddDays(-14), Category = ExpenseCategory.Cleaning, Vendor = "Local Detailer", Amount = 45m, Notes = "Post-trip cleaning" },
            new Expense { VehicleId = camry.Id, Date = DateTime.Today.AddDays(-5), Category = ExpenseCategory.CarWash, Vendor = "Monthly Wash", Amount = 29m, Notes = "Car wash subscription" },
            new Expense { VehicleId = rav4.Id, Date = DateTime.Today.AddDays(-11), Category = ExpenseCategory.Maintenance, Vendor = "Quick Lube", Amount = 82m, Notes = "Oil change" },
            new Expense { VehicleId = rav4.Id, Date = DateTime.Today.AddDays(-3), Category = ExpenseCategory.Cleaning, Vendor = "Local Detailer", Amount = 50m, Notes = "Interior cleaning" }
        );

        db.MaintenanceRecords.AddRange(
            new MaintenanceRecord { VehicleId = camry.Id, ServiceName = "Oil Change", LastCompletedDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-4)), LastCompletedMileage = 44500, DueEveryMiles = 5000, DueEveryMonths = 6, NextDueMileage = 49500, NextDueDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(2)) },
            new MaintenanceRecord { VehicleId = camry.Id, ServiceName = "Tire Rotation", LastCompletedDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-5)), LastCompletedMileage = 43000, DueEveryMiles = 6000, DueEveryMonths = 6, NextDueMileage = 49000, NextDueDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(1)) },
            new MaintenanceRecord { VehicleId = rav4.Id, ServiceName = "Brake Inspection", LastCompletedDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(-8)), LastCompletedMileage = 29000, DueEveryMiles = 10000, DueEveryMonths = 12, NextDueMileage = 39000, NextDueDate = DateOnly.FromDateTime(DateTime.Today.AddMonths(4)) }
        );

        db.VehicleValueSnapshots.AddRange(
            new VehicleValueSnapshot { VehicleId = camry.Id, SnapshotDate = DateOnly.FromDateTime(DateTime.Today), Mileage = camry.CurrentMileage, TradeInValue = 17100m, PrivatePartyValue = 18800m, Source = "Manual estimate", Notes = "Starter sample value" },
            new VehicleValueSnapshot { VehicleId = rav4.Id, SnapshotDate = DateOnly.FromDateTime(DateTime.Today), Mileage = rav4.CurrentMileage, TradeInValue = 24700m, PrivatePartyValue = 26800m, Source = "Manual estimate", Notes = "Starter sample value" }
        );

        db.ListingSettingSnapshots.AddRange(
            new ListingSettingSnapshot { VehicleId = camry.Id, SnapshotDate = DateTime.Today.AddDays(-30), DailyPrice = 62m, WeekendPrice = 78m, WeeklyDiscountPercent = 8m, MonthlyDiscountPercent = 20m, MinimumTripDays = 2, AdvanceNoticeHours = 12, TripBufferHours = 3, DeliveryEnabled = true, AirportDeliveryEnabled = true, MileageLimitPerDay = 200, EarningsPlan = "80", AvailabilityStatus = "Active" },
            new ListingSettingSnapshot { VehicleId = rav4.Id, SnapshotDate = DateTime.Today.AddDays(-30), DailyPrice = 84m, WeekendPrice = 105m, WeeklyDiscountPercent = 5m, MonthlyDiscountPercent = 15m, MinimumTripDays = 2, AdvanceNoticeHours = 12, TripBufferHours = 3, DeliveryEnabled = true, AirportDeliveryEnabled = true, MileageLimitPerDay = 200, EarningsPlan = "80", AvailabilityStatus = "Active" }
        );

        await db.SaveChangesAsync();
    }
}

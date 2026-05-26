using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class AppSettingsService(IDbContextFactory<AppDbContext> dbFactory)
{
    private static readonly SemaphoreSlim EnsureTableGate = new(1, 1);
    private static bool tableEnsured;

    public async Task<AppSetting> GetSettingsAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await EnsureTableAsync(db);

        var existing = await db.AppSettings
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync();
        if (existing is not null)
        {
            return existing;
        }

        var defaults = BuildDefaultSettings();
        db.AppSettings.Add(defaults);
        await db.SaveChangesAsync();
        return defaults;
    }

    public async Task<AppSetting> SaveSettingsAsync(AppSetting input)
    {
        await using var db = await dbFactory.CreateDbContextAsync();
        await EnsureTableAsync(db);

        var existing = await db.AppSettings
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync();
        if (existing is null)
        {
            existing = BuildDefaultSettings();
            db.AppSettings.Add(existing);
        }

        existing.DefaultDepreciationPerMile = input.DefaultDepreciationPerMile;
        existing.MaintenanceDueSoonMileageThreshold = input.MaintenanceDueSoonMileageThreshold;
        existing.MaintenanceDueSoonDaysThreshold = input.MaintenanceDueSoonDaysThreshold;
        existing.DefaultRepairReservePerMile = input.DefaultRepairReservePerMile;
        existing.DefaultCleaningCostPerTrip = input.DefaultCleaningCostPerTrip;
        existing.PreferredCurrencySymbol = input.PreferredCurrencySymbol.Trim();
        existing.DefaultMonthlyInsuranceAllocationMethod = input.DefaultMonthlyInsuranceAllocationMethod.Trim();
        existing.DefaultMonthlyPaymentAllocationMethod = input.DefaultMonthlyPaymentAllocationMethod.Trim();

        await db.SaveChangesAsync();
        return existing;
    }

    private static AppSetting BuildDefaultSettings()
    {
        return new AppSetting
        {
            DefaultDepreciationPerMile = 0.18m,
            MaintenanceDueSoonMileageThreshold = 500,
            MaintenanceDueSoonDaysThreshold = 30,
            DefaultRepairReservePerMile = 0.10m,
            DefaultCleaningCostPerTrip = 35m,
            PreferredCurrencySymbol = "$",
            DefaultMonthlyInsuranceAllocationMethod = "Per Vehicle",
            DefaultMonthlyPaymentAllocationMethod = "Per Vehicle"
        };
    }

    private static async Task EnsureTableAsync(AppDbContext db)
    {
        if (tableEnsured)
        {
            return;
        }

        await EnsureTableGate.WaitAsync();
        try
        {
            if (tableEnsured)
            {
                return;
            }

        const string sql = """
            CREATE TABLE IF NOT EXISTS "AppSettings" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_AppSettings" PRIMARY KEY AUTOINCREMENT,
                "DefaultDepreciationPerMile" REAL NOT NULL,
                "MaintenanceDueSoonMileageThreshold" INTEGER NOT NULL,
                "MaintenanceDueSoonDaysThreshold" INTEGER NOT NULL,
                "DefaultRepairReservePerMile" REAL NOT NULL,
                "DefaultCleaningCostPerTrip" REAL NOT NULL,
                "PreferredCurrencySymbol" TEXT NOT NULL,
                "DefaultMonthlyInsuranceAllocationMethod" TEXT NOT NULL,
                "DefaultMonthlyPaymentAllocationMethod" TEXT NOT NULL
            );
            """;

            await db.Database.ExecuteSqlRawAsync(sql);
            tableEnsured = true;
        }
        finally
        {
            EnsureTableGate.Release();
        }
    }
}

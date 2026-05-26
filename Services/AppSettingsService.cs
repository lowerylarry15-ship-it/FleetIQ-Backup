using FleetIQ.Data;
using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class AppSettingsService(IDbContextFactory<AppDbContext> dbFactory)
{
    public async Task<AppSetting> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var existing = await db.AppSettings
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            return existing;
        }

        var defaults = BuildDefaultSettings();
        db.AppSettings.Add(defaults);
        await db.SaveChangesAsync(cancellationToken);
        return defaults;
    }

    public async Task<AppSetting> SaveSettingsAsync(AppSetting input, CancellationToken cancellationToken = default)
    {
        await using var db = await dbFactory.CreateDbContextAsync(cancellationToken);

        var existing = await db.AppSettings
            .OrderBy(a => a.Id)
            .FirstOrDefaultAsync(cancellationToken);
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

        await db.SaveChangesAsync(cancellationToken);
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

}

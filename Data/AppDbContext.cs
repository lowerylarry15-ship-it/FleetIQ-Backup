using FleetIQ.Models;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<Trip> Trips => Set<Trip>();
    public DbSet<Expense> Expenses => Set<Expense>();
    public DbSet<MaintenanceRecord> MaintenanceRecords => Set<MaintenanceRecord>();
    public DbSet<ListingSettingSnapshot> ListingSettingSnapshots => Set<ListingSettingSnapshot>();
    public DbSet<VehicleValueSnapshot> VehicleValueSnapshots => Set<VehicleValueSnapshot>();
    public DbSet<VehicleMarketComp> VehicleMarketComps => Set<VehicleMarketComp>();
    public DbSet<BackupHistory> BackupHistories => Set<BackupHistory>();
    public DbSet<Recommendation> Recommendations => Set<Recommendation>();
    public DbSet<AppSetting> AppSettings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<Vehicle>()
            .HasMany(v => v.Trips)
            .WithOne(t => t.Vehicle)
            .HasForeignKey(t => t.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Vehicle>()
            .HasMany(v => v.Expenses)
            .WithOne(e => e.Vehicle)
            .HasForeignKey(e => e.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<Vehicle>()
            .HasMany(v => v.MaintenanceRecords)
            .WithOne(m => m.Vehicle)
            .HasForeignKey(m => m.VehicleId)
            .OnDelete(DeleteBehavior.Cascade);

        modelBuilder.Entity<VehicleValueSnapshot>()
            .HasMany(v => v.MarketComps)
            .WithOne(c => c.VehicleValueSnapshot)
            .HasForeignKey(c => c.VehicleValueSnapshotId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}

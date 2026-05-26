using FleetIQ.Components;
using FleetIQ.Data;
using FleetIQ.Services;
using Microsoft.AspNetCore.Hosting.StaticWebAssets;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
StaticWebAssetsLoader.UseStaticWebAssets(builder.Environment, builder.Configuration);

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddDbContextFactory<AppDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("DefaultConnection")));

builder.Services.AddScoped<FleetAnalyticsService>();
builder.Services.AddScoped<RecommendationService>();
builder.Services.AddScoped<LifecycleAdvisorService>();
builder.Services.AddScoped<ProfitIntelligenceService>();
builder.Services.AddScoped<MonthlyReportService>();
builder.Services.AddScoped<DashboardService>();
builder.Services.AddScoped<DataExportService>();
builder.Services.AddScoped<TuroCsvImportService>();
builder.Services.AddScoped<ExpenseCsvImportService>();
builder.Services.AddScoped<MaintenanceCsvImportService>();
builder.Services.AddScoped<DataQualityService>();
builder.Services.AddScoped<AppSettingsService>();
builder.Services.AddScoped<DatabaseBackupService>();
builder.Services.AddScoped<OnboardingService>();
builder.Services.AddScoped<VehicleImageService>();
builder.Services.AddScoped<ValuationResearchService>();
builder.Services.AddScoped<ValuationQualityService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();
app.UseAntiforgery();
app.MapStaticAssets();

using (var scope = app.Services.CreateScope())
{
    var dbFactory = scope.ServiceProvider.GetRequiredService<IDbContextFactory<AppDbContext>>();
    await using var db = await dbFactory.CreateDbContextAsync();
    await db.Database.EnsureCreatedAsync();
    await EnsureVehicleSchemaAsync(db);
    await EnsureValuationResearchSchemaAsync(db);
    await db.Database.ExecuteSqlRawAsync("""
        CREATE TABLE IF NOT EXISTS "BackupHistories" (
            "Id" INTEGER NOT NULL CONSTRAINT "PK_BackupHistories" PRIMARY KEY AUTOINCREMENT,
            "BackupDateTime" TEXT NOT NULL,
            "BackupFileName" TEXT NOT NULL,
            "BackupType" TEXT NOT NULL,
            "FileSizeBytes" INTEGER NULL,
            "Notes" TEXT NOT NULL
        );
        """);
    await SeedData.InitializeAsync(db);
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

static async Task EnsureVehicleSchemaAsync(AppDbContext db)
{
    var existingColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    await db.Database.OpenConnectionAsync();
    await using (var command = db.Database.GetDbConnection().CreateCommand())
    {
        command.CommandText = "PRAGMA table_info(\"Vehicles\");";
        await using var reader = await command.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            existingColumns.Add(reader.GetString(1));
        }
    }

    var alterations = new[]
    {
        ("Color", "ALTER TABLE \"Vehicles\" ADD COLUMN \"Color\" TEXT NULL;"),
        ("BodyType", "ALTER TABLE \"Vehicles\" ADD COLUMN \"BodyType\" INTEGER NULL;"),
        ("CustomPhotoPath", "ALTER TABLE \"Vehicles\" ADD COLUMN \"CustomPhotoPath\" TEXT NULL;")
    };

    foreach (var (columnName, sql) in alterations)
    {
        if (!existingColumns.Contains(columnName))
        {
            await db.Database.ExecuteSqlRawAsync(sql);
        }
    }

    await db.Database.CloseConnectionAsync();
}

static async Task EnsureValuationResearchSchemaAsync(AppDbContext db)
{
    var snapshotColumns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    var compTableExists = false;

    await db.Database.OpenConnectionAsync();
    await using (var snapshotCommand = db.Database.GetDbConnection().CreateCommand())
    {
        snapshotCommand.CommandText = "PRAGMA table_info(\"VehicleValueSnapshots\");";
        await using var reader = await snapshotCommand.ExecuteReaderAsync();

        while (await reader.ReadAsync())
        {
            snapshotColumns.Add(reader.GetString(1));
        }
    }

    await using (var existsCommand = db.Database.GetDbConnection().CreateCommand())
    {
        existsCommand.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'VehicleMarketComps';";
        var count = Convert.ToInt32(await existsCommand.ExecuteScalarAsync());
        compTableExists = count > 0;
    }

    var snapshotAlterations = new[]
    {
        ("RetailValue", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"RetailValue\" TEXT NULL;"),
        ("ValueSource", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"ValueSource\" TEXT NULL;"),
        ("SourceUrl", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"SourceUrl\" TEXT NULL;"),
        ("SourceDate", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"SourceDate\" TEXT NULL;"),
        ("SourceMileage", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"SourceMileage\" INTEGER NULL;"),
        ("Condition", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"Condition\" TEXT NULL;"),
        ("ConfidenceLevel", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"ConfidenceLevel\" TEXT NULL;"),
        ("SourceNotes", "ALTER TABLE \"VehicleValueSnapshots\" ADD COLUMN \"SourceNotes\" TEXT NULL;")
    };

    foreach (var (columnName, sql) in snapshotAlterations)
    {
        if (!snapshotColumns.Contains(columnName))
        {
            await db.Database.ExecuteSqlRawAsync(sql);
        }
    }

    if (!compTableExists)
    {
        await db.Database.ExecuteSqlRawAsync("""
            CREATE TABLE IF NOT EXISTS "VehicleMarketComps" (
                "Id" INTEGER NOT NULL CONSTRAINT "PK_VehicleMarketComps" PRIMARY KEY AUTOINCREMENT,
                "VehicleValueSnapshotId" INTEGER NOT NULL,
                "Source" TEXT NOT NULL,
                "ListingUrl" TEXT NOT NULL,
                "ListingPrice" TEXT NOT NULL,
                "Mileage" INTEGER NOT NULL,
                "Year" INTEGER NOT NULL,
                "Make" TEXT NOT NULL,
                "Model" TEXT NOT NULL,
                "Trim" TEXT NOT NULL,
                "DistanceLocation" TEXT NOT NULL,
                "Notes" TEXT NOT NULL,
                CONSTRAINT "FK_VehicleMarketComps_VehicleValueSnapshots_VehicleValueSnapshotId" FOREIGN KEY ("VehicleValueSnapshotId") REFERENCES "VehicleValueSnapshots" ("Id") ON DELETE CASCADE
            );
            """);
    }

    await db.Database.CloseConnectionAsync();
}

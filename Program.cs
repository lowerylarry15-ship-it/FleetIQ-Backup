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
    await db.Database.MigrateAsync();
    await SeedData.InitializeAsync(db);
}

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

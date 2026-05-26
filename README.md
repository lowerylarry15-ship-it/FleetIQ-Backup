# FleetIQ

FleetIQ is an ASP.NET Core Razor Components app for rental-fleet tracking, analytics, imports, recommendations, and backup management.

## Compatibility

- .NET SDK pinned via `global.json` (`10.0.300`)
- Target framework: `net10.0`
- EF Core packages aligned to `10.0.8`

## Data and Migrations

- App startup applies migrations with `db.Database.MigrateAsync()`
- Migration files live in `/Migrations`
- No runtime schema patching (`ALTER TABLE` / `CREATE TABLE`) is used in service startup paths

## Build and Test

```bash
dotnet build FleetIQ.slnx
dotnet test FleetIQ.slnx
```

## High-Level Service Boundaries

- `Services/*CsvImportService`: CSV validation, preview, duplicate detection, and transactional import
- `FleetAnalyticsService` / `DashboardService`: fleet-level and vehicle-level metrics
- `RecommendationService`: recommendation generation from analytics outputs
- `DatabaseBackupService`: SQLite backup generation, verification, and backup history retention

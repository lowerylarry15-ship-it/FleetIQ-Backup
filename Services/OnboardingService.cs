using FleetIQ.Data;
using Microsoft.EntityFrameworkCore;

namespace FleetIQ.Services;

public class OnboardingService(
    IDbContextFactory<AppDbContext> dbFactory,
    DataQualityService dataQualityService)
{
    public async Task<OnboardingReport> GetReportAsync()
    {
        await using var db = await dbFactory.CreateDbContextAsync();

        var hasVehicle = await db.Vehicles.AnyAsync();
        var hasValueSnapshot = await db.VehicleValueSnapshots.AnyAsync();
        var hasListingSnapshot = await db.ListingSettingSnapshots.AnyAsync();
        var hasMaintenanceRecord = await db.MaintenanceRecords.AnyAsync();
        var hasTrip = await db.Trips.AnyAsync();
        var hasExpense = await db.Expenses.AnyAsync();
        var hasBackupHistory = await db.BackupHistories.AnyAsync();

        var dataQualityReport = await dataQualityService.GetReportAsync();
        var hasCriticalDataIssues = dataQualityReport.CriticalIssues > 0;

        var steps = new List<OnboardingStep>
        {
            new()
            {
                StepNumber = 1,
                Title = "Add first vehicle",
                ShortExplanation = "Create your first vehicle profile with core details.",
                WhyItMatters = "Everything in FleetIQ is tied to a vehicle record.",
                Status = hasVehicle ? OnboardingStepStatus.Completed : OnboardingStepStatus.NotStarted,
                Actions = [new OnboardingActionLink("Go to Add Vehicle", "/vehicles/add")]
            },
            new()
            {
                StepNumber = 2,
                Title = "Add vehicle value/depreciation snapshot",
                ShortExplanation = "Capture a baseline market value and mileage snapshot.",
                WhyItMatters = "Value history improves lifecycle and profitability insights.",
                Status = EvaluateDependentStep(hasVehicle, hasValueSnapshot),
                Actions = [new OnboardingActionLink("Go to Add Value Snapshot", "/values/add")]
            },
            new()
            {
                StepNumber = 3,
                Title = "Add Turo listing settings snapshot",
                ShortExplanation = "Record pricing, discounts, and listing configuration.",
                WhyItMatters = "Listing settings help explain income and demand trends.",
                Status = EvaluateDependentStep(hasVehicle, hasListingSnapshot),
                Actions = [new OnboardingActionLink("Go to Add Listing Snapshot", "/listing-settings/add")]
            },
            new()
            {
                StepNumber = 4,
                Title = "Add maintenance record",
                ShortExplanation = "Add at least one service baseline for each active vehicle.",
                WhyItMatters = "Maintenance history powers due-soon and overdue alerts.",
                Status = EvaluateDependentStep(hasVehicle, hasMaintenanceRecord),
                Actions = [new OnboardingActionLink("Go to Add Maintenance", "/maintenance-records/add")]
            },
            new()
            {
                StepNumber = 5,
                Title = "Add first trip manually or go to CSV import",
                ShortExplanation = "Record your first trip, either one-by-one or in bulk.",
                WhyItMatters = "Trips drive payout, utilization, and monthly reporting.",
                Status = EvaluateDependentStep(hasVehicle, hasTrip),
                Actions =
                [
                    new OnboardingActionLink("Add Trip Manually", "/trips/add"),
                    new OnboardingActionLink("Open CSV Import", "/data-management")
                ]
            },
            new()
            {
                StepNumber = 6,
                Title = "Add first expense",
                ShortExplanation = "Log one real expense to establish cost tracking.",
                WhyItMatters = "Expenses are required for true profit visibility.",
                Status = EvaluateDependentStep(hasVehicle, hasExpense),
                Actions = [new OnboardingActionLink("Go to Add Expense", "/expenses/add")]
            },
            new()
            {
                StepNumber = 7,
                Title = "Review Data Quality",
                ShortExplanation = "Run the checklist and fix critical setup issues.",
                WhyItMatters = "Cleaner data makes all analytics and alerts more reliable.",
                Status = EvaluateDataQualityStep(hasVehicle, hasCriticalDataIssues),
                Actions = [new OnboardingActionLink("Open Data Quality", "/data-quality")]
            },
            new()
            {
                StepNumber = 8,
                Title = "Open Dashboard",
                ShortExplanation = "Use the dashboard for a top-level business snapshot.",
                WhyItMatters = "It centralizes KPI trends, alerts, and action links.",
                Status = hasVehicle ? OnboardingStepStatus.Completed : OnboardingStepStatus.NotStarted,
                Actions = [new OnboardingActionLink("Open Dashboard", "/")]
            },
            new()
            {
                StepNumber = 9,
                Title = "Review Profit Intelligence",
                ShortExplanation = "Analyze income, cost, and efficiency by vehicle and trip.",
                WhyItMatters = "This helps identify profitable patterns and weak spots.",
                Status = EvaluateProfitIntelligenceStep(hasVehicle, hasTrip, hasExpense, hasValueSnapshot, hasListingSnapshot, hasCriticalDataIssues),
                Actions = [new OnboardingActionLink("Open Profit Intelligence", "/profit-intelligence")]
            },
            new()
            {
                StepNumber = 10,
                Title = "Review Lifecycle Advisor",
                ShortExplanation = "Check keep/sell/replace guidance for each vehicle.",
                WhyItMatters = "Lifecycle review improves long-term fleet ROI decisions.",
                Status = EvaluateLifecycleStep(hasVehicle, hasValueSnapshot, hasExpense),
                Actions = [new OnboardingActionLink("Open Lifecycle Advisor", "/lifecycle-advisor")]
            },
            new()
            {
                StepNumber = 11,
                Title = "Open Monthly Reports",
                ShortExplanation = "Review monthly owner-level performance summaries.",
                WhyItMatters = "Monthly reporting is key for tracking profitability over time.",
                Status = EvaluateMonthlyReportsStep(hasVehicle, hasTrip, hasExpense),
                Actions = [new OnboardingActionLink("Open Monthly Reports", "/monthly-reports")]
            },
            new()
            {
                StepNumber = 12,
                Title = "Export backup from Data Management",
                ShortExplanation = "Manually download a full database backup file.",
                WhyItMatters = "Backups protect against accidental data loss.",
                Status = hasBackupHistory ? OnboardingStepStatus.Completed : OnboardingStepStatus.NeedsAttention,
                Actions = [new OnboardingActionLink("Open Data Management", "/data-management")]
            }
        };

        return new OnboardingReport
        {
            HasAnyVehicles = hasVehicle,
            CoreSetupComplete = steps.Take(7).All(s => s.Status == OnboardingStepStatus.Completed),
            Steps = steps,
            CompletedCount = steps.Count(s => s.Status == OnboardingStepStatus.Completed),
            NeedsAttentionCount = steps.Count(s => s.Status == OnboardingStepStatus.NeedsAttention),
            NotStartedCount = steps.Count(s => s.Status == OnboardingStepStatus.NotStarted)
        };
    }

    private static OnboardingStepStatus EvaluateDependentStep(bool hasVehicle, bool hasStepData)
    {
        if (!hasVehicle)
        {
            return OnboardingStepStatus.NotStarted;
        }

        return hasStepData ? OnboardingStepStatus.Completed : OnboardingStepStatus.NeedsAttention;
    }

    private static OnboardingStepStatus EvaluateDataQualityStep(bool hasVehicle, bool hasCriticalDataIssues)
    {
        if (!hasVehicle)
        {
            return OnboardingStepStatus.NotStarted;
        }

        return hasCriticalDataIssues ? OnboardingStepStatus.NeedsAttention : OnboardingStepStatus.Completed;
    }

    private static OnboardingStepStatus EvaluateProfitIntelligenceStep(
        bool hasVehicle,
        bool hasTrip,
        bool hasExpense,
        bool hasValueSnapshot,
        bool hasListingSnapshot,
        bool hasCriticalDataIssues)
    {
        if (!hasVehicle)
        {
            return OnboardingStepStatus.NotStarted;
        }

        var baselineReady = hasTrip && hasExpense && hasValueSnapshot && hasListingSnapshot;
        if (!baselineReady)
        {
            return OnboardingStepStatus.NeedsAttention;
        }

        return hasCriticalDataIssues ? OnboardingStepStatus.NeedsAttention : OnboardingStepStatus.Completed;
    }

    private static OnboardingStepStatus EvaluateLifecycleStep(bool hasVehicle, bool hasValueSnapshot, bool hasExpense)
    {
        if (!hasVehicle)
        {
            return OnboardingStepStatus.NotStarted;
        }

        return hasValueSnapshot && hasExpense
            ? OnboardingStepStatus.Completed
            : OnboardingStepStatus.NeedsAttention;
    }

    private static OnboardingStepStatus EvaluateMonthlyReportsStep(bool hasVehicle, bool hasTrip, bool hasExpense)
    {
        if (!hasVehicle)
        {
            return OnboardingStepStatus.NotStarted;
        }

        return hasTrip || hasExpense
            ? OnboardingStepStatus.Completed
            : OnboardingStepStatus.NeedsAttention;
    }
}

public class OnboardingReport
{
    public bool HasAnyVehicles { get; set; }
    public bool CoreSetupComplete { get; set; }
    public List<OnboardingStep> Steps { get; set; } = new();
    public int CompletedCount { get; set; }
    public int NeedsAttentionCount { get; set; }
    public int NotStartedCount { get; set; }
}

public class OnboardingStep
{
    public int StepNumber { get; set; }
    public string Title { get; set; } = string.Empty;
    public string ShortExplanation { get; set; } = string.Empty;
    public string WhyItMatters { get; set; } = string.Empty;
    public OnboardingStepStatus Status { get; set; }
    public List<OnboardingActionLink> Actions { get; set; } = new();
}

public class OnboardingActionLink(string text, string href)
{
    public string Text { get; set; } = text;
    public string Href { get; set; } = href;
}

public enum OnboardingStepStatus
{
    Completed,
    NeedsAttention,
    NotStarted
}

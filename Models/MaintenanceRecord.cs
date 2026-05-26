using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class MaintenanceRecord
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    [Required, MaxLength(120)]
    public string ServiceName { get; set; } = string.Empty;

    public DateOnly? LastCompletedDate { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Last completed mileage cannot be negative.")]
    public int? LastCompletedMileage { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Due mileage cannot be negative.")]
    public int? DueEveryMiles { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Due months cannot be negative.")]
    public int? DueEveryMonths { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Due mileage cannot be negative.")]
    public int? NextDueMileage { get; set; }
    public DateOnly? NextDueDate { get; set; }

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public MaintenanceStatus GetStatus(int currentMileage, DateOnly today)
    {
        var overdueByMileage = NextDueMileage.HasValue && currentMileage >= NextDueMileage.Value;
        var dueSoonByMileage = NextDueMileage.HasValue && currentMileage >= NextDueMileage.Value - 500;
        var overdueByDate = NextDueDate.HasValue && today >= NextDueDate.Value;
        var dueSoonByDate = NextDueDate.HasValue && today >= NextDueDate.Value.AddDays(-30);

        if (overdueByMileage || overdueByDate)
        {
            return MaintenanceStatus.Overdue;
        }

        if (dueSoonByMileage || dueSoonByDate)
        {
            return MaintenanceStatus.DueSoon;
        }

        return MaintenanceStatus.Good;
    }
}

public enum MaintenanceStatus
{
    Good,
    DueSoon,
    Overdue,
    Completed,
    InShop
}

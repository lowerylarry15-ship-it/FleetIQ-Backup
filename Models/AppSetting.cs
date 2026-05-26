using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class AppSetting
{
    public int Id { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Default depreciation per mile cannot be negative.")]
    public decimal DefaultDepreciationPerMile { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Maintenance due soon mileage threshold cannot be negative.")]
    public int MaintenanceDueSoonMileageThreshold { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Maintenance due soon days threshold cannot be negative.")]
    public int MaintenanceDueSoonDaysThreshold { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Default repair reserve per mile cannot be negative.")]
    public decimal DefaultRepairReservePerMile { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Default cleaning cost per trip cannot be negative.")]
    public decimal DefaultCleaningCostPerTrip { get; set; }

    [Required(ErrorMessage = "Preferred currency symbol is required.")]
    [MaxLength(10, ErrorMessage = "Preferred currency symbol must be 10 characters or fewer.")]
    public string PreferredCurrencySymbol { get; set; } = "$";

    [Required(ErrorMessage = "Default monthly insurance allocation method is required.")]
    [MaxLength(50, ErrorMessage = "Insurance allocation method must be 50 characters or fewer.")]
    public string DefaultMonthlyInsuranceAllocationMethod { get; set; } = "Per Vehicle";

    [Required(ErrorMessage = "Default monthly payment allocation method is required.")]
    [MaxLength(50, ErrorMessage = "Payment allocation method must be 50 characters or fewer.")]
    public string DefaultMonthlyPaymentAllocationMethod { get; set; } = "Per Vehicle";
}

using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class Vehicle : IValidatableObject
{
    public int Id { get; set; }

    [Range(1990, 2100, ErrorMessage = "Vehicle year must be between 1990 and 2100.")]
    public int Year { get; set; }

    [Required(ErrorMessage = "Make is required.")]
    [RegularExpression(@".*\S.*", ErrorMessage = "Make cannot be blank.")]
    [MaxLength(80, ErrorMessage = "Make must be 80 characters or fewer.")]
    public string Make { get; set; } = string.Empty;

    [Required(ErrorMessage = "Model is required.")]
    [RegularExpression(@".*\S.*", ErrorMessage = "Model cannot be blank.")]
    [MaxLength(80, ErrorMessage = "Model must be 80 characters or fewer.")]
    public string Model { get; set; } = string.Empty;

    [MaxLength(40, ErrorMessage = "Color must be 40 characters or fewer.")]
    public string? Color { get; set; }

    public VehicleBodyType? BodyType { get; set; }

    [MaxLength(260, ErrorMessage = "Custom photo path must be 260 characters or fewer.")]
    public string? CustomPhotoPath { get; set; }

    [MaxLength(40, ErrorMessage = "VIN must be 40 characters or fewer.")]
    public string Vin { get; set; } = string.Empty;

    [MaxLength(20, ErrorMessage = "License plate must be 20 characters or fewer.")]
    public string LicensePlate { get; set; } = string.Empty;

    [Range(0, int.MaxValue, ErrorMessage = "Current mileage cannot be negative.")]
    public int CurrentMileage { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Purchase price cannot be negative.")]
    public decimal PurchasePrice { get; set; }

    public DateOnly PurchaseDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Monthly payment cannot be negative.")]
    public decimal MonthlyPayment { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Insurance monthly cost cannot be negative.")]
    public decimal InsuranceMonthly { get; set; }

    public VehicleStatus Status { get; set; } = VehicleStatus.Active;
    public DateOnly? RegistrationExpiration { get; set; }
    public DateOnly? InspectionExpiration { get; set; }

    public List<Trip> Trips { get; set; } = new();
    public List<Expense> Expenses { get; set; } = new();
    public List<MaintenanceRecord> MaintenanceRecords { get; set; } = new();
    public List<ListingSettingSnapshot> ListingSettingSnapshots { get; set; } = new();
    public List<VehicleValueSnapshot> ValueSnapshots { get; set; } = new();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var latestAllowedYear = DateTime.Today.Year + 1;
        if (Year < 1990 || Year > latestAllowedYear)
        {
            yield return new ValidationResult(
                $"Vehicle year must be between 1990 and {latestAllowedYear}.",
                new[] { nameof(Year) });
        }

        if (!string.IsNullOrEmpty(Vin) && string.IsNullOrWhiteSpace(Vin))
        {
            yield return new ValidationResult(
                "VIN cannot be blank when provided.",
                new[] { nameof(Vin) });
        }
    }
}

public enum VehicleStatus
{
    Active,
    Inactive,
    Maintenance,
    Sold
}

public enum VehicleBodyType
{
    Sedan,
    SUV,
    Truck,
    Minivan,
    Coupe,
    Hatchback,
    Van,
    Other
}

using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class Trip : IValidatableObject
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateTime BookingDate { get; set; } = DateTime.Today;
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today.AddDays(1);

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Gross trip price cannot be negative.")]
    public decimal GrossTripPrice { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Turo payout cannot be negative.")]
    public decimal TuroPayout { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Reimbursements cannot be negative.")]
    public decimal Reimbursements { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Miles driven cannot be negative.")]
    public int MilesDriven { get; set; }

    public bool DeliveryEnabled { get; set; }
    public bool AirportDeliveryEnabled { get; set; }

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;

    public int TripDays => Math.Max(1, (EndDate.Date - StartDate.Date).Days);
    public decimal TotalIncome => TuroPayout + Reimbursements;

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (EndDate.Date < StartDate.Date)
        {
            yield return new ValidationResult(
                "Trip end date cannot be before trip start date.",
                new[] { nameof(EndDate), nameof(StartDate) });
        }
    }
}

using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class ListingSettingSnapshot
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateTime SnapshotDate { get; set; } = DateTime.Today;

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Daily price cannot be negative.")]
    public decimal DailyPrice { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Weekend price cannot be negative.")]
    public decimal WeekendPrice { get; set; }

    public bool DynamicPricingEnabled { get; set; }

    [Range(typeof(decimal), "0", "100", ErrorMessage = "Discounts should be between 0 and 100.")]
    public decimal EarlyBirdDiscountPercent { get; set; }

    [Range(typeof(decimal), "0", "100", ErrorMessage = "Discounts should be between 0 and 100.")]
    public decimal WeeklyDiscountPercent { get; set; }

    [Range(typeof(decimal), "0", "100", ErrorMessage = "Discounts should be between 0 and 100.")]
    public decimal MonthlyDiscountPercent { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Minimum trip days cannot be negative.")]
    public int MinimumTripDays { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Advance notice hours cannot be negative.")]
    public int AdvanceNoticeHours { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Trip buffer hours cannot be negative.")]
    public int TripBufferHours { get; set; }

    public bool DeliveryEnabled { get; set; }
    public bool AirportDeliveryEnabled { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Mileage limit cannot be negative.")]
    public int MileageLimitPerDay { get; set; }

    [MaxLength(40)]
    public string EarningsPlan { get; set; } = string.Empty;

    [MaxLength(40)]
    public string AvailabilityStatus { get; set; } = string.Empty;

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;
}

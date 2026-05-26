using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class VehicleMarketComp
{
    public int Id { get; set; }

    public int VehicleValueSnapshotId { get; set; }
    public VehicleValueSnapshot? VehicleValueSnapshot { get; set; }

    [Required(ErrorMessage = "Source is required.")]
    [MaxLength(120, ErrorMessage = "Source must be 120 characters or fewer.")]
    public string Source { get; set; } = string.Empty;

    [MaxLength(500, ErrorMessage = "Listing URL must be 500 characters or fewer.")]
    public string ListingUrl { get; set; } = string.Empty;

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Listing price cannot be negative.")]
    public decimal ListingPrice { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Mileage cannot be negative.")]
    public int Mileage { get; set; }

    [Range(1990, 2100, ErrorMessage = "Year must be between 1990 and 2100.")]
    public int Year { get; set; }

    [MaxLength(80, ErrorMessage = "Make must be 80 characters or fewer.")]
    public string Make { get; set; } = string.Empty;

    [MaxLength(80, ErrorMessage = "Model must be 80 characters or fewer.")]
    public string Model { get; set; } = string.Empty;

    [MaxLength(80, ErrorMessage = "Trim must be 80 characters or fewer.")]
    public string Trim { get; set; } = string.Empty;

    [MaxLength(120, ErrorMessage = "Distance/location must be 120 characters or fewer.")]
    public string DistanceLocation { get; set; } = string.Empty;

    [MaxLength(1000, ErrorMessage = "Notes must be 1000 characters or fewer.")]
    public string Notes { get; set; } = string.Empty;
}
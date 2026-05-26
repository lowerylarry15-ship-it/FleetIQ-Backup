using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class VehicleValueSnapshot
{
    public int Id { get; set; }
    public int VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }
    public List<VehicleMarketComp> MarketComps { get; set; } = new();

    public DateOnly SnapshotDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);

    [Range(0, int.MaxValue, ErrorMessage = "Mileage cannot be negative.")]
    public int Mileage { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Trade-in value cannot be negative.")]
    public decimal TradeInValue { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Private-party value cannot be negative.")]
    public decimal PrivatePartyValue { get; set; }

    [Range(typeof(decimal), "0", "999999999999999999", ErrorMessage = "Retail value cannot be negative.")]
    public decimal? RetailValue { get; set; }

    [MaxLength(80)]
    public string Source { get; set; } = string.Empty;

    [MaxLength(120)]
    public string? ValueSource { get; set; }

    [MaxLength(500)]
    public string? SourceUrl { get; set; }

    public DateOnly? SourceDate { get; set; }

    [Range(0, int.MaxValue, ErrorMessage = "Source mileage cannot be negative.")]
    public int? SourceMileage { get; set; }

    [MaxLength(40)]
    public string? Condition { get; set; }

    [MaxLength(40)]
    public string? ConfidenceLevel { get; set; }

    [MaxLength(1000)]
    public string? SourceNotes { get; set; }

    [MaxLength(500)]
    public string Notes { get; set; } = string.Empty;
}

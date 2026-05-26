using System.ComponentModel.DataAnnotations;

namespace FleetIQ.Models;

public class Recommendation
{
    public int Id { get; set; }
    public int? VehicleId { get; set; }
    public Vehicle? Vehicle { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    [MaxLength(120)]
    public string Title { get; set; } = string.Empty;

    [MaxLength(2000)]
    public string Reasoning { get; set; } = string.Empty;

    [MaxLength(80)]
    public string Category { get; set; } = string.Empty;

    public RecommendationSeverity Severity { get; set; } = RecommendationSeverity.Info;
    public decimal Confidence { get; set; }
}

public enum RecommendationSeverity
{
    Info,
    Warning,
    Critical,
    Positive
}

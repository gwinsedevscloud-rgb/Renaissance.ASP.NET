using System.Text.Json.Serialization;

namespace Renaissance.Domain.Entities;

public class Optometrist : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }

    [JsonIgnore]
    public Patient? Patient { get; set; }

    public string? VisualAcuityRight { get; set; }
    public string? VisualAcuityLeft { get; set; }
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> Services { get; set; } = [];
    public List<string> Medications { get; set; } = [];
    public bool? GlassesDispensed { get; set; }
    public bool? Referred { get; set; }
    /// <summary>Eye pressure in mmHg.</summary>
    public decimal? TonometryRight { get; set; }
    public decimal? TonometryLeft { get; set; }
    /// <summary>The surgery recommended (Vision First Plus), or null when none was.</summary>
    public string? RecommendedSurgery { get; set; }
    public bool? SurgeryAccepted { get; set; }
    public string? SurgeryRefusalReason { get; set; }
}

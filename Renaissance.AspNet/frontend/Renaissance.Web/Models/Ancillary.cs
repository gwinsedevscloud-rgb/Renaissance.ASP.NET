using System.ComponentModel.DataAnnotations;

namespace Renaissance.Web.Models;

public class Ancillary : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }
    public Patient? Patient { get; set; }

    public List<string> Services { get; set; } = [];

    [Display(Name = "Pregnancy Status")]
    [MaxLength(50)]
    public string? PregnancyStatus { get; set; }

    public int? CondomsDispensed { get; set; }
    public bool? DewormingGiven { get; set; }
    public bool? NetDispensed { get; set; }

    /// <summary>What was given out, then the services, in one line.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Summary => string.Join(", ", new[]
    {
        CondomsDispensed is > 0 ? $"{CondomsDispensed} condoms" : null,
        DewormingGiven == true ? "Deworming tablet" : null,
        NetDispensed == true ? "Net" : null
    }.OfType<string>().Concat(Services.Take(3)));
}

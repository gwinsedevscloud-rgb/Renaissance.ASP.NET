namespace Renaissance.Domain.Entities;

/// <summary>A medicine staff may prescribe and give on one outreach. Switched off rather than deleted, so old records still make sense.</summary>
public class ProgramDrug : AuditEntity
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public CareProgram? CareProgram { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>Names this medicine was listed under before, still used by tablets that have not refreshed.</summary>
    public List<string> PreviousNames { get; set; } = [];
}

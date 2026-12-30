using Renaissance.Domain.Entities;

namespace Renaissance.Application.DTOs;

/// <summary>What was measured and tested before the patient reached the clinician or the pharmacist.</summary>
public class PatientChecksDto
{
    /// <summary>Null when the age was not recorded.</summary>
    public int? AgeYears { get; set; }
    /// <summary>Newest first. More than one when the patient was checked again.</summary>
    public List<Triage> Vitals { get; set; } = [];
    /// <summary>Newest first.</summary>
    public List<Laboratory> Tests { get; set; } = [];
    /// <summary>The tests above with a positive result.</summary>
    public List<Guid> PositiveTestIds { get; set; } = [];
    public bool WaitingForTriage { get; set; }
    public bool WaitingForLaboratory { get; set; }
}

namespace Renaissance.Web.Models;

/// <summary>What was measured and tested before the patient reached the clinician or the pharmacist.</summary>
public class PatientChecks
{
    public int? AgeYears { get; set; }
    /// <summary>Newest first.</summary>
    public List<Triage> Vitals { get; set; } = [];
    /// <summary>Newest first.</summary>
    public List<Laboratory> Tests { get; set; } = [];
    public List<Guid> PositiveTestIds { get; set; } = [];
    public bool WaitingForTriage { get; set; }
    public bool WaitingForLaboratory { get; set; }
}

using Renaissance.Application.Common;

namespace Renaissance.Web.Models;

public class ProgramDrug : ListedDrug
{
    public Guid Id { get; set; }
    public bool IsActive { get; set; } = true;
}

/// <summary>What the pharmacist sees about the consultation behind a prescription.</summary>
public class PharmacyConsultation
{
    public Guid Id { get; set; }
    public DateTime? Date { get; set; }
    public string? Clinician { get; set; }
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
}

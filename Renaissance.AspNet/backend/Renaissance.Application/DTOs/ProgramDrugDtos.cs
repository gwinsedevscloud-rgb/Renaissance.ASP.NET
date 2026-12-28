using Renaissance.Application.Common;

namespace Renaissance.Application.DTOs;

public class ProgramDrugDto : ListedDrug
{
    public Guid Id { get; set; }
    public bool IsActive { get; set; }
}

public class SaveProgramDrugRequest : ListedDrug
{
    public bool IsActive { get; set; } = true;
}

/// <summary>What the pharmacist sees about the consultation behind a prescription.</summary>
public class PharmacyConsultationDto
{
    public Guid Id { get; set; }
    public DateTime? Date { get; set; }
    public string? Clinician { get; set; }
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
}

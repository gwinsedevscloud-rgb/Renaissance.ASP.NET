using Renaissance.Application.Common;

namespace Renaissance.Web.Models;

public class ProgramDrug : ListedDrug
{
    public Guid Id { get; set; }
    public bool IsActive { get; set; } = true;
}

public enum DrugImportAction
{
    Add,
    Change,
    Same,
    Skip
}

/// <summary>What importing an Excel list does with one of its rows.</summary>
public class DrugImportLine
{
    public int Row { get; set; }
    public DrugImportAction Action { get; set; }
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string? Note { get; set; }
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

using System.Text.Json.Serialization;
using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

public class PharmacyPrescription : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }

    [JsonIgnore]
    public Patient? Patient { get; set; }

    /// <summary>The consultation the medicine was prescribed in.</summary>
    public Guid? ConsultationId { get; set; }

    /// <summary>Set when a net ordered in a consultation was handed out at Ancillary, which also took it from stock.</summary>
    public Guid? AncillaryId { get; set; }

    /// <summary>What was prescribed. It stays as it was even when something else is given.</summary>
    public string? DrugCategory { get; set; }
    public string? DrugName { get; set; }
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public bool Dispensed { get; set; }
    public string? DispensationNote { get; set; }
    public DispensationStatus Status { get; set; } = DispensationStatus.PENDING;
    public int? QuantityPrescribed { get; set; }
    public int? QuantityDispensed { get; set; }
    /// <summary>For how many days the pharmacist told the patient to take what was given.</summary>
    public int? DaysSupplied { get; set; }
    /// <summary>The prescribed medicine was not available and another was given.</summary>
    public bool Substituted { get; set; }
    public string? SubstituteDrug { get; set; }
    public string? SubstituteDose { get; set; }
    public string? SubstituteReason { get; set; }
    /// <summary>Who handed the medicine over, which is often not who prescribed it.</summary>
    public string? DispensedBy { get; set; }
    public DateTime? DispensedDate { get; set; }
}

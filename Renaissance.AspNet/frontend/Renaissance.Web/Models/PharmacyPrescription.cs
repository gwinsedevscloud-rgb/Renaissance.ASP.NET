using System.ComponentModel.DataAnnotations;
using Renaissance.Web.Models.Enums;

namespace Renaissance.Web.Models;

public class PharmacyPrescription : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }
    public Patient? Patient { get; set; }

    [Display(Name = "Drug Category")]
    [MaxLength(150)]
    public string? DrugCategory { get; set; }

    [Display(Name = "Drug Name")]
    [MaxLength(200)]
    public string? DrugName { get; set; }

    [MaxLength(100)]
    public string? Dosage { get; set; }

    [MaxLength(100)]
    public string? Frequency { get; set; }

    [MaxLength(100)]
    public string? Duration { get; set; }

    public bool Dispensed { get; set; }

    [Display(Name = "Dispensation Note")]
    [MaxLength(1000)]
    public string? DispensationNote { get; set; }

    public DispensationStatus Status { get; set; } = DispensationStatus.PENDING;

    [Display(Name = "Quantity Dispensed")]
    public int? QuantityDispensed { get; set; }

    /// <summary>For how many days the pharmacist gave the medicine.</summary>
    public int? DaysSupplied { get; set; }

    public Guid? ConsultationId { get; set; }
    public Guid? AncillaryId { get; set; }
    public int? QuantityPrescribed { get; set; }
    public bool Substituted { get; set; }
    public string? SubstituteDrug { get; set; }
    public string? SubstituteDose { get; set; }
    public string? SubstituteReason { get; set; }
    public string? DispensedBy { get; set; }
    public DateTime? DispensedDate { get; set; }

    /// <summary>"Paracetamol × 10", or "Paracetamol → gave Ibuprofen × 10 (Out of stock)".</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Outcome
    {
        get
        {
            var quantity = QuantityDispensed is > 0 ? $" × {QuantityDispensed}{(DaysSupplied is { } days ? $" for {days} {(days == 1 ? "day" : "days")}" : null)}" : string.Empty;
            return Substituted
                ? $"{DrugName} → gave {SubstituteDrug}{quantity} ({SubstituteReason})"
                : $"{DrugName}{quantity}{(AncillaryId is null ? null : " · given at Ancillary")}";
        }
    }
}

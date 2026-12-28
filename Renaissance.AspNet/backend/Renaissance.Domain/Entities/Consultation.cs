using System.Text.Json.Serialization;

namespace Renaissance.Domain.Entities;

public class Consultation : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }

    [JsonIgnore]
    public Patient? Patient { get; set; }

    public List<string> Diagnoses { get; set; } = new List<string>();
    public List<string> Treatments { get; set; } = new List<string>();
    public List<string> ServicesReferred { get; set; } = new List<string>();
    public List<string> OthersDiagnosis { get; set; } = new List<string>();
    public List<string> OthersTreatment { get; set; } = new List<string>();
    public bool? Referred { get; set; }
    public bool? ItnOrder { get; set; }
    public bool? ItnDispense { get; set; }

    /// <summary>
    /// Medicines prescribed in this consultation, for sending and showing; they are stored as prescriptions.
    /// Null leaves the prescriptions as they are.
    /// </summary>
    public List<PharmacyPrescription>? Prescriptions { get; set; }
}

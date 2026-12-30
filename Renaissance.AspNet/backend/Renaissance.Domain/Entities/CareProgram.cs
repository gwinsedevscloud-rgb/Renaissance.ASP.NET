using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

public class CareProgram : AuditEntity
{
    public Guid Id { get; set; }
    public Guid TenantId { get; set; }
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetAudience { get; set; }
    public string? TargetAgeGroup { get; set; }
    public string? TargetCommunity { get; set; }
    public string? TargetedTreatment { get; set; }
    public CareProgramStatus Status { get; set; } = CareProgramStatus.Draft;
    public CareProgramType ProgramType { get; set; } = CareProgramType.Primary;
    /// <summary>
    /// When set on a Secondary program, links to a clinical module (e.g. Dental, Optometrists)
    /// instead of registration-only secondary outreach.
    /// </summary>
    public AppModule? LinkedClinicalModule { get; set; }
    public PatientIdMode PatientIdMode { get; set; } = PatientIdMode.AutoSerial;
    public string OutreachCode { get; set; } = string.Empty;
    public int SerialPadding { get; set; } = 4;
    public int SerialStartNumber { get; set; } = 1;
    public int? BatchSize { get; set; }
    public int NextSerialNumber { get; set; } = 1;

    /// <summary>Names of the service points (<see cref="AppModule"/>) chosen for this outreach. Empty means the programme's usual ones.</summary>
    public List<string> ServicePoints { get; set; } = [];

    /// <summary>
    /// Held without internet: tablets work with the outreach computer on its Wi-Fi, and the records are uploaded
    /// afterwards. Otherwise tablets work with the online server.
    /// </summary>
    public bool WorksOffline { get; set; }

    /// <summary>
    /// How far the guided setup got; <see cref="SetupComplete"/> when finished. Zero for an outreach made without it.
    /// An outreach made with it offers only the medicines and lab tests that were entered for it.
    /// </summary>
    public int SetupStep { get; set; }

    public const int SetupComplete = 7;

    public ICollection<ProgramPatientId> PatientIds { get; set; } = [];
}

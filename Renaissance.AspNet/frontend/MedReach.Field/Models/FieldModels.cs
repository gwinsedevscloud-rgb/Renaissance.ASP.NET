using Renaissance.Application.Common;

namespace MedReach.Field.Models;

public sealed class LoginRequest
{
    public string OrganizationCode { get; set; } = "medreach";
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public sealed class LoginResponse
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public CurrentUserDto User { get; set; } = new();
    /// <summary>The outreach named in the username (name@CODE).</summary>
    public Guid? ProgramId { get; set; }
}

public sealed class RefreshTokenRequest
{
    public string Token { get; set; } = string.Empty;
}

public sealed class CurrentUserDto
{
    /// <summary>The server refuses everything else until the password is changed.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Reminded to change it, but free to go on.</summary>
    public bool ShouldChangePassword { get; set; }
    public Guid Id { get; set; }
    public string? OrganizationCode { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
    public bool IsAdministrator { get; set; }
    public bool IsTenantAdmin { get; set; }
    public List<string> Modules { get; set; } = [];
}

public sealed class FieldSyncPullDto
{
    public DateTime ServerTimeUtc { get; set; }
    public bool OutreachModuleEnabled { get; set; }
    public bool IsOutreachMode { get; set; }
    public CareProgramSummaryDto? ActivePrimaryProgram { get; set; }
    public List<CareProgramSummaryDto> ActiveSecondaryPrograms { get; set; } = [];
    /// <summary>True when this organization's users pick the programme they are working on (HIM or VF+).</summary>
    public bool ChoosesProgramme { get; set; }
    public List<ProgrammeOptionDto> Programmes { get; set; } = [];
    public string FacilityName { get; set; } = string.Empty;
    public FieldCatalogDto Catalog { get; set; } = new();
    public List<FieldStockDto> StockLevels { get; set; } = [];
}

public enum FieldStockCategory
{
    Medicine = 1,
    Net = 2,
    LabItem = 3,
    Other = 4
}

public sealed class FieldStockDto
{
    public FieldStockCategory Category { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public int QuantityOnHand { get; set; }
    public int LowStockLevel { get; set; }
    public bool GivePerRegistration { get; set; }
    /// <summary>The plan for each day, kept on the tablet so the limit moves on by itself when there is no connection.</summary>
    public List<Renaissance.Application.Common.StockDay> Days { get; set; } = [];
}

public sealed class FieldDeviceDto
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime? FirstSeenUtc { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public string? LastActor { get; set; }
}

public sealed class FieldDeviceRegisterRequest
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
}

public sealed class FieldCatalogDto
{
    public List<FieldLabTestOptionDto> LabTests { get; set; } = [];
    public List<string> DrugCategories { get; set; } = [];
    public List<FieldDrugOptionDto> Drugs { get; set; } = [];
    public List<string> ConsultationDiagnoses { get; set; } = [];
    public List<string> ConsultationTreatments { get; set; } = [];
    public List<string> ReferralServices { get; set; } = [];
    public List<string> DentalDiagnoses { get; set; } = [];
    public List<string> DentalOtherDiagnoses { get; set; } = [];
    public List<string> DentalTreatments { get; set; } = [];
    public List<FieldDentalServiceGroupDto> DentalServiceGroups { get; set; } = [];
    public List<string> DentalDispensedItems { get; set; } = [];
    public List<string> VisualAcuityOptions { get; set; } = [];
    public List<string> EyeDiagnoses { get; set; } = [];
    public List<string> EyeTreatments { get; set; } = [];
    public List<string> EyeServices { get; set; } = [];
    public List<string> EyeMedications { get; set; } = [];
}

public sealed class FieldDentalServiceGroupDto
{
    public string Category { get; set; } = string.Empty;
    public List<string> Services { get; set; } = [];
}

public sealed class FieldLabTestOptionDto
{
    public string Name { get; set; } = string.Empty;
    public List<string> StandardResults { get; set; } = [];
    public string? DefaultNote { get; set; }
}

public sealed class FieldDrugOptionDto
{
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
}

public enum FieldCareProgramType
{
    Primary = 0,
    Secondary = 1,
    VisionFirstPlus = 2
}

public enum FieldPatientIdMode
{
    AutoSerial = 0,
    PreGenerated = 1
}

public enum FieldAppModule
{
    Clients = 1,
    Triage = 2,
    Consultations = 3,
    Pharmacy = 4,
    Laboratory = 5,
    Dental = 6,
    Ancillary = 7,
    Optometrists = 8,
    Ophthalmologists = 9,
    ClientDashboard = 10,
    Stakeholders = 11,
    Administration = 12,
    CarePrograms = 13,
    SecondaryOutreach = 14,
    Tenants = 15,
    CancerCare = 16,
    PostEyeSurgery = 17,
    Ecg = 18
}

public sealed class ProgrammeOptionDto
{
    public CareProgramSummaryDto Program { get; set; } = new();
    public List<FieldAppModule> FlowModules { get; set; } = [];
    public bool CanRegister { get; set; }
    public List<FieldStockDto> StockLevels { get; set; } = [];
    public List<ListedDrug> Drugs { get; set; } = [];
    /// <summary>The tests this outreach offers, or null for the usual ones.</summary>
    public List<string>? LabTests { get; set; }
}

/// <summary>What MedReach calls its programmes and their service points.</summary>
public static class ProgrammeNames
{
    public static string Full(FieldCareProgramType type)
        => type == FieldCareProgramType.VisionFirstPlus ? "Vision First Plus (VF+)" : "Health-in-Motion (HIM)";

    public static string Short(FieldCareProgramType type)
        => type == FieldCareProgramType.VisionFirstPlus ? "VF+" : "HIM";

    public static string Icon(FieldCareProgramType type)
        => type == FieldCareProgramType.VisionFirstPlus ? "bi-eye" : "bi-heart-pulse";

    public static string ServicePoint(FieldAppModule module) => module switch
    {
        FieldAppModule.Clients => "Registration",
        FieldAppModule.Triage => "Nursing Triage",
        FieldAppModule.Consultations => "General Consultation",
        FieldAppModule.Dental => "Dental Care",
        FieldAppModule.Optometrists => "Eyecare",
        FieldAppModule.Ophthalmologists => "Ophthalmology",
        _ => ServiceForms.Find(module.ToString())?.Title ?? module.ToString()
    };
}

public sealed class CareProgramSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public FieldCareProgramType ProgramType { get; set; }
    public FieldAppModule? LinkedClinicalModule { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetCommunity { get; set; }
    public string OutreachCode { get; set; } = string.Empty;
    public FieldPatientIdMode PatientIdMode { get; set; }
    public int RegisteredCount { get; set; }
    public int? BatchSize { get; set; }
    public int AvailableIdCount { get; set; }
    /// <summary>Tablets belong on the outreach computer, not on the online server.</summary>
    public bool WorksOffline { get; set; }

    public bool IsDentalClinic => LinkedClinicalModule == FieldAppModule.Dental;
    public bool IsEyeClinic => LinkedClinicalModule == FieldAppModule.Optometrists;

    /// <summary>Registration-only secondary (deworming / ITN), not dental/eye clinics.</summary>
    public bool IsRegistrationSecondary =>
        ProgramType == FieldCareProgramType.Secondary && !LinkedClinicalModule.HasValue;
}

public sealed class FieldSyncPushRequest
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public List<FieldPendingPatientDto> Patients { get; set; } = [];
    public List<FieldPendingTriageDto> Triages { get; set; } = [];
    public List<FieldPendingLaboratoryDto> Laboratories { get; set; } = [];
    public List<FieldPendingConsultationDto> Consultations { get; set; } = [];
    public List<FieldPendingPharmacyDto> Pharmacies { get; set; } = [];
    public List<FieldPendingDentalDto> Dentals { get; set; } = [];
    public List<FieldPendingEyeDto> Eyes { get; set; } = [];
    public List<FieldPendingSecondaryDto> Secondaries { get; set; } = [];
    public List<FieldPendingServiceDto> Services { get; set; } = [];
}

public sealed class FieldPendingPatientDto
{
    public Guid ClientRecordId { get; set; }
    public string? CapturedBy { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public Guid? CareProgramId { get; set; }
    public string? ProgramPatientIdCode { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string AgeUnit { get; set; } = "Years";
    public string Sex { get; set; } = string.Empty;
    public string? MaritalStatus { get; set; }
    public string? Tribe { get; set; }
    public string? Religion { get; set; }
    public string? Occupation { get; set; }
    public string? Education { get; set; }
    public decimal? MonthlyIncome { get; set; }
    public string? Address { get; set; }
    public string? PhoneNumber { get; set; }
    /// <summary>Possible matches the staff member said are different people: tablet record ids or server patient ids.</summary>
    public List<Guid> NotSameAs { get; set; } = [];
    /// <summary>Set when the staff member said this is an already registered patient: that patient's number.</summary>
    public string? SamePatientNumber { get; set; }
}

/// <summary>A patient on the server who looks like the one registered on this tablet.</summary>
public sealed class FieldPatientMatchDto
{
    public Guid Id { get; set; }
    public string ClientNumber { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string AgeUnit { get; set; } = string.Empty;
    public string Sex { get; set; } = string.Empty;
    public string? PhoneNumber { get; set; }
    public DateTime? RegisteredAt { get; set; }
}

public class FieldPendingPatientLink
{
    public Guid ClientRecordId { get; set; }
    public string? CapturedBy { get; set; }
    public Guid? ClientPatientRecordId { get; set; }
    public Guid? ServerPatientId { get; set; }
    public DateTime CapturedAtUtc { get; set; }
}

public sealed class FieldPendingTriageDto : FieldPendingPatientLink
{
    public bool? Diabetes { get; set; }
    public bool? Asthma { get; set; }
    public bool? SickleCell { get; set; }
    public bool? Smoking { get; set; }
    public decimal? Weight { get; set; }
    public decimal? Height { get; set; }
    public decimal? Temperature { get; set; }
    public int? SystolicBp { get; set; }
    public int? DiastolicBp { get; set; }
    public int? PulseRate { get; set; }
    public int? RespiratoryRate { get; set; }
}

public sealed class FieldPendingLaboratoryDto : FieldPendingPatientLink
{
    public string TestName { get; set; } = string.Empty;
    public string? Result { get; set; }
    public string? Note { get; set; }
}

public sealed class FieldPendingConsultationDto : FieldPendingPatientLink
{
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> ServicesReferred { get; set; } = [];
    public bool? Referred { get; set; }
    /// <summary>Medicines from the drug list, for the pharmacy. Null where the pharmacy prescribes.</summary>
    public List<PrescribedDrug>? Prescriptions { get; set; }
}

public sealed class FieldPendingPharmacyDto : FieldPendingPatientLink
{
    public string? DrugCategory { get; set; }
    public string DrugName { get; set; } = string.Empty;
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public bool MarkDispensed { get; set; } = true;
    public int? QuantityDispensed { get; set; }
    public int? DaysSupplied { get; set; }
    /// <summary>The prescription this answers, when it came from a consultation.</summary>
    public Guid? PrescriptionId { get; set; }
    public int? QuantityPrescribed { get; set; }
    public bool Substituted { get; set; }
    public string? SubstituteDrug { get; set; }
    public string? SubstituteDose { get; set; }
    public string? SubstituteReason { get; set; }
}

/// <summary>A visit to a service point whose questions are in ServiceForms.</summary>
public sealed class FieldPendingServiceDto : FieldPendingPatientLink
{
    public string Module { get; set; } = string.Empty;
    public Dictionary<string, string> Answers { get; set; } = [];
}

/// <summary>A prescription as the server has it.</summary>
public sealed class FieldPrescriptionDto
{
    public Guid Id { get; set; }
    public string? DrugCategory { get; set; }
    public string? DrugName { get; set; }
    public string? Dosage { get; set; }
    public string? Frequency { get; set; }
    public string? Duration { get; set; }
    public int? QuantityPrescribed { get; set; }
    public Guid? AncillaryId { get; set; }
    public string Status { get; set; } = string.Empty;
    public bool IsWaiting => string.Equals(Status, "PENDING", StringComparison.OrdinalIgnoreCase);
}

public sealed class FieldPendingDentalDto : FieldPendingPatientLink
{
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> OthersDiagnosis { get; set; } = [];
    public List<string> OthersTreatment { get; set; } = [];
    public List<string> DispensedItems { get; set; } = [];
    public List<string> ServicesReferred { get; set; } = [];
    public bool? Referred { get; set; }
}

public sealed class FieldPendingEyeDto : FieldPendingPatientLink
{
    public string? VisualAcuityRight { get; set; }
    public string? VisualAcuityLeft { get; set; }
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> Services { get; set; } = [];
    public List<string> Medications { get; set; } = [];
    public bool? GlassesDispensed { get; set; }
    public bool? Referred { get; set; }
    /// <summary>Eye pressure in mmHg.</summary>
    public decimal? TonometryRight { get; set; }
    public decimal? TonometryLeft { get; set; }
    public string? RecommendedSurgery { get; set; }
    public bool? SurgeryAccepted { get; set; }
    public string? SurgeryRefusalReason { get; set; }
}

public sealed class FieldPendingSecondaryDto
{
    public Guid ClientRecordId { get; set; }
    public string? CapturedBy { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public Guid CareProgramId { get; set; }
    public string? ProgramPatientIdCode { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string Sex { get; set; } = string.Empty;
    public string Status { get; set; } = "Dewormed";
}

public sealed class FieldSyncPushResultDto
{
    public DateTime ServerTimeUtc { get; set; }
    public List<FieldSyncItemResultDto> Patients { get; set; } = [];
    public List<FieldSyncItemResultDto> Triages { get; set; } = [];
    public List<FieldSyncItemResultDto> Laboratories { get; set; } = [];
    public List<FieldSyncItemResultDto> Consultations { get; set; } = [];
    public List<FieldSyncItemResultDto> Pharmacies { get; set; } = [];
    public List<FieldSyncItemResultDto> Dentals { get; set; } = [];
    public List<FieldSyncItemResultDto> Eyes { get; set; } = [];
    public List<FieldSyncItemResultDto> Secondaries { get; set; } = [];
    public List<FieldSyncItemResultDto> Services { get; set; } = [];
    public int AcceptedCount { get; set; }
    public int FailedCount { get; set; }
}

public sealed class FieldSyncItemResultDto
{
    public Guid ClientRecordId { get; set; }
    public bool Success { get; set; }
    public Guid? ServerId { get; set; }
    public string? ClientNumber { get; set; }
    public string? Error { get; set; }
    public List<FieldPatientMatchDto> PossibleMatches { get; set; } = [];
}

public sealed class QueueItem
{
    /// <summary>Filled while a patient waits for staff to say whether they are already registered.</summary>
    public List<FieldPatientMatchDto>? PossibleMatches { get; set; }
    public Guid ClientRecordId { get; set; }
    public string Type { get; set; } = "patient";
    public string Status { get; set; } = "pending";
    public DateTime CapturedAtUtc { get; set; }
    public string? DisplayName { get; set; }
    public string? LastError { get; set; }
    public Guid? ServerId { get; set; }
    public string? ClientNumber { get; set; }
    public FieldPendingPatientDto? Patient { get; set; }
    public FieldPendingTriageDto? Triage { get; set; }
    public FieldPendingLaboratoryDto? Laboratory { get; set; }
    public FieldPendingConsultationDto? Consultation { get; set; }
    public FieldPendingPharmacyDto? Pharmacy { get; set; }
    public FieldPendingDentalDto? Dental { get; set; }
    public FieldPendingEyeDto? Eye { get; set; }
    public FieldPendingSecondaryDto? Secondary { get; set; }
    public FieldPendingServiceDto? Service { get; set; }
}

/// <summary>A patient waiting at a service point, as the server lists them.</summary>
public sealed class WaitingPatientDto
{
    public Guid PatientId { get; set; }
    /// <summary>The id given by the tablet that registered the patient, if one did.</summary>
    public Guid? TabletRecordId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string ClientNumber { get; set; } = string.Empty;
    public int Age { get; set; }
    public string AgeUnit { get; set; } = "Years";
    public string Sex { get; set; } = string.Empty;
    public FieldAppModule Module { get; set; }
    public FieldAppModule FromModule { get; set; }
    public bool Urgent { get; set; }
    public string? AttendedBy { get; set; }
    public DateTime WaitingSinceUtc { get; set; }

    /// <summary>What this tablet's records use for the patient, so the cloud can match them later.</summary>
    public Guid RecordId => TabletRecordId ?? PatientId;
}

public sealed class FieldPatientChecksDto
{
    public int? AgeYears { get; set; }
    public List<FieldVitalsDto> Vitals { get; set; } = [];
    public List<FieldLabResultDto> Tests { get; set; } = [];
    public bool WaitingForTriage { get; set; }
    public bool WaitingForLaboratory { get; set; }
}

public sealed class FieldVitalsDto
{
    public DateTime? CreatedDate { get; set; }
    public bool? Diabetes { get; set; }
    public bool? Asthma { get; set; }
    public bool? SickleCell { get; set; }
    public bool? Smoking { get; set; }
    public double? Weight { get; set; }
    public double? Height { get; set; }
    public double? Temperature { get; set; }
    public int? SystolicBp { get; set; }
    public int? DiastolicBp { get; set; }
    public int? PulseRate { get; set; }
    public int? RespiratoryRate { get; set; }
}

public sealed class FieldLabResultDto
{
    public DateTime? CreatedDate { get; set; }
    public string? TestName { get; set; }
    public string? Result { get; set; }
    public string? Note { get; set; }
}

public sealed class LocalPatientOption
{
    public Guid ClientRecordId { get; set; }
    public Guid? ServerId { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Status { get; set; } = "pending";
    public string? ClientNumber { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public FieldPendingPatientDto? Patient { get; set; }
}

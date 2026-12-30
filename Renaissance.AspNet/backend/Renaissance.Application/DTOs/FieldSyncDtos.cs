using Renaissance.Application.Common;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.DTOs;

/// <summary>
/// Snapshot the field tablet caches while online, then uses offline.
/// </summary>
public class FieldSyncPullDto
{
    public DateTime ServerTimeUtc { get; set; }
    public bool OutreachModuleEnabled { get; set; }
    public bool IsOutreachMode { get; set; }
    public CareProgramSummaryDto? ActivePrimaryProgram { get; set; }
    public List<CareProgramSummaryDto> ActiveSecondaryPrograms { get; set; } = [];
    public bool ChoosesProgramme { get; set; }
    public List<ProgrammeOptionDto> Programmes { get; set; } = [];
    public string FacilityName { get; set; } = string.Empty;
    public FieldCatalogDto Catalog { get; set; } = new();
    /// <summary>Stock as of this download, so a tablet can warn and block while offline.</summary>
    public List<StockItemDto> StockLevels { get; set; } = [];
}

/// <summary>A patient waiting at a service point, as shown on a tablet's Home.</summary>
public class FieldWaitingPatientDto
{
    public Guid PatientId { get; set; }
    /// <summary>
    /// The id given by the tablet that registered the patient. Visits must carry it, because that is how the
    /// cloud finds the patient when a LAN laptop uploads. Null for patients registered on the website.
    /// </summary>
    public Guid? TabletRecordId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string ClientNumber { get; set; } = string.Empty;
    public int Age { get; set; }
    public string AgeUnit { get; set; } = "Years";
    public string Sex { get; set; } = string.Empty;
    public AppModule Module { get; set; }
    public AppModule FromModule { get; set; }
    public bool Urgent { get; set; }
    /// <summary>The colleague already attending to the patient, if any.</summary>
    public string? AttendedBy { get; set; }
    public DateTime WaitingSinceUtc { get; set; }
}

public class FieldCatalogDto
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

public class FieldDentalServiceGroupDto
{
    public string Category { get; set; } = string.Empty;
    public List<string> Services { get; set; } = [];
}

public class FieldLabTestOptionDto
{
    public string Name { get; set; } = string.Empty;
    public List<string> StandardResults { get; set; } = [];
    public string? DefaultNote { get; set; }
}

public class FieldDrugOptionDto
{
    public string Category { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Dosage { get; set; } = string.Empty;
    public string Frequency { get; set; } = string.Empty;
    public string Duration { get; set; } = string.Empty;
}

public class FieldSyncPushRequest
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
    public List<FieldPendingServiceDto> Services { get; set; } = [];
    public List<FieldPendingSecondaryDto> Secondaries { get; set; } = [];
    /// <summary>Only from an outreach computer: visits typed or corrected on its own pages.</summary>
    public List<FieldPendingVisitDto> Visits { get; set; } = [];
}

public class FieldPendingPatientDto
{
    public Guid ClientRecordId { get; set; }
    /// <summary>Username signed in on the tablet when this was recorded.</summary>
    public string? CapturedBy { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public Guid? CareProgramId { get; set; }
    public string? ProgramPatientIdCode { get; set; }
    /// <summary>Set when a LAN laptop forwards a patient that already received this number offline.</summary>
    public string? ClientNumber { get; set; }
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

public class FieldPendingTriageDto
{
    public Guid ClientRecordId { get; set; }
    /// <summary>Username signed in on the tablet when this was recorded.</summary>
    public string? CapturedBy { get; set; }
    public Guid? ClientPatientRecordId { get; set; }
    public Guid? ServerPatientId { get; set; }
    public DateTime CapturedAtUtc { get; set; }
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

public class FieldPendingPatientLink
{
    public Guid ClientRecordId { get; set; }
    /// <summary>Username signed in on the tablet when this was recorded.</summary>
    public string? CapturedBy { get; set; }
    public Guid? ClientPatientRecordId { get; set; }
    public Guid? ServerPatientId { get; set; }
    public DateTime CapturedAtUtc { get; set; }
}

/// <summary>
/// A visit typed into the outreach computer's own pages, or corrected there, exactly as it stands now.
/// Sent again after a later change, it replaces what the cloud has.
/// </summary>
public class FieldPendingVisitDto : FieldPendingPatientLink
{
    /// <summary>One of <see cref="Services.CloudQueue.VisitKinds"/>.</summary>
    public string Kind { get; set; } = string.Empty;
    /// <summary>The record's id on the outreach computer or, for a tablet's record, the id the tablet gave it.</summary>
    public Guid RecordId { get; set; }
    /// <summary>Tablet records this one belongs to or corrects. They must reach the cloud first.</summary>
    public List<Guid> TabletRecordIds { get; set; } = [];
    public System.Text.Json.JsonElement Record { get; set; }
}

public class FieldPendingLaboratoryDto : FieldPendingPatientLink
{
    public string TestName { get; set; } = string.Empty;
    public string? Result { get; set; }
    public string? Note { get; set; }
}

public class FieldPendingConsultationDto : FieldPendingPatientLink
{
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> ServicesReferred { get; set; } = [];
    public bool? Referred { get; set; }
    /// <summary>Medicines prescribed. Null from tablets that do not prescribe.</summary>
    public List<PrescribedDrug>? Prescriptions { get; set; }
}

public class FieldPendingPharmacyDto : FieldPendingPatientLink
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

/// <summary>A visit to a service point whose questions are in <see cref="ServiceForms"/>.</summary>
public class FieldPendingServiceDto : FieldPendingPatientLink
{
    public string Module { get; set; } = string.Empty;
    public Dictionary<string, string> Answers { get; set; } = [];
}

public class FieldPendingDentalDto : FieldPendingPatientLink
{
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> OthersDiagnosis { get; set; } = [];
    public List<string> OthersTreatment { get; set; } = [];
    public List<string> DispensedItems { get; set; } = [];
    public List<string> ServicesReferred { get; set; } = [];
    public bool? Referred { get; set; }
}

public class FieldPendingEyeDto : FieldPendingPatientLink
{
    public string? VisualAcuityRight { get; set; }
    public string? VisualAcuityLeft { get; set; }
    public List<string> Diagnoses { get; set; } = [];
    public List<string> Treatments { get; set; } = [];
    public List<string> Services { get; set; } = [];
    public List<string> Medications { get; set; } = [];
    public bool? GlassesDispensed { get; set; }
    public bool? Referred { get; set; }
    public decimal? TonometryRight { get; set; }
    public decimal? TonometryLeft { get; set; }
    public string? RecommendedSurgery { get; set; }
    public bool? SurgeryAccepted { get; set; }
    public string? SurgeryRefusalReason { get; set; }
}

public class FieldPendingSecondaryDto
{
    public Guid ClientRecordId { get; set; }
    /// <summary>Username signed in on the tablet when this was recorded.</summary>
    public string? CapturedBy { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public Guid CareProgramId { get; set; }
    public string? ProgramPatientIdCode { get; set; }
    /// <summary>Set when a LAN laptop forwards a secondary registration that already received this code offline.</summary>
    public string? RegistrationCode { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string Sex { get; set; } = string.Empty;
    public string Status { get; set; } = "Dewormed";
}

public class FieldForwardStatusDto
{
    public bool Enabled { get; set; }
    public string DefaultCloudApiBaseUrl { get; set; } = string.Empty;
    public int PendingCount { get; set; }
    public int FailedCount { get; set; }
    public int UploadedCount { get; set; }
    public DateTime? OldestPendingUtc { get; set; }
    public DateTime? LastUploadedUtc { get; set; }
    public List<FieldForwardItemDto> RecentFailures { get; set; } = [];
    /// <summary>Null until an administrator connects this computer; then it sends by itself.</summary>
    public CloudConnectionDto? Connection { get; set; }
}

public class CloudConnectionDto
{
    public string Label { get; set; } = string.Empty;
    public string ConnectedBy { get; set; } = string.Empty;
    public DateTime ConnectedAtUtc { get; set; }
    /// <summary>The online server answered within the last few minutes.</summary>
    public bool Online { get; set; }
    public DateTime? LastSentUtc { get; set; }
    public DateTime? LastDownloadUtc { get; set; }
    public string? Refused { get; set; }
}

public class CloudStateDto
{
    public bool Connected { get; set; }
    public bool Online { get; set; }
    public bool Refused { get; set; }
    public int Waiting { get; set; }
    public int Problems { get; set; }
    public DateTime? LastSentUtc { get; set; }
}

public class ConnectComputerRequest
{
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

/// <summary>Sent to the online server by the administrator's sign-in, to give this computer a key of its own.</summary>
public class IssueComputerKeyRequest
{
    public string ComputerId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
}

public class IssueComputerKeyResponse
{
    public string Key { get; set; } = string.Empty;
}

public class CloudOutreachDto
{
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

public class DownloadOutreachRequest
{
    /// <summary>Empty for every running offline outreach.</summary>
    public string? OutreachCode { get; set; }
}

public class DownloadOutreachResultDto
{
    public List<string> Outreaches { get; set; } = [];
    public int Staff { get; set; }
    public int StockItems { get; set; }
    public int Patients { get; set; }
}

/// <summary>One part of an outreach's setup, a page at a time.</summary>
public class SetupPageDto
{
    public List<Dictionary<string, System.Text.Json.JsonElement>> Rows { get; set; } = [];
    public bool More { get; set; }
}

public class FieldForwardItemDto
{
    public Guid ClientRecordId { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public string? ClientNumber { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? LastError { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public DateTime QueuedAtUtc { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
}

public class FieldForwardUploadRequest
{
    public string? CloudApiBaseUrl { get; set; }
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public int BatchSize { get; set; } = 40;
}

public class FieldForwardUploadResultDto
{
    public int Attempted { get; set; }
    public int Uploaded { get; set; }
    public int Failed { get; set; }
    public int Remaining { get; set; }
    public string? Message { get; set; }
    public List<FieldForwardItemDto> Failures { get; set; } = [];
}

public class FieldSyncPushResultDto
{
    public DateTime ServerTimeUtc { get; set; }
    public List<FieldSyncItemResultDto> Patients { get; set; } = [];
    public List<FieldSyncItemResultDto> Triages { get; set; } = [];
    public List<FieldSyncItemResultDto> Laboratories { get; set; } = [];
    public List<FieldSyncItemResultDto> Consultations { get; set; } = [];
    public List<FieldSyncItemResultDto> Pharmacies { get; set; } = [];
    public List<FieldSyncItemResultDto> Dentals { get; set; } = [];
    public List<FieldSyncItemResultDto> Eyes { get; set; } = [];
    public List<FieldSyncItemResultDto> Services { get; set; } = [];
    public List<FieldSyncItemResultDto> Secondaries { get; set; } = [];
    public List<FieldSyncItemResultDto> Visits { get; set; } = [];
    public int AcceptedCount { get; set; }
    public int FailedCount { get; set; }
}

public class FieldSyncItemResultDto
{
    public Guid ClientRecordId { get; set; }
    public bool Success { get; set; }
    public Guid? ServerId { get; set; }
    public string? ClientNumber { get; set; }
    public string? Error { get; set; }
    /// <summary>Filled when the patient was held back because they look already registered.</summary>
    public List<PatientMatchDto> PossibleMatches { get; set; } = [];
}

public class FieldDeviceDto
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public string Status { get; set; } = "Pending";
    public DateTime? FirstSeenUtc { get; set; }
    public DateTime? LastSeenUtc { get; set; }
    public DateTime? LastPullUtc { get; set; }
    public DateTime? LastPushUtc { get; set; }
    public int ReceiptCount { get; set; }
    public string? LastActor { get; set; }
    public DateTime? AuthorizedAtUtc { get; set; }
    public string? AuthorizedBy { get; set; }
    public DateTime? BlockedAtUtc { get; set; }
    public string? BlockedBy { get; set; }
}

public class FieldDeviceRegisterRequest
{
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
}

public class FieldDeviceDecisionRequest
{
    public string? Note { get; set; }
}

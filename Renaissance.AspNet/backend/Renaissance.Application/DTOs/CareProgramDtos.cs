using Renaissance.Domain.Enums;

namespace Renaissance.Application.DTOs;

public class CareProgramDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; }
    public AppModule? LinkedClinicalModule { get; set; }
    public bool IsClinicLinked => LinkedClinicalModule.HasValue;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetAudience { get; set; }
    public string? TargetAgeGroup { get; set; }
    public string? TargetCommunity { get; set; }
    public string? TargetedTreatment { get; set; }
    public CareProgramStatus Status { get; set; }
    public PatientIdMode PatientIdMode { get; set; }
    public string OutreachCode { get; set; } = string.Empty;
    public int SerialPadding { get; set; }
    public int SerialStartNumber { get; set; }
    public int? BatchSize { get; set; }
    public int NextSerialNumber { get; set; }
    public int RegisteredCount { get; set; }
    public int AvailableIdCount { get; set; }
    /// <summary>Numbered cards made so far, used or not.</summary>
    public int CardCount { get; set; }
    public DateTime? CreatedDate { get; set; }
    /// <summary>How far the guided setup got; 0 when it was not used, 7 when finished.</summary>
    public int SetupStep { get; set; }
    /// <summary>Tablets work with the outreach computer on its Wi-Fi, not with the online server.</summary>
    public bool WorksOffline { get; set; }
    public IReadOnlyList<AppModule> FlowModules { get; set; } = [];
    public List<CareProgramStaffMemberDto> Staff { get; set; } = [];
}

public class CareProgramStaffMemberDto
{
    public Guid UserId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string RoleName { get; set; } = string.Empty;
}

public class SaveCareProgramRequest
{
    /// <summary>Created in the guided setup: only the medicines and tests entered there can be used.</summary>
    public bool Guided { get; set; }
    /// <summary>Saved unfinished in the guided setup, to continue later. The location may still be missing.</summary>
    public bool Draft { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; } = CareProgramType.Primary;
    public AppModule? LinkedClinicalModule { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetAudience { get; set; }
    public string? TargetAgeGroup { get; set; }
    public string? TargetCommunity { get; set; }
    public string? TargetedTreatment { get; set; }
    public PatientIdMode PatientIdMode { get; set; } = PatientIdMode.AutoSerial;
    public string OutreachCode { get; set; } = string.Empty;
    public int SerialPadding { get; set; } = 4;
    public int SerialStartNumber { get; set; } = 1;
    public int? BatchSize { get; set; }
}

public class UpdateCareProgramStaffRequest
{
    public List<Guid> UserIds { get; set; } = [];
}

public class SecondaryOutreachRegistrationDto
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public string ProgramName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string Sex { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string? RegistrationCode { get; set; }
    public string? OutreachLocation { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? CreatedDate { get; set; }
}

public class SecondaryOutreachEnrollmentDto
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public string ProgramName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public int? Age { get; set; }
    public string? AgeUnit { get; set; }
    public string? Sex { get; set; }
    public string Status { get; set; } = string.Empty;
    public string? RegistrationCode { get; set; }
    public string? OutreachLocation { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public DateTime? EnrolledAt { get; set; }
    public Guid? PatientId { get; set; }
    public bool IsClinicEnrollment { get; set; }
    public AppModule? LinkedClinicalModule { get; set; }
}

public class RegisterSecondaryOutreachRequest
{
    public Guid CareProgramId { get; set; }
    public string? ProgramPatientIdCode { get; set; }
    /// <summary>When set (LAN→cloud forward), keep this registration code instead of minting a new one.</summary>
    public string? RegistrationCode { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string Sex { get; set; } = string.Empty;
    public string Status { get; set; } = "Dewormed";
}

public class ProgramPatientIdDto
{
    public Guid Id { get; set; }
    public Guid CareProgramId { get; set; }
    public string Code { get; set; } = string.Empty;
    public int SerialNumber { get; set; }
    public ProgramPatientIdStatus Status { get; set; }
    public Guid? PatientId { get; set; }
    public DateTime? RegisteredAtUtc { get; set; }
}

public class GenerateProgramIdsRequest
{
    public int Count { get; set; }
}

public class GenerateProgramIdsResult
{
    public int Generated { get; set; }
    public int TotalAvailable { get; set; }
    public int TotalPrintedTags { get; set; }
    public int MaxPrintedTags { get; set; } = 500;
}

public class SetupQueueTagsRequest
{
    /// <summary>How many printable queue tags to create (1–500). Default 500.</summary>
    public int Count { get; set; } = 500;
}

public class ValidateProgramIdRequest
{
    public string Code { get; set; } = string.Empty;
}

public class ValidateProgramIdResult
{
    public bool IsValid { get; set; }
    public string? Message { get; set; }
    public Guid? ProgramPatientIdId { get; set; }
    public Guid? CareProgramId { get; set; }
    public string? ProgramName { get; set; }
    /// <summary>The patient ID (client number) that this card maps to.</summary>
    public string? PatientIdCode { get; set; }
}

public class ResolveProgramIdResult
{
    public bool Found { get; set; }
    public string? Message { get; set; }
    public string? CardCode { get; set; }
    /// <summary>Patient ID shown on the card / assigned to the patient (ClientNumber).</summary>
    public string? PatientIdCode { get; set; }
    public Guid? PatientId { get; set; }
    public string? PatientName { get; set; }
    public ProgramPatientIdStatus? TagStatus { get; set; }
    public Guid? CareProgramId { get; set; }
    public string? ProgramName { get; set; }
    public bool IsRegistered => PatientId.HasValue;
}

public class RegisterOutreachPatientRequest
{
    public string? ProgramPatientIdCode { get; set; }
    /// <summary>When set (LAN→cloud forward), keep this patient number instead of minting a new one.</summary>
    public string? ClientNumber { get; set; }
    public Guid? CareProgramId { get; set; }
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
    /// <summary>Patients already shown to the staff member as possible matches, who are different people.</summary>
    public List<Guid> NotSameAs { get; set; } = [];
    /// <summary>
    /// Captured earlier on a tablet, so an incomplete record is still kept. Set by the server only.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool FromTablet { get; set; }
    /// <summary>The tablet already holds this patient's triage, so triage is not alerted. Set by the server only.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool AlreadyTriaged { get; set; }
}

/// <summary>A registered patient who looks like the one being registered.</summary>
public class PatientMatchDto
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

public class PossibleDuplicateDto
{
    public string Message { get; set; } = string.Empty;
    public List<PatientMatchDto> Matches { get; set; } = [];
}

public class OutreachStatusDto
{
    public bool OutreachModuleEnabled { get; set; }
    public bool IsOutreachMode { get; set; }
    public CareProgramSummaryDto? ActiveProgram { get; set; }
    public List<CareProgramSummaryDto> ActiveSecondaryPrograms { get; set; } = [];
    public IReadOnlyList<AppModule> FlowModules { get; set; } = [];
    /// <summary>True when this organization's users pick the programme they are working on (HIM or VF+).</summary>
    public bool ChoosesProgramme { get; set; }
    /// <summary>The running full programmes this user may work on. Filled only when <see cref="ChoosesProgramme"/>.</summary>
    public List<ProgrammeOptionDto> Programmes { get; set; } = [];
}

/// <summary>How many people a programme has attended to. Each person counts once per service point.</summary>
public class PeopleSeenDto
{
    /// <summary>People attended to at any service point.</summary>
    public int Total { get; set; }
    public Dictionary<AppModule, int> Services { get; set; } = [];
}

public class ProgrammeOptionDto
{
    public CareProgramSummaryDto Program { get; set; } = new();
    public IReadOnlyList<AppModule> FlowModules { get; set; } = [];
    /// <summary>False for clinic staff who treat this programme's patients but do not register them.</summary>
    public bool CanRegister { get; set; }
    /// <summary>What this outreach can give out. Filled only for tablets, which need it offline.</summary>
    public List<StockItemDto> StockLevels { get; set; } = [];
    /// <summary>The only lab tests this outreach offers, or null when it offers the standard ones.</summary>
    public List<string>? LabTests { get; set; }
    /// <summary>The outreach's drug list, also only for tablets.</summary>
    public List<Common.ListedDrug> Drugs { get; set; } = [];
}

public class CareProgramSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; }
    public CareProgramStatus Status { get; set; }
    public AppModule? LinkedClinicalModule { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetCommunity { get; set; }
    public string OutreachCode { get; set; } = string.Empty;
    public PatientIdMode PatientIdMode { get; set; }
    public int RegisteredCount { get; set; }
    public int? BatchSize { get; set; }
    public int AvailableIdCount { get; set; }
    public bool IsClinicLinked => LinkedClinicalModule.HasValue;
    /// <summary>Tablets work with the outreach computer on its Wi-Fi, not with the online server.</summary>
    public bool WorksOffline { get; set; }
    /// <summary>This is the online server and the outreach is offline, so its patients are registered on the outreach computer.</summary>
    public bool RegistersElsewhere { get; set; }
}

public class OutreachModuleSettingsDto
{
    public bool OutreachModuleEnabled { get; set; }
}

public class UpdateOutreachModuleSettingsRequest
{
    public bool OutreachModuleEnabled { get; set; }
}

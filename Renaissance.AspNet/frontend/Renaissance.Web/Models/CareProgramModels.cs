namespace Renaissance.Web.Models;

public enum CareProgramStatus
{
    Draft = 0,
    Active = 1,
    Ended = 2
}

public enum CareProgramType
{
    Primary = 0,
    Secondary = 1,
    VisionFirstPlus = 2
}

public enum PatientIdMode
{
    AutoSerial = 0,
    PreGenerated = 1
}

public enum ProgramPatientIdStatus
{
    Available = 0,
    Registered = 1,
    Voided = 2
}

public class CareProgramDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; }
    public AppModule? LinkedClinicalModule { get; set; }
    public bool IsClinicLinked { get; set; }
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
    public List<CareProgramStaffMemberDto> Staff { get; set; } = [];
    /// <summary>How far the guided setup got: 0 when it was not used, 7 when it is finished.</summary>
    public int SetupStep { get; set; }
    /// <summary>Tablets work with the outreach computer on its Wi-Fi, not with the online server.</summary>
    public bool WorksOffline { get; set; }
    public List<AppModule> FlowModules { get; set; } = [];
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
    public bool Guided { get; set; }
    /// <summary>Saved unfinished in the guided setup, to continue later. The location may still be missing.</summary>
    public bool Draft { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; } = CareProgramType.Primary;
    public AppModule? LinkedClinicalModule { get; set; }
    public DateTime StartDate { get; set; } = DateTime.Today;
    public DateTime EndDate { get; set; } = DateTime.Today.AddDays(7);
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
    public string? PatientIdCode { get; set; }
}

public class ResolveProgramIdResult
{
    public bool Found { get; set; }
    public string? Message { get; set; }
    public string? CardCode { get; set; }
    public string? PatientIdCode { get; set; }
    public Guid? PatientId { get; set; }
    public string? PatientName { get; set; }
    public ProgramPatientIdStatus? TagStatus { get; set; }
    public Guid? CareProgramId { get; set; }
    public string? ProgramName { get; set; }
    public bool IsRegistered { get; set; }
}

public class RegisterOutreachPatientRequest
{
    public string? ProgramPatientIdCode { get; set; }
    public Guid? CareProgramId { get; set; }
    public string FullName { get; set; } = string.Empty;
    public int? Age { get; set; }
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
    public List<Guid> NotSameAs { get; set; } = [];
}

public class OutreachStatusDto
{
    public bool OutreachModuleEnabled { get; set; }
    public bool IsOutreachMode { get; set; }
    public CareProgramSummaryDto? ActiveProgram { get; set; }
    public List<CareProgramSummaryDto> ActiveSecondaryPrograms { get; set; } = [];
    public List<AppModule> FlowModules { get; set; } = [];
    /// <summary>True when this organization's users pick the programme they are working on (HIM or VF+).</summary>
    public bool ChoosesProgramme { get; set; }
    public List<ProgrammeOptionDto> Programmes { get; set; } = [];
}

public class PeopleSeenDto
{
    public int Total { get; set; }
    public Dictionary<AppModule, int> Services { get; set; } = [];
}

public class ProgrammeOptionDto
{
    public CareProgramSummaryDto Program { get; set; } = new();
    public List<AppModule> FlowModules { get; set; } = [];
    /// <summary>The tests this outreach offers, or null for the usual ones.</summary>
    public List<string>? LabTests { get; set; }
    public bool CanRegister { get; set; }
}

public class CareProgramSummaryDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; }
    public CareProgramStatus Status { get; set; }
    public AppModule? LinkedClinicalModule { get; set; }
    public bool IsClinicLinked { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string? TargetCommunity { get; set; }
    public string OutreachCode { get; set; } = string.Empty;
    public PatientIdMode PatientIdMode { get; set; }
    public int RegisteredCount { get; set; }
    public int? BatchSize { get; set; }
    public int AvailableIdCount { get; set; }
    public bool WorksOffline { get; set; }
    /// <summary>Its patients are registered on the outreach computer, not here.</summary>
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
    public string FullName { get; set; } = string.Empty;
    public int Age { get; set; }
    public string Sex { get; set; } = string.Empty;
    public string Status { get; set; } = "Dewormed";
}

/// <summary>MedReach's report across every programme and location.</summary>
public class ConsolidatedReportDto
{
    public Renaissance.Web.ViewModels.StakeholdersDashboardViewModel Overview { get; set; } = new();
    public List<LocationSummaryDto> Locations { get; set; } = [];
    public List<ReportOutreachDto> Outreaches { get; set; } = [];
}

public class LocationSummaryDto
{
    public string? Location { get; set; }
    public bool OutsideOutreach { get; set; }
    public int Outreaches { get; set; }
    public int HimPatients { get; set; }
    public int VisionFirstPatients { get; set; }
    public int Patients { get; set; }
    public int PatientsThisMonth { get; set; }
    public int Visits { get; set; }
    public int ActivityRegistrations { get; set; }
}

public class ReportOutreachDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public CareProgramType ProgramType { get; set; }
    public CareProgramStatus Status { get; set; }
    public string? Location { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

public class OutreachStakeholdersDashboardDto
{
    public Guid ProgramId { get; set; }
    public string ProgramName { get; set; } = string.Empty;
    public string ProgramType { get; set; } = string.Empty;
    public string? Location { get; set; }
    public string Status { get; set; } = string.Empty;
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public int TotalRegistrations { get; set; }
    public int RegistrationsThisMonth { get; set; }
    public int? TargetBatchSize { get; set; }
    public List<LabelCountDto> StatusBreakdown { get; set; } = [];
    public List<LabelCountDto> SexDistribution { get; set; } = [];
    public List<LabelCountDto> AgeGroupDistribution { get; set; } = [];
    public List<DailyCountDto> RegistrationTrend { get; set; } = [];
}

public class StakeholdersOutreachOverviewDto
{
    public DateTime GeneratedAt { get; set; }
    public Renaissance.Web.ViewModels.StakeholdersDashboardViewModel? FacilityOverview { get; set; }
    public List<OutreachStakeholdersDashboardDto> OutreachDashboards { get; set; } = [];
}

public class LabelCountDto
{
    public string Label { get; set; } = string.Empty;
    public int Count { get; set; }
    public double Percent { get; set; }
}

public class DailyCountDto
{
    public DateOnly Date { get; set; }
    public int Count { get; set; }
}

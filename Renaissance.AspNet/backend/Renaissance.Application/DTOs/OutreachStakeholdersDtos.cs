namespace Renaissance.Application.DTOs;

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
    public StakeholdersDashboardDto? FacilityOverview { get; set; }
    public List<OutreachStakeholdersDashboardDto> OutreachDashboards { get; set; } = [];
}

/// <summary>MedReach's report across every programme and location.</summary>
public class ConsolidatedReportDto
{
    public StakeholdersDashboardDto Overview { get; set; } = new();
    public List<LocationSummaryDto> Locations { get; set; } = [];
    public List<ReportOutreachDto> Outreaches { get; set; } = [];
}

public class LocationSummaryDto
{
    /// <summary>Null when the outreach has no location, or the patients were registered outside any outreach.</summary>
    public string? Location { get; set; }
    public bool OutsideOutreach { get; set; }
    public int Outreaches { get; set; }
    public int HimPatients { get; set; }
    public int VisionFirstPatients { get; set; }
    public int Patients { get; set; }
    public int PatientsThisMonth { get; set; }
    public int Visits { get; set; }
    /// <summary>Deworming, nets and similar registrations, which are not patients.</summary>
    public int ActivityRegistrations { get; set; }
}

public class ReportOutreachDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public Renaissance.Domain.Enums.CareProgramType ProgramType { get; set; }
    public Renaissance.Domain.Enums.CareProgramStatus Status { get; set; }
    public string? Location { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
}

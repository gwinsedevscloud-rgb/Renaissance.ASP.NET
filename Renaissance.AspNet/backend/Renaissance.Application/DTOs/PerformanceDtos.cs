namespace Renaissance.Application.DTOs;

public class StaffPerformanceRowDto
{
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? RoleName { get; set; }
    public bool IsActive { get; set; }

    /// <summary>Patients this person registered.</summary>
    public int Registered { get; set; }

    // Distinct patients this person attended in each service.
    public int Triage { get; set; }
    public int Consultation { get; set; }
    public int Laboratory { get; set; }
    public int Pharmacy { get; set; }
    public int Dental { get; set; }
    public int Eye { get; set; }
    public int Ancillary { get; set; }
    public int CancerCare { get; set; }
    public int PostEyeSurgery { get; set; }
    public int Ecg { get; set; }

    /// <summary>Distinct patients attended across every service.</summary>
    public int Attended { get; set; }

    public DateTime? LastActivityUtc { get; set; }
}

public class StaffPerformanceReportDto
{
    public List<StaffPerformanceRowDto> Staff { get; set; } = [];
    public int TotalRegistered { get; set; }
    public int TotalPatientsAttended { get; set; }

    /// <summary>Registrations saved without a staff name, from before names were recorded.</summary>
    public int UnnamedRegistrations { get; set; }
    /// <summary>Service entries saved without a staff name.</summary>
    public int UnnamedServices { get; set; }
}
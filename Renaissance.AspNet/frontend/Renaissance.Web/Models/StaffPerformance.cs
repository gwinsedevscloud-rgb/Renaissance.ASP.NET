namespace Renaissance.Web.Models;

public class StaffPerformanceRow
{
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? RoleName { get; set; }
    public bool IsActive { get; set; }
    public int Registered { get; set; }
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
    public int Attended { get; set; }
    public DateTime? LastActivityUtc { get; set; }
}

public class StaffPerformanceReport
{
    public List<StaffPerformanceRow> Staff { get; set; } = [];
    public int TotalRegistered { get; set; }
    public int TotalPatientsAttended { get; set; }
    public int UnnamedRegistrations { get; set; }
    public int UnnamedServices { get; set; }
}
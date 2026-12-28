namespace Renaissance.Web.Models;

public class HimReport
{
    public DateTime GeneratedAt { get; set; }
    public List<ReportOutreachDto> Outreaches { get; set; } = [];
    public int PeopleReached { get; set; }
    public int Registered { get; set; }
    public int Attended { get; set; }
    public int ServiceRecords { get; set; }
    public int Referred { get; set; }
    public List<DailyCountDto> RegistrationsByDay { get; set; } = [];
    public List<ReportBreakdown> Registration { get; set; } = [];
    public List<ReportAgeRow> AgeAndSex { get; set; } = [];
    public List<ReportService> Services { get; set; } = [];
    public List<ReportBreakdown> Indicators { get; set; } = [];
    public List<ReportTest> Tests { get; set; } = [];
    public List<ReportAgeRow> Prevention { get; set; } = [];
    public int CondomsGiven { get; set; }
    public ReportPharmacy Pharmacy { get; set; } = new();
    public List<ReportBreakdown> Conditions { get; set; } = [];
}

public class ReportBreakdown
{
    public string Title { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;
    public int People { get; set; }
    public List<LabelCountDto> Rows { get; set; } = [];
}

/// <summary>Male and female, or dewormed and given a net.</summary>
public class ReportAgeRow
{
    public string AgeGroup { get; set; } = string.Empty;
    public int First { get; set; }
    public int Second { get; set; }
    public int Total { get; set; }
}

public class ReportService
{
    public string Name { get; set; } = string.Empty;
    public int Patients { get; set; }
    public int Male { get; set; }
    public int Female { get; set; }
    public int Records { get; set; }
    public double Percent { get; set; }
}

public class ReportTest
{
    public string Name { get; set; } = string.Empty;
    public int Tested { get; set; }
    public int Positive { get; set; }
    public int Negative { get; set; }
    public int Unclear { get; set; }
    public double PositivePercent { get; set; }
}

public class ReportPharmacy
{
    public int Prescribed { get; set; }
    public int Given { get; set; }
    public int Substituted { get; set; }
    public int NotGiven { get; set; }
    public int Waiting { get; set; }
}

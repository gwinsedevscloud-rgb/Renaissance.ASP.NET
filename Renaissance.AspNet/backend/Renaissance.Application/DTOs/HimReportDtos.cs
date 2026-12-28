namespace Renaissance.Application.DTOs;

/// <summary>Health-in-Motion figures, under the same headings as the team's KoboToolbox form.</summary>
public class HimReportDto
{
    public DateTime GeneratedAt { get; set; }
    public List<ReportOutreachDto> Outreaches { get; set; } = [];

    /// <summary>Registered, or given a service, in the period. Every percentage of people is out of this number.</summary>
    public int PeopleReached { get; set; }
    public int Registered { get; set; }
    public int Attended { get; set; }
    public int ServiceRecords { get; set; }
    public int Referred { get; set; }

    public List<DailyCountDto> RegistrationsByDay { get; set; } = [];
    public List<ReportBreakdownDto> Registration { get; set; } = [];
    public List<ReportAgeRowDto> AgeAndSex { get; set; } = [];
    public List<ReportServiceDto> Services { get; set; } = [];
    public List<ReportBreakdownDto> Indicators { get; set; } = [];
    public List<ReportTestDto> Tests { get; set; } = [];
    public List<ReportAgeRowDto> Prevention { get; set; } = [];
    public int CondomsGiven { get; set; }
    public ReportPharmacyDto Pharmacy { get; set; } = new();
    public List<ReportBreakdownDto> Conditions { get; set; } = [];
}

/// <summary>One question and how many people gave each answer.</summary>
public class ReportBreakdownDto
{
    public string Title { get; set; } = string.Empty;
    public string Note { get; set; } = string.Empty;

    /// <summary>People the percentages are worked out from.</summary>
    public int People { get; set; }
    public List<LabelCountDto> Rows { get; set; } = [];
}

/// <summary>Two counts for one age group: male and female, or dewormed and given a net.</summary>
public class ReportAgeRowDto
{
    public string AgeGroup { get; set; } = string.Empty;
    public int First { get; set; }
    public int Second { get; set; }
    public int Total { get; set; }
}

public class ReportServiceDto
{
    public string Name { get; set; } = string.Empty;
    public int Patients { get; set; }
    public int Male { get; set; }
    public int Female { get; set; }
    public int Records { get; set; }
    public double Percent { get; set; }
}

public class ReportTestDto
{
    public string Name { get; set; } = string.Empty;
    public int Tested { get; set; }
    public int Positive { get; set; }
    public int Negative { get; set; }

    /// <summary>The result was not written as positive or negative.</summary>
    public int Unclear { get; set; }
    public double PositivePercent { get; set; }
}

public class ReportPharmacyDto
{
    public int Prescribed { get; set; }
    public int Given { get; set; }
    public int Substituted { get; set; }
    public int NotGiven { get; set; }
    public int Waiting { get; set; }
}

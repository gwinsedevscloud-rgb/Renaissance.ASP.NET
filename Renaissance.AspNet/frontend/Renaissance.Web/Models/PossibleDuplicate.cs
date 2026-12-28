namespace Renaissance.Web.Models;

/// <summary>A registered patient who looks like the one being registered.</summary>
public class PatientMatch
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

public class PossibleDuplicate
{
    public string Message { get; set; } = string.Empty;
    public List<PatientMatch> Matches { get; set; } = [];
}

/// <summary>The API saved nothing because the patient looks already registered.</summary>
public class PossibleDuplicateException(PossibleDuplicate duplicate) : InvalidOperationException(duplicate.Message)
{
    public List<PatientMatch> Matches { get; } = duplicate.Matches;
}

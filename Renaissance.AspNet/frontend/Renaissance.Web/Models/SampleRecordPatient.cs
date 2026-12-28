namespace Renaissance.Web.Models;

public class SampleRecordPatient
{
    public Guid PatientId { get; set; }
    public string PatientNumber { get; set; } = string.Empty;
    public string? FullName { get; set; }
    public bool IsMadeUp { get; set; }
    public bool Archived { get; set; }
    public Dictionary<string, int> Records { get; set; } = [];
    public int StaffRecords { get; set; }
}

/// <summary>The API refused to save because someone else changed the record first.</summary>
public class RecordChangedException(string message) : InvalidOperationException(message);

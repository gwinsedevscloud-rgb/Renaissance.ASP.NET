namespace Renaissance.Application.DTOs;

/// <summary>A patient with made-up records that earlier versions of the app added at start-up.</summary>
public class SampleRecordPatientDto
{
    public Guid PatientId { get; set; }
    public string PatientNumber { get; set; } = string.Empty;

    /// <summary>Left empty for a patient registered by staff.</summary>
    public string? FullName { get; set; }

    /// <summary>The patient does not exist. False when only some of the records below were added to a patient registered by staff.</summary>
    public bool IsMadeUp { get; set; }
    public bool Archived { get; set; }

    /// <summary>Made-up records by station, e.g. Laboratory: 5.</summary>
    public Dictionary<string, int> Records { get; set; } = [];

    /// <summary>Records on this patient that staff entered.</summary>
    public int StaffRecords { get; set; }
}

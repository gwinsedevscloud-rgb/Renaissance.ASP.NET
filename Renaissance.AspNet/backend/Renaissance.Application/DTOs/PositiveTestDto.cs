namespace Renaissance.Application.DTOs;

/// <summary>A test whose latest result for the patient is positive.</summary>
public class PositiveTestDto
{
    public Guid PatientId { get; set; }
    public string TestName { get; set; } = "";
    public string Result { get; set; } = "";
    public DateTime? Date { get; set; }
}

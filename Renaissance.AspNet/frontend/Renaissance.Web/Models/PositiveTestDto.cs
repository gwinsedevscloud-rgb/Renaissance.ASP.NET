namespace Renaissance.Web.Models;

/// <summary>A test whose latest result for the patient is positive.</summary>
public sealed class PositiveTestDto
{
    public Guid PatientId { get; set; }
    public string TestName { get; set; } = "";
    public string Result { get; set; } = "";
    public DateTime? Date { get; set; }
}

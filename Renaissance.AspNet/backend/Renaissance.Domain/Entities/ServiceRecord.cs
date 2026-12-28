using System.Text.Json.Serialization;
using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

/// <summary>
/// A visit to a service point whose questions are defined in ServiceForms (cancer care, post eye surgery, ECG).
/// A new service point of this kind needs no new table.
/// </summary>
public class ServiceRecord : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }

    [JsonIgnore]
    public Patient? Patient { get; set; }

    public AppModule Module { get; set; }
    public Dictionary<string, string> Answers { get; set; } = [];
}

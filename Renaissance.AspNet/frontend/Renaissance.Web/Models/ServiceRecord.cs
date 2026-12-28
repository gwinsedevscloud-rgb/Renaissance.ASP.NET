namespace Renaissance.Web.Models;

/// <summary>A visit to a service point whose questions come from ServiceForms.</summary>
public class ServiceRecord : AuditEntity
{
    public Guid Id { get; set; }
    public Guid PatientId { get; set; }
    public AppModule Module { get; set; }
    public Dictionary<string, string> Answers { get; set; } = [];
}

using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

public class HospitalModuleConfig
{
    /// <summary><see cref="Guid.Empty"/> is the default for organizations that have not saved their own.</summary>
    public Guid TenantId { get; set; }
    public AppModule Module { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int SortOrder { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
}

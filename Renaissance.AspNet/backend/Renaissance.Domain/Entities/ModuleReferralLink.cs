using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

public class ModuleReferralLink
{
    public Guid TenantId { get; set; }
    public AppModule SourceModule { get; set; }
    public AppModule TargetModule { get; set; }
}

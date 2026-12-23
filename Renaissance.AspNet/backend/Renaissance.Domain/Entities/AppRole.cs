namespace Renaissance.Domain.Entities;

public class AppRole : AuditEntity
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystem { get; set; }

    /// <summary>Null for a standard role that every organization starts with.</summary>
    public Guid? TenantId { get; set; }

    /// <summary>The standard role this is an organization's own version of; it replaces that role for them.</summary>
    public Guid? BaseRoleId { get; set; }

    public ICollection<RoleModuleAccess> ModuleAccess { get; set; } = new List<RoleModuleAccess>();
    public ICollection<AppUser> Users { get; set; } = new List<AppUser>();
}

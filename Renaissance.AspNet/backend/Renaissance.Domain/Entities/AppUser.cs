namespace Renaissance.Domain.Entities;

public class AppUser : AuditEntity
{
    public Guid Id { get; set; }
    /// <summary>Null = platform-level user (super admin). Otherwise belongs to one organization.</summary>
    public Guid? TenantId { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    /// <summary>Where sign-in details are sent. Optional.</summary>
    public string? Email { get; set; }
    public string PasswordHash { get; set; } = string.Empty;
    public Guid RoleId { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>The password was given by someone else or is a weak one: nothing else works until it is changed.</summary>
    public bool MustChangePassword { get; set; }

    /// <summary>Wrong passwords in a row since the last good sign-in.</summary>
    public int FailedLoginCount { get; set; }
    public DateTime? LockoutEndUtc { get; set; }

    public Tenant? Tenant { get; set; }
    public AppRole? Role { get; set; }
    public ICollection<UserModuleAccess> ModuleAccess { get; set; } = new List<UserModuleAccess>();
}

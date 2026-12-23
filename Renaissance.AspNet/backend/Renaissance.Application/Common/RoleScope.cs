using Renaissance.Application.Services;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common;

/// <summary>
/// Organizations start with the same standard roles. When one of them changes or deletes a standard role,
/// it gets its own version and the others keep the standard one.
/// </summary>
public static class RoleScope
{
    public static IQueryable<AppRole> VisibleTo(IQueryable<AppRole> roles, Guid? tenantId)
    {
        var live = roles.Where(r => !r.Archived);
        if (tenantId is null)
        {
            return live.Where(r => r.TenantId == null);
        }

        // An archived own version still hides the standard role: that is how an organization deletes one.
        return live.Where(r => r.TenantId == tenantId
            || (r.TenantId == null
                && r.Id != TenantService.PlatformAdministratorRoleId
                && !roles.Any(own => own.TenantId == tenantId && own.BaseRoleId == r.Id)));
    }

    /// <summary>Standard administrator roles belong to the platform; an organization cannot change them.</summary>
    public static bool IsReadOnlyFor(AppRole role, Guid? tenantId)
        => tenantId is not null
           && role.TenantId is null
           && (role.IsSystem || role.Id == TenantService.TenantAdministratorRoleId);
}

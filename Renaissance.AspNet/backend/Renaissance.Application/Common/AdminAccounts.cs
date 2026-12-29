using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common;

/// <summary>
/// At MedReach the M&amp;E officer runs the organization. The main administrator account stays in the background:
/// only an administrator sees it, and its roles cannot be given to staff. Other organizations are not affected.
/// </summary>
public static class AdminAccounts
{
    public static bool AppliesTo(Guid? tenantId) => tenantId == Tenant.DefaultTenantId;

    /// <summary>The Administrator and Tenant Administrator roles.</summary>
    public static bool IsAdminRole(AppRole? role)
        => role is not null && (role.IsSystem || role.Id == TenantService.TenantAdministratorRoleId);

    public static readonly Expression<Func<AppUser, bool>> IsAdmin =
        u => u.Role != null && (u.Role.IsSystem || u.RoleId == TenantService.TenantAdministratorRoleId);

    public static readonly Expression<Func<AppUser, bool>> IsStaff =
        u => u.Role == null || (!u.Role.IsSystem && u.RoleId != TenantService.TenantAdministratorRoleId);

    /// <summary>True when the signed-in person must not see administrator accounts.</summary>
    public static async Task<bool> AreHiddenAsync(IApplicationDbContext db, ITenantContext tenant, CancellationToken cancellationToken)
    {
        if (!AppliesTo(tenant.TenantId))
        {
            return false;
        }

        var caller = tenant.UserName;
        return !await db.Users.AsNoTracking()
            .Where(u => u.TenantId == tenant.TenantId && u.UserName == caller && !u.Archived && u.IsActive)
            .AnyAsync(IsAdmin, cancellationToken);
    }

    /// <summary>The accounts the signed-in person may see.</summary>
    public static async Task<IQueryable<AppUser>> VisibleAsync(
        IQueryable<AppUser> users, IApplicationDbContext db, ITenantContext tenant, CancellationToken cancellationToken)
        => await AreHiddenAsync(db, tenant, cancellationToken) ? users.Where(IsStaff) : users;
}

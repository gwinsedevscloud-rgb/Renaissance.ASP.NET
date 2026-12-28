using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;
using System.Security.Claims;

namespace Renaissance.Api.Authorization;

public sealed class ModuleAuthorizationHandler : AuthorizationHandler<ModuleRequirement>
{
    private readonly RenaissanceDbContext _db;
    private readonly IHospitalModuleService _hospitalModules;

    public ModuleAuthorizationHandler(RenaissanceDbContext db, IHospitalModuleService hospitalModules)
    {
        _db = db;
        _hospitalModules = hospitalModules;
    }

    protected override async Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        ModuleRequirement requirement)
    {
        var userIdValue = context.User.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? context.User.FindFirstValue("sub");
        if (!Guid.TryParse(userIdValue, out var userId))
        {
            return;
        }

        var user = await _db.Users.AsNoTracking()
            .Where(u => u.Id == userId && u.IsActive && !u.Archived)
            .Select(u => new
            {
                TenantId = u.TenantId,
                IsTenantSystemAdmin = u.TenantId != null && u.Role != null && u.Role.IsSystem,
                RoleModules = u.Role!.ModuleAccess.Select(m => m.Module),
                UserModules = u.ModuleAccess.Select(m => m.Module)
            })
            .FirstOrDefaultAsync();

        if (user is null)
        {
            return;
        }

        // Platform users (no tenant) only get explicitly assigned modules (e.g. Organizations).
        // Tenant system admins get all modules except platform-only Tenants.
        IEnumerable<AppModule> modules;
        if (user.TenantId is null)
        {
            modules = user.UserModules.Any() ? user.UserModules : user.RoleModules;
        }
        else if (user.IsTenantSystemAdmin)
        {
            modules = AppModuleCatalog.All.Where(m => m != AppModule.Tenants);
        }
        else
        {
            modules = user.UserModules.Any() ? user.UserModules : user.RoleModules;
        }

        var held = modules.ToHashSet();
        foreach (var module in requirement.AnyOf)
        {
            // Organization management is platform-only, whatever a role or user record says.
            if (!held.Contains(module) || (user.TenantId is not null && module == AppModule.Tenants))
            {
                continue;
            }

            if (await _hospitalModules.IsModuleEnabledAsync(module))
            {
                context.Succeed(requirement);
                return;
            }
        }
    }
}

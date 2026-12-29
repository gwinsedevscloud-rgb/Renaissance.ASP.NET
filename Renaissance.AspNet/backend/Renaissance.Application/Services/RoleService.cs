using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class RoleService : IRoleService
{
    private readonly IApplicationDbContext _db;
    private readonly IHospitalModuleService _hospitalModules;
    private readonly ITenantContext _tenant;

    public RoleService(IApplicationDbContext db, IHospitalModuleService hospitalModules, ITenantContext tenant)
    {
        _db = db;
        _hospitalModules = hospitalModules;
        _tenant = tenant;
    }

    private IQueryable<AppRole> VisibleRoles() => RoleScope.VisibleTo(_db.Roles, _tenant.TenantId);

    /// <summary>Standard roles are used by every organization, so only this organization's users are counted.</summary>
    private IQueryable<AppRole> WithDetails(IQueryable<AppRole> roles)
    {
        var tenantId = _tenant.TenantId;
        return roles
            .Include(r => r.ModuleAccess)
            .Include(r => r.Users.Where(u => tenantId == null || u.TenantId == tenantId));
    }

    public async Task<List<RoleDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var roles = await WithDetails(VisibleRoles().AsNoTracking())
            .OrderBy(r => r.Name)
            .ToListAsync(cancellationToken);

        // MedReach staff are never given these, so they are not offered anywhere.
        return roles.Where(r => !AdminAccounts.AppliesTo(_tenant.TenantId) || !AdminAccounts.IsAdminRole(r))
            .Select(ToDto).ToList();
    }

    public async Task<RoleDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var role = await WithDetails(VisibleRoles().AsNoTracking())
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role is null || (AdminAccounts.IsAdminRole(role) && await AdminAccounts.AreHiddenAsync(_db, _tenant, cancellationToken)))
        {
            return null;
        }

        return ToDto(role);
    }

    public async Task<List<ModuleDescriptorDto>> GetModulesAsync(CancellationToken cancellationToken = default)
    {
        var enabled = (await _hospitalModules.GetEnabledModulesAsync(cancellationToken)).ToHashSet();
        var list = AppModuleCatalog.All
            .Where(enabled.Contains)
            .Select(m => new ModuleDescriptorDto
            {
                Module = m,
                Name = AppModuleCatalog.DisplayName(m),
                Description = AppModuleCatalog.Description(m)
            })
            .ToList();
        return list;
    }

    public async Task<RoleDto> CreateAsync(SaveRoleRequest request, CancellationToken cancellationToken = default)
    {
        var name = ValidateName(request.Name);
        if (await VisibleRoles().AnyAsync(r => r.Name == name, cancellationToken))
        {
            throw new InvalidOperationException("A role with that name already exists.");
        }

        var role = new AppRole
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant.TenantId,
            Name = name,
            Description = request.Description?.Trim(),
            IsSystem = false
        };
        AuditHelper.SetCreated(role);
        ApplyModules(role, request.Modules);
        _db.Roles.Add(role);
        await _db.SaveChangesAsync(cancellationToken);
        return (await GetByIdAsync(role.Id, cancellationToken))!;
    }

    public async Task<RoleDto?> UpdateAsync(Guid id, SaveRoleRequest request, CancellationToken cancellationToken = default)
    {
        var role = await VisibleRoles()
            .Include(r => r.ModuleAccess)
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role is null)
        {
            return null;
        }

        EnsureEditable(role);
        var name = ValidateName(request.Name);
        if (await VisibleRoles().AnyAsync(r => r.Id != id && r.Name == name, cancellationToken))
        {
            throw new InvalidOperationException("A role with that name already exists.");
        }

        if (_tenant.TenantId is Guid tenantId && role.TenantId is null)
        {
            role = await CopyForOrganizationAsync(role, tenantId, cancellationToken);
        }

        if (!role.IsSystem)
        {
            role.Name = name;
        }

        role.Description = request.Description?.Trim();
        ApplyModules(role, request.Modules);
        AuditHelper.SetUpdated(role);
        await _db.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(role.Id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var role = await WithDetails(VisibleRoles())
            .FirstOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (role is null)
        {
            return false;
        }

        EnsureEditable(role);
        if (role.IsSystem)
        {
            throw new InvalidOperationException("The Administrator role cannot be deleted.");
        }

        if (role.Users.Any(u => !u.Archived))
        {
            throw new InvalidOperationException("Reassign or remove users before deleting this role.");
        }

        if (_tenant.TenantId is Guid tenantId && role.TenantId is null)
        {
            // Archived own version: hides the standard role here without touching other organizations.
            var hidden = new AppRole
            {
                Id = Guid.NewGuid(),
                TenantId = tenantId,
                BaseRoleId = role.Id,
                Name = role.Name,
                Description = role.Description
            };
            AuditHelper.SetCreated(hidden);
            AuditHelper.SoftDelete(hidden);
            _db.Roles.Add(hidden);
        }
        else
        {
            AuditHelper.SoftDelete(role);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private void EnsureEditable(AppRole role)
    {
        if (RoleScope.IsReadOnlyFor(role, _tenant.TenantId))
        {
            throw new InvalidOperationException("This is a standard administrator role and cannot be changed.");
        }
    }

    /// <summary>Gives the organization its own version of a standard role and moves its users onto it.</summary>
    private async Task<AppRole> CopyForOrganizationAsync(AppRole standard, Guid tenantId, CancellationToken cancellationToken)
    {
        var copy = new AppRole
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            BaseRoleId = standard.Id,
            Name = standard.Name,
            Description = standard.Description
        };
        AuditHelper.SetCreated(copy);
        _db.Roles.Add(copy);

        var users = await _db.Users
            .Where(u => u.TenantId == tenantId && u.RoleId == standard.Id)
            .ToListAsync(cancellationToken);
        foreach (var user in users)
        {
            user.RoleId = copy.Id;
        }

        return copy;
    }

    private static void ApplyModules(AppRole role, IEnumerable<AppModule> modules)
    {
        var selected = modules.Distinct().ToHashSet();
        if (role.IsSystem)
        {
            selected = AppModuleCatalog.All.ToHashSet();
        }

        role.ModuleAccess.Clear();
        foreach (var module in selected)
        {
            role.ModuleAccess.Add(new RoleModuleAccess { RoleId = role.Id, Module = module });
        }
    }

    private static string ValidateName(string? name)
    {
        var value = name?.Trim() ?? string.Empty;
        if (value.Length < 2)
        {
            throw new InvalidOperationException("Role name is required.");
        }

        return value;
    }

    private RoleDto ToDto(AppRole role)
    {
        var modules = role.IsSystem
            ? AppModuleCatalog.All.ToList()
            : role.ModuleAccess.Select(m => m.Module).Distinct().OrderBy(m => m).ToList();

        return new RoleDto
        {
            Id = role.Id,
            Name = role.Name,
            Description = role.Description,
            IsSystem = role.IsSystem,
            IsReadOnly = RoleScope.IsReadOnlyFor(role, _tenant.TenantId),
            UserCount = role.Users.Count(u => !u.Archived),
            Modules = modules
        };
    }
}

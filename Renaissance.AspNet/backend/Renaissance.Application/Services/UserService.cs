using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class UserService : IUserService
{
    private readonly IApplicationDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITenantContext _tenant;
    private readonly IStaffEmailService _emails;

    public UserService(IApplicationDbContext db, IPasswordHasher passwordHasher, ITenantContext tenant, IStaffEmailService emails)
    {
        _emails = emails;
        _db = db;
        _passwordHasher = passwordHasher;
        _tenant = tenant;
    }

    private IQueryable<AppUser> TenantUsers()
    {
        var tenantId = _tenant.RequireTenantId();
        return _db.Users.Where(u => !u.Archived && u.TenantId == tenantId);
    }

    private Task<IQueryable<AppUser>> VisibleUsersAsync(CancellationToken cancellationToken)
        => AdminAccounts.VisibleAsync(TenantUsers(), _db, _tenant, cancellationToken);

    /// <summary>MedReach staff are never given an administrator role. An administrator keeps the one they have.</summary>
    private void EnsureAssignable(AppRole role, Guid? currentRoleId)
    {
        if (AdminAccounts.AppliesTo(_tenant.TenantId) && AdminAccounts.IsAdminRole(role) && role.Id != currentRoleId)
        {
            throw new InvalidOperationException($"The {role.Name} role cannot be given to staff. Choose another role, such as M&E.");
        }
    }

    public async Task<List<UserDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.RequireTenantId();
        var users = await (await VisibleUsersAsync(cancellationToken)).AsNoTracking()
            .Include(u => u.Role)
            .Include(u => u.ModuleAccess)
            .OrderBy(u => u.FullName)
            .ToListAsync(cancellationToken);
        var outreaches = await OutreachesByUserAsync(tenantId, cancellationToken);
        var result = users.Select(ToDto).ToList();
        foreach (var dto in result)
        {
            dto.CareProgramIds = outreaches.GetValueOrDefault(dto.Id) ?? [];
        }

        return result;
    }

    public async Task<UserDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await (await VisibleUsersAsync(cancellationToken)).AsNoTracking()
            .Include(u => u.Role)
            .ThenInclude(r => r!.ModuleAccess)
            .Include(u => u.ModuleAccess)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return null;
        }

        var dto = ToDto(user);
        var outreaches = await OutreachesByUserAsync(_tenant.RequireTenantId(), cancellationToken);
        dto.CareProgramIds = outreaches.GetValueOrDefault(dto.Id) ?? [];
        return dto;
    }

    private async Task<Dictionary<Guid, List<Guid>>> OutreachesByUserAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        var rows = await _db.CareProgramStaff.AsNoTracking()
            .Where(s => !s.CareProgram!.Archived && s.CareProgram.TenantId == tenantId)
            .Select(s => new { s.UserId, s.CareProgramId })
            .ToListAsync(cancellationToken);
        return rows.GroupBy(r => r.UserId).ToDictionary(g => g.Key, g => g.Select(r => r.CareProgramId).ToList());
    }

    public async Task<UserDto> CreateAsync(CreateUserRequest request, CancellationToken cancellationToken = default)
    {
        var userName = ValidateUserName(request.UserName);
        ValidateFullName(request.FullName);
        PasswordRules.Validate(request.Password, userName);

        var tenantId = _tenant.RequireTenantId();
        if (await _db.Users.AnyAsync(u => u.TenantId == tenantId && u.UserName == userName && !u.Archived, cancellationToken))
        {
            throw new InvalidOperationException("That username is already in use.");
        }

        var role = await RoleScope.VisibleTo(_db.Roles, _tenant.TenantId)
            .Include(r => r.ModuleAccess)
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new InvalidOperationException("Role not found.");

        if (string.Equals(role.Name, "Platform Administrator", StringComparison.OrdinalIgnoreCase)
            || role.Id == TenantService.PlatformAdministratorRoleId)
        {
            throw new InvalidOperationException("Platform Administrator accounts can only be created by the platform.");
        }

        EnsureAssignable(role, null);
        await EnsureMayManageAsync(role.IsSystem, cancellationToken);
        var modules = ResolveRequestedModules(request.Modules, role);
        UserModuleResolver.ValidateModules(modules, role);
        modules = modules.Where(m => m != AppModule.Tenants).ToList();

        var user = new AppUser
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            UserName = userName,
            FullName = request.FullName.Trim(),
            Email = StaffEmailService.Tidy(request.Email),
            PasswordHash = _passwordHasher.Hash(request.Password),
            RoleId = request.RoleId,
            IsActive = request.IsActive,
            MustChangePassword = true
        };
        UserModuleResolver.ApplyModules(user, modules, role);
        AuditHelper.SetCreated(user);
        _db.Users.Add(user);
        await SetOutreachesAsync(user.Id, tenantId, request.CareProgramIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        // The account stands even when the message cannot go out; it can be sent again later.
        var problem = user is { Email: not null, IsActive: true } && _emails.AppliesTo(tenantId)
            ? await _emails.SendSignInDetailsAsync(user, role.Name, request.Password, SignInEmailKind.Welcome, cancellationToken)
            : NotTried;
        var created = (await GetByIdAsync(user.Id, cancellationToken))!;
        if (!ReferenceEquals(problem, NotTried))
        {
            created.EmailSent = problem is null;
            created.EmailProblem = problem;
        }

        return created;
    }

    private const string NotTried = "-";

    public async Task<UserDto?> SendSignInDetailsAsync(Guid id, bool newPassword, CancellationToken cancellationToken = default)
    {
        var user = await (await VisibleUsersAsync(cancellationToken)).Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return null;
        }

        if (!_emails.AppliesTo(_tenant.TenantId))
        {
            throw new InvalidOperationException("Sign-in details cannot be emailed for this organization.");
        }

        await EnsureMayManageAsync(user.Role?.IsSystem == true, cancellationToken);
        if (!user.IsActive)
        {
            throw new InvalidOperationException("This account is disabled. Make it active first.");
        }

        if (string.IsNullOrEmpty(user.Email))
        {
            throw new InvalidOperationException("Add an email address for this person first.");
        }

        // Passwords are never kept in a readable form, so one that was given out earlier can only be replaced.
        var replace = newPassword || user.MustChangePassword;
        if (replace && string.Equals(user.UserName, _tenant.UserName, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("To change your own password, use Change password in your account menu.");
        }

        string? password = null;
        if (replace)
        {
            do
            {
                password = StarterPassword.New();
            }
            while (PasswordRules.Problem(password, user.UserName) is not null);
        }

        // Sent before it is saved: when the message fails, the old password keeps working.
        var problem = await _emails.SendSignInDetailsAsync(user, user.Role?.Name ?? string.Empty, password,
            newPassword ? SignInEmailKind.NewPassword : SignInEmailKind.Reminder, cancellationToken);
        if (problem is not null)
        {
            throw new InvalidOperationException(password is null ? problem : $"{problem} The password was not changed.");
        }

        if (password is not null)
        {
            user.PasswordHash = _passwordHasher.Hash(password);
            user.MustChangePassword = true;
            user.FailedLoginCount = 0;
            user.LockoutEndUtc = null;
            AuditHelper.SetUpdated(user);
            await _db.SaveChangesAsync(CancellationToken.None);
        }

        var dto = (await GetByIdAsync(id, cancellationToken))!;
        dto.EmailSent = true;
        return dto;
    }

    public async Task<UserDto?> UpdateAsync(Guid id, UpdateUserRequest request, CancellationToken cancellationToken = default)
    {
        var user = await (await VisibleUsersAsync(cancellationToken))
            .Include(u => u.Role)
            .Include(u => u.ModuleAccess)
            .FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return null;
        }

        ValidateFullName(request.FullName);
        var role = await RoleScope.VisibleTo(_db.Roles, _tenant.TenantId)
            .Include(r => r.ModuleAccess)
            .FirstOrDefaultAsync(r => r.Id == request.RoleId, cancellationToken)
            ?? throw new InvalidOperationException("Role not found.");

        if (role.Id == TenantService.PlatformAdministratorRoleId)
        {
            throw new InvalidOperationException("Platform Administrator accounts can only be created by the platform.");
        }

        EnsureAssignable(role, user.RoleId);
        // MedReach cannot make a new administrator, so its last one must not lose the role either.
        var losesRole = AdminAccounts.AppliesTo(_tenant.TenantId) && !role.IsSystem;
        if (user.Role?.IsSystem == true && (!request.IsActive || losesRole))
        {
            var otherAdmins = await TenantUsers().CountAsync(
                u => u.Id != id && u.IsActive && u.Role != null && u.Role.IsSystem,
                cancellationToken);
            if (otherAdmins == 0)
            {
                throw new InvalidOperationException(request.IsActive
                    ? "Cannot change the role of the last administrator."
                    : "Cannot disable the last administrator.");
            }
        }

        await EnsureMayManageAsync(role.IsSystem || user.Role?.IsSystem == true, cancellationToken);
        var modules = ResolveRequestedModules(request.Modules, role);
        UserModuleResolver.ValidateModules(modules, role);
        modules = modules.Where(m => m != AppModule.Tenants).ToList();

        user.FullName = request.FullName.Trim();
        user.Email = request.Email is null ? user.Email : StaffEmailService.Tidy(request.Email);
        user.RoleId = request.RoleId;
        user.IsActive = request.IsActive;
        if (!string.IsNullOrWhiteSpace(request.Password))
        {
            PasswordRules.Validate(request.Password, user.UserName);
            user.PasswordHash = _passwordHasher.Hash(request.Password);
            // Someone else now knows it, so its owner picks their own at the next sign-in.
            user.MustChangePassword = !string.Equals(user.UserName, _tenant.UserName, StringComparison.OrdinalIgnoreCase);
            user.FailedLoginCount = 0;
            user.LockoutEndUtc = null;
        }

        UserModuleResolver.ApplyModules(user, modules, role);
        AuditHelper.SetUpdated(user);
        await SetOutreachesAsync(user.Id, _tenant.RequireTenantId(), request.CareProgramIds, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return await GetByIdAsync(id, cancellationToken);
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var user = await (await VisibleUsersAsync(cancellationToken)).Include(u => u.Role).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);
        if (user is null)
        {
            return false;
        }

        await EnsureMayManageAsync(user.Role?.IsSystem == true, cancellationToken);
        if (user.Role?.IsSystem == true)
        {
            var otherAdmins = await TenantUsers().CountAsync(
                u => u.Id != id && u.IsActive && u.Role != null && u.Role.IsSystem,
                cancellationToken);
            if (otherAdmins == 0)
            {
                throw new InvalidOperationException("Cannot delete the last administrator.");
            }
        }

        AuditHelper.SoftDelete(user);
        user.IsActive = false;
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    /// <summary>Replaces the user's current and upcoming outreaches. Finished ones are left as history.</summary>
    private async Task SetOutreachesAsync(Guid userId, Guid tenantId, List<Guid>? programIds, CancellationToken cancellationToken)
    {
        if (programIds is null)
        {
            return;
        }

        var open = await _db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived && p.TenantId == tenantId
                && (p.Status == CareProgramStatus.Active || p.Status == CareProgramStatus.Draft))
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var wanted = programIds.Where(open.Contains).ToHashSet();

        var current = await _db.CareProgramStaff
            .Where(s => s.UserId == userId && open.Contains(s.CareProgramId))
            .ToListAsync(cancellationToken);

        _db.CareProgramStaff.RemoveRange(current.Where(s => !wanted.Contains(s.CareProgramId)));
        foreach (var programId in wanted.Where(id => current.All(s => s.CareProgramId != id)))
        {
            _db.CareProgramStaff.Add(new CareProgramStaff { CareProgramId = programId, UserId = userId });
        }
    }

    private static List<AppModule> ResolveRequestedModules(IEnumerable<AppModule> requested, AppRole role)
    {
        var modules = requested.Distinct().ToList();
        if (modules.Count == 0)
        {
            modules = role.ModuleAccess.Select(m => m.Module).Distinct().ToList();
        }

        if (role.IsSystem)
        {
            return AppModuleCatalog.All.ToList();
        }

        return modules;
    }

    private static string ValidateUserName(string? userName)
    {
        var value = userName?.Trim() ?? string.Empty;
        if (value.Length < 3)
        {
            throw new InvalidOperationException("Username must be at least 3 characters.");
        }

        return value;
    }

    private static void ValidateFullName(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName))
        {
            throw new InvalidOperationException("Full name is required.");
        }
    }

    /// <summary>
    /// Staff who manage users without being an administrator (M&amp;E) cannot make, change or remove administrators,
    /// which would let them give themselves everything.
    /// </summary>
    private async Task EnsureMayManageAsync(bool isAdministratorAccount, CancellationToken cancellationToken)
    {
        if (!isAdministratorAccount)
        {
            return;
        }

        var caller = _tenant.UserName;
        if (!await TenantUsers().AnyAsync(
                u => u.UserName == caller && u.IsActive && u.Role != null && u.Role.IsSystem, cancellationToken))
        {
            throw new InvalidOperationException("Only an administrator can create, change or remove an administrator account.");
        }
    }

    private static UserDto ToDto(AppUser user) => new()
    {
        Id = user.Id,
        UserName = user.UserName,
        FullName = user.FullName,
        RoleId = user.RoleId,
        RoleName = user.Role?.Name ?? string.Empty,
        IsActive = user.IsActive,
        Email = user.Email,
        HasOwnPassword = !user.MustChangePassword,
        CreatedDate = user.CreatedDate,
        Modules = UserModuleResolver.Resolve(user),
        HasDirectModuleAccess = user.ModuleAccess.Count > 0
    };
}

using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class AuthService : IAuthService
{
    private readonly IApplicationDbContext _db;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IJwtTokenGenerator _jwt;
    private readonly IHospitalModuleService _hospitalModules;

    public AuthService(
        IApplicationDbContext db,
        IPasswordHasher passwordHasher,
        IJwtTokenGenerator jwt,
        IHospitalModuleService hospitalModules)
    {
        _db = db;
        _passwordHasher = passwordHasher;
        _jwt = jwt;
        _hospitalModules = hospitalModules;
    }

    public async Task<LoginResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken = default)
    {
        var userName = request.UserName?.Trim() ?? string.Empty;
        var orgCode = (request.OrganizationCode ?? string.Empty).Trim().ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new InvalidOperationException("Organization code, username, and password are required.");
        }

        if (string.IsNullOrWhiteSpace(orgCode))
        {
            throw new InvalidOperationException("Organization code is required (use 'platform' for platform admin, or your org code e.g. medreach).");
        }

        AppUser? user;
        Tenant? tenant = null;

        if (string.Equals(orgCode, Tenant.PlatformOrganizationCode, StringComparison.OrdinalIgnoreCase))
        {
            user = await _db.Users
                .Include(u => u.Role)
                .ThenInclude(r => r!.ModuleAccess)
                .Include(u => u.ModuleAccess)
                .FirstOrDefaultAsync(
                    u => u.TenantId == null
                         && u.UserName.ToLower() == userName.ToLower()
                         && !u.Archived,
                    cancellationToken);
        }
        else
        {
            tenant = await _db.Tenants.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Code == orgCode, cancellationToken)
                ?? throw new InvalidOperationException("Unknown organization code.");

            if (!tenant.IsActive)
            {
                throw new InvalidOperationException("This organization is inactive. Contact the platform administrator.");
            }

            user = await _db.Users
                .Include(u => u.Role)
                .ThenInclude(r => r!.ModuleAccess)
                .Include(u => u.ModuleAccess)
                .Include(u => u.Tenant)
                .FirstOrDefaultAsync(
                    u => u.TenantId == tenant.Id
                         && u.UserName.ToLower() == userName.ToLower()
                         && !u.Archived,
                    cancellationToken);
        }

        if (user is null)
        {
            throw new InvalidOperationException("Invalid organization, username, or password.");
        }

        await CheckPasswordAsync(user, request.Password, "Invalid organization, username, or password.", cancellationToken);

        if (!user.IsActive)
        {
            throw new InvalidOperationException("This account is disabled. Contact an administrator.");
        }

        // Only here is the password itself known, so this is where old weak and starting passwords are caught.
        if (!user.MustChangePassword && PasswordRules.Problem(request.Password, user.UserName) is not null)
        {
            user.MustChangePassword = true;
            await _db.SaveChangesAsync(cancellationToken);
        }

        var profile = await ToCurrentUserAsync(user, tenant, cancellationToken);
        var token = _jwt.CreateToken(user.Id, user.UserName, user.FullName, profile.RoleName, user.TenantId);
        return new LoginResponse
        {
            Token = token,
            ExpiresAtUtc = _jwt.ReadTokenExpiryUtc(token),
            User = profile
        };
    }

    public async Task<LoginResponse> RefreshAsync(string token, CancellationToken cancellationToken = default)
    {
        if (!_jwt.TryValidateExpiredTokenForRefresh(token, out var userId, out _))
        {
            throw new InvalidOperationException("Session expired. Sign in again.");
        }

        var user = await _db.Users
            .Include(u => u.Role)
            .ThenInclude(r => r!.ModuleAccess)
            .Include(u => u.ModuleAccess)
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.Archived, cancellationToken);

        if (user is null || !user.IsActive)
        {
            throw new InvalidOperationException("This account is disabled. Contact an administrator.");
        }

        if (user.TenantId.HasValue)
        {
            var tenantActive = await _db.Tenants.AsNoTracking()
                .AnyAsync(t => t.Id == user.TenantId && t.IsActive, cancellationToken);
            if (!tenantActive)
            {
                throw new InvalidOperationException("This organization is inactive.");
            }
        }

        var profile = await ToCurrentUserAsync(user, user.Tenant, cancellationToken);
        var fresh = _jwt.CreateToken(user.Id, user.UserName, user.FullName, profile.RoleName, user.TenantId);
        return new LoginResponse
        {
            Token = fresh,
            ExpiresAtUtc = _jwt.ReadTokenExpiryUtc(fresh),
            User = profile
        };
    }

    public async Task<LoginResponse> ChangePasswordAsync(Guid userId, ChangePasswordRequest request, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users
            .Include(u => u.Role)
            .ThenInclude(r => r!.ModuleAccess)
            .Include(u => u.ModuleAccess)
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.Archived && u.IsActive, cancellationToken)
            ?? throw new InvalidOperationException("This account is disabled. Contact an administrator.");

        await CheckPasswordAsync(user, request.CurrentPassword, "The current password is not correct.", cancellationToken);
        PasswordRules.Validate(request.NewPassword, user.UserName);
        if (request.NewPassword == request.CurrentPassword)
        {
            throw new InvalidOperationException("The new password must be different from the current one.");
        }

        user.PasswordHash = _passwordHasher.Hash(request.NewPassword);
        user.MustChangePassword = false;
        AuditHelper.SetUpdated(user, user.UserName);
        await _db.SaveChangesAsync(cancellationToken);

        var profile = await ToCurrentUserAsync(user, user.Tenant, cancellationToken);
        var token = _jwt.CreateToken(user.Id, user.UserName, user.FullName, profile.RoleName, user.TenantId);
        return new LoginResponse
        {
            Token = token,
            ExpiresAtUtc = _jwt.ReadTokenExpiryUtc(token),
            User = profile
        };
    }

    /// <summary>Checks the password, counting wrong tries and locking the account for a while after too many.</summary>
    private async Task CheckPasswordAsync(AppUser user, string? password, string wrongMessage, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        if (user.LockoutEndUtc is { } until && until > now)
        {
            var minutes = Math.Max(1, (int)Math.Ceiling((until - now).TotalMinutes));
            throw new InvalidOperationException(
                $"This account is locked after too many wrong passwords. Try again in {minutes} minute{(minutes == 1 ? "" : "s")}, "
                + "or ask an administrator to set a new password.");
        }

        if (!string.IsNullOrEmpty(password) && _passwordHasher.Verify(password, user.PasswordHash))
        {
            if (user.FailedLoginCount != 0 || user.LockoutEndUtc is not null)
            {
                user.FailedLoginCount = 0;
                user.LockoutEndUtc = null;
                await _db.SaveChangesAsync(cancellationToken);
            }

            return;
        }

        user.FailedLoginCount++;
        var locked = user.FailedLoginCount >= PasswordRules.WrongTriesAllowed;
        if (locked)
        {
            user.FailedLoginCount = 0;
            user.LockoutEndUtc = now + PasswordRules.LockDuration;
        }

        await _db.SaveChangesAsync(cancellationToken);
        throw new InvalidOperationException(locked
            ? $"Too many wrong passwords. This account is locked for {PasswordRules.LockDuration.TotalMinutes:0} minutes."
            : wrongMessage);
    }

    public async Task<CurrentUserDto?> GetCurrentUserAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var user = await _db.Users
            .AsNoTracking()
            .Include(u => u.Role)
            .ThenInclude(r => r!.ModuleAccess)
            .Include(u => u.ModuleAccess)
            .Include(u => u.Tenant)
            .FirstOrDefaultAsync(u => u.Id == userId && !u.Archived && u.IsActive, cancellationToken);

        return user is null ? null : await ToCurrentUserAsync(user, user.Tenant, cancellationToken);
    }

    private async Task<CurrentUserDto> ToCurrentUserAsync(AppUser user, Tenant? tenant, CancellationToken cancellationToken)
    {
        tenant ??= user.Tenant;
        if (tenant is null && user.TenantId.HasValue)
        {
            tenant = await _db.Tenants.AsNoTracking()
                .FirstOrDefaultAsync(t => t.Id == user.TenantId, cancellationToken);
        }

        var isPlatform = user.TenantId is null
                         || string.Equals(user.Role?.Name, "Platform Administrator", StringComparison.OrdinalIgnoreCase);
        var isTenantAdmin = string.Equals(user.Role?.Name, "Tenant Administrator", StringComparison.OrdinalIgnoreCase)
                            || (user.TenantId.HasValue
                                && (user.Role?.IsSystem == true
                                    || string.Equals(user.Role?.Name, "Administrator", StringComparison.OrdinalIgnoreCase)));
        var isAdmin = isPlatform || isTenantAdmin
                      || user.Role?.IsSystem == true
                      || string.Equals(user.Role?.Name, "Administrator", StringComparison.OrdinalIgnoreCase);

        var assigned = UserModuleResolver.Resolve(user);
        if (isPlatform)
        {
            // Platform users only need Organizations (+ optional admin); do not require hospital module config.
            return new CurrentUserDto
            {
                Id = user.Id,
                TenantId = null,
                TenantName = null,
                OrganizationCode = Tenant.PlatformOrganizationCode,
                UserName = user.UserName,
                FullName = user.FullName,
                RoleId = user.RoleId,
                RoleName = user.Role?.Name ?? string.Empty,
                MustChangePassword = user.MustChangePassword,
                IsAdministrator = true,
                IsPlatformAdmin = true,
                IsTenantAdmin = false,
                Modules = assigned.Contains(AppModule.Tenants)
                    ? assigned
                    : assigned.Append(AppModule.Tenants).Distinct().ToList()
            };
        }

        var enabled = await _hospitalModules.GetEnabledModulesForAsync(user.TenantId, cancellationToken);
        var enabledSet = enabled.ToHashSet();
        // Tenants module is never enabled for tenant users
        enabledSet.Remove(AppModule.Tenants);

        return new CurrentUserDto
        {
            Id = user.Id,
            TenantId = user.TenantId,
            TenantName = tenant?.Name,
            OrganizationCode = tenant?.Code,
            UserName = user.UserName,
            FullName = user.FullName,
            RoleId = user.RoleId,
            RoleName = user.Role?.Name ?? string.Empty,
            MustChangePassword = user.MustChangePassword,
            IsAdministrator = isAdmin,
            IsPlatformAdmin = false,
            IsTenantAdmin = isTenantAdmin,
            Modules = assigned.Where(enabledSet.Contains).ToList()
        };
    }
}

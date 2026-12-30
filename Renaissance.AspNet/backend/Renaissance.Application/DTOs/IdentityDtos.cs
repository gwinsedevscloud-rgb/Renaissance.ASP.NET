using Renaissance.Domain.Enums;

namespace Renaissance.Application.DTOs;

public class LoginRequest
{
    /// <summary>Organization code (e.g. medreach). Use "platform" for platform super-admin.</summary>
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class LoginResponse
{
    public string Token { get; set; } = string.Empty;
    public DateTime ExpiresAtUtc { get; set; }
    public CurrentUserDto User { get; set; } = new();
    /// <summary>The outreach named in the username (name@CODE), to open on.</summary>
    public Guid? ProgramId { get; set; }
}

public class RefreshTokenRequest
{
    public string Token { get; set; } = string.Empty;
}

public class ChangePasswordRequest
{
    public string CurrentPassword { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class ForgotPasswordRequest
{
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
}

public class ResetPasswordRequest
{
    public string Code { get; set; } = string.Empty;
    public string NewPassword { get; set; } = string.Empty;
}

public class CurrentUserDto
{
    /// <summary>Until the password is changed, every other request is refused.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>The password was given by someone else or is easy to guess. The person is reminded to change it.</summary>
    public bool ShouldChangePassword { get; set; }
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string? TenantName { get; set; }
    public string? OrganizationCode { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Guid RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool IsAdministrator { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public bool IsTenantAdmin { get; set; }
    public List<AppModule> Modules { get; set; } = [];
}

public class UserDto
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Guid RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool IsActive { get; set; }
    public DateTime? CreatedDate { get; set; }
    public List<AppModule> Modules { get; set; } = [];
    public bool HasDirectModuleAccess { get; set; }
    /// <summary>Outreaches the user belongs to.</summary>
    public List<Guid> CareProgramIds { get; set; } = [];
    public string? Email { get; set; }
    /// <summary>False while they still have the first password that was given to them.</summary>
    public bool HasOwnPassword { get; set; }
    /// <summary>After saving: whether their sign-in details were emailed. Null when nothing was to be sent.</summary>
    public bool? EmailSent { get; set; }
    public string? EmailProblem { get; set; }
}

public class SendSignInDetailsRequest
{
    /// <summary>Also gives them a new first password. Always done while they have not chosen their own.</summary>
    public bool NewPassword { get; set; }
}

public class CreateUserRequest
{
    public string? Email { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public Guid RoleId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<AppModule> Modules { get; set; } = [];
    public List<Guid>? CareProgramIds { get; set; }
}

public class UpdateUserRequest
{
    /// <summary>Null leaves the address unchanged; empty removes it.</summary>
    public string? Email { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Password { get; set; }
    public Guid RoleId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<AppModule> Modules { get; set; } = [];
    /// <summary>Null leaves the user's outreaches unchanged.</summary>
    public List<Guid>? CareProgramIds { get; set; }
}

public class RoleDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public bool IsSystem { get; set; }
    public bool IsReadOnly { get; set; }
    public int UserCount { get; set; }
    public List<AppModule> Modules { get; set; } = [];
}

public class SaveRoleRequest
{
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }
    public List<AppModule> Modules { get; set; } = [];
}

public class ModuleDescriptorDto
{
    public AppModule Module { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

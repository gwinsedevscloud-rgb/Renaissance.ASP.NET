using Renaissance.Application.Common;

namespace Renaissance.Web.Models;

public enum AppModule
{
    Clients = 1,
    Triage = 2,
    Consultations = 3,
    Pharmacy = 4,
    Laboratory = 5,
    Dental = 6,
    Ancillary = 7,
    Optometrists = 8,
    Ophthalmologists = 9,
    ClientDashboard = 10,
    Stakeholders = 11,
    Administration = 12,
    CarePrograms = 13,
    SecondaryOutreach = 14,
    Tenants = 15,
    CancerCare = 16,
    PostEyeSurgery = 17,
    Ecg = 18
}

public class LoginRequest
{
    public string OrganizationCode { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class LoginResponse
{
    public string Token { get; set; } = string.Empty;
    public CurrentUserDto User { get; set; } = new();
    /// <summary>The outreach named in the username (name@CODE).</summary>
    public Guid? ProgramId { get; set; }
}

public class CurrentUserDto
{
    /// <summary>Nothing else can be opened until the password is changed.</summary>
    public bool MustChangePassword { get; set; }
    /// <summary>Reminded to change it, but free to go on.</summary>
    public bool ShouldChangePassword { get; set; }
    public Guid Id { get; set; }
    public Guid? TenantId { get; set; }
    public string? TenantName { get; set; }
    public string? OrganizationCode { get; set; }

    /// <summary>Company name shown after sign-in. The MedReach company is branded Renaissance; the platform itself is ECEWS.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string BrandName => OrganizationCode?.ToLowerInvariant() switch
    {
        "medreach" => "Renaissance",
        "ecews" => "ECEWS",
        _ => string.IsNullOrWhiteSpace(TenantName) ? "ECEWS" : TenantName
    };

    /// <summary>"Company · facility", or "Company · MedReach" when both have the same name.</summary>
    public string BrandLine(string? facilityName)
    {
        var facility = string.IsNullOrWhiteSpace(facilityName) || string.Equals(facilityName, BrandName, StringComparison.OrdinalIgnoreCase)
            ? "MedReach"
            : facilityName;
        return $"{BrandName} · {facility}";
    }

    public string UserName { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public Guid RoleId { get; set; }
    public string RoleName { get; set; } = string.Empty;
    public bool IsAdministrator { get; set; }
    public bool IsPlatformAdmin { get; set; }
    public bool IsTenantAdmin { get; set; }
    public List<AppModule> Modules { get; set; } = [];
}

public class TenantDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? FacilityName { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public int UserCount { get; set; }
    public string? TenantAdminUserName { get; set; }
}

public class CreateTenantRequest
{
    public string Name { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string? FacilityName { get; set; }
    public string ClientNumberPrefix { get; set; } = "ORG";
    public string AdminUserName { get; set; } = string.Empty;
    public string AdminFullName { get; set; } = string.Empty;
    public string AdminPassword { get; set; } = string.Empty;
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
    public List<Guid> CareProgramIds { get; set; } = [];
    public string? Email { get; set; }
    /// <summary>False while they still have the first password that was given to them.</summary>
    public bool HasOwnPassword { get; set; }
    /// <summary>After saving: whether their sign-in details were emailed. Null when nothing was to be sent.</summary>
    public bool? EmailSent { get; set; }
    public string? EmailProblem { get; set; }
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
    public string? Email { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string? Password { get; set; }
    public Guid RoleId { get; set; }
    public bool IsActive { get; set; } = true;
    public List<AppModule> Modules { get; set; } = [];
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

public record ModuleNavItem(AppModule Module, string Label, string Href, string Icon, string Description);

public static class ModuleNav
{
    public static IReadOnlyList<ModuleNavItem> All { get; } =
    [
        new(AppModule.Clients, "Patients", "/patients", "bi-people", "Register and manage patients"),
        new(AppModule.Triage, "Triage", "/triage", "bi-activity", "Vitals and medical history"),
        new(AppModule.Consultations, "Consultations", "/consultations", "bi-clipboard2-pulse", "Diagnosis and treatment"),
        new(AppModule.Pharmacy, "Pharmacy", "/pharmacy", "bi-capsule", "Prescribe and dispense"),
        new(AppModule.Laboratory, "Laboratory", "/laboratory", "bi-droplet-half", "Tests and results"),
        new(AppModule.Dental, "Dental", "/dental", "bi-emoji-smile", "Dental consultations"),
        new(AppModule.Ancillary, "Ancillary", "/ancillary", "bi-bandaid", "Ancillary services"),
        new(AppModule.Optometrists, "Optometrists", "/optometrists", "bi-eye", "Optometry exams"),
        new(AppModule.Ophthalmologists, "Ophthalmologists", "/ophthalmologists", "bi-eye-fill", "Ophthalmology care"),
        .. ServiceForms.All.Select(f => new ModuleNavItem(Enum.Parse<AppModule>(f.Module), f.Title, $"/service/{f.Slug}", f.Icon, f.Intro)),
        new(AppModule.ClientDashboard, "Patient Dashboard", "/patients", "bi-grid-1x2", "Per-patient clinical hub"),
        new(AppModule.Stakeholders, "Stakeholders", "/stakeholders", "bi-graph-up-arrow", "KPIs and analytics"),
        new(AppModule.CarePrograms, "Care Programs", "/admin/care-programs", "bi-megaphone", "Outreach programs and patient ID batches"),
        new(AppModule.SecondaryOutreach, "Secondary Outreach", "/secondary-outreach", "bi-droplet", "Registration-only outreach e.g. deworming"),
        new(AppModule.Administration, "Administration", "/admin/users", "bi-shield-lock", "Users, roles, settings, backups, and module access"),
        new(AppModule.Tenants, "Organizations", "/admin/tenants", "bi-buildings", "Create organizations and Tenant Admins")
    ];

    public static IReadOnlyList<ModuleNavItem> Clinical { get; } =
        All.Where(m => m.Module is AppModule.Triage or AppModule.Consultations or AppModule.Pharmacy
            or AppModule.Laboratory or AppModule.Dental or AppModule.Ancillary
            or AppModule.Optometrists or AppModule.Ophthalmologists
            or AppModule.CancerCare or AppModule.PostEyeSurgery or AppModule.Ecg).ToList();

    public static string DisplayName(AppModule module)
        => All.FirstOrDefault(m => m.Module == module)?.Label ?? module.ToString();

    public static bool IsPatientDashboard(string path)
        => path.StartsWith("patient-dashboard", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith("client-dashboard", StringComparison.OrdinalIgnoreCase);

    /// <summary>Where staff who may not open the patient dashboard go instead: the patient's details, their own station, or home.</summary>
    public static string WithoutDashboard(Func<AppModule, bool> has, Guid patientId)
    {
        if (has(AppModule.Clients))
        {
            return $"/patients/details/{patientId}";
        }

        var stations = Clinical.Where(m => has(m.Module)).ToList();
        return stations.Count == 1 ? stations[0].Href : "/";
    }

    public static AppModule? ModuleForPath(string path)
    {
        if (string.IsNullOrEmpty(path)
            || path.StartsWith("login", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("access-denied", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("not-found", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("Error", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        if (path.StartsWith("patients", StringComparison.OrdinalIgnoreCase)) return AppModule.Clients;
        if (path.StartsWith("patient-dashboard", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("client-dashboard", StringComparison.OrdinalIgnoreCase)) return AppModule.ClientDashboard;
        if (path.StartsWith("triage", StringComparison.OrdinalIgnoreCase)) return AppModule.Triage;
        if (path.StartsWith("consultations", StringComparison.OrdinalIgnoreCase)) return AppModule.Consultations;
        if (path.StartsWith("pharmacy", StringComparison.OrdinalIgnoreCase)) return AppModule.Pharmacy;
        if (path.StartsWith("laboratory", StringComparison.OrdinalIgnoreCase)) return AppModule.Laboratory;
        if (path.StartsWith("dental", StringComparison.OrdinalIgnoreCase)) return AppModule.Dental;
        if (path.StartsWith("ancillary", StringComparison.OrdinalIgnoreCase)) return AppModule.Ancillary;
        if (path.StartsWith("optometrists", StringComparison.OrdinalIgnoreCase)) return AppModule.Optometrists;
        if (path.StartsWith("ophthalmologists", StringComparison.OrdinalIgnoreCase)) return AppModule.Ophthalmologists;
        if (path.StartsWith("service/", StringComparison.OrdinalIgnoreCase))
        {
            // An address without a form is closed to everyone but administrators, who are told it was not found.
            var form = ServiceForms.FindSlug(path.Split('/', '?')[1]);
            return form is null ? AppModule.Administration : Enum.Parse<AppModule>(form.Module);
        }

        if (path.StartsWith("stakeholders", StringComparison.OrdinalIgnoreCase) || path.StartsWith("him-report", StringComparison.OrdinalIgnoreCase)) return AppModule.Stakeholders;
        if (path.StartsWith("feedback", StringComparison.OrdinalIgnoreCase)) return AppModule.Administration;
        if (path.StartsWith("admin/care-programs", StringComparison.OrdinalIgnoreCase)) return AppModule.CarePrograms;
        if (path.StartsWith("admin/tenants", StringComparison.OrdinalIgnoreCase)) return AppModule.Tenants;
        if (path.StartsWith("secondary-outreach", StringComparison.OrdinalIgnoreCase)) return AppModule.SecondaryOutreach;
        if (path.StartsWith("admin", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("users", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("roles", StringComparison.OrdinalIgnoreCase))
        {
            return AppModule.Administration;
        }

        return null;
    }

    public static string CreateHref(AppModule module, Guid patientId)
    {
        var item = Clinical.FirstOrDefault(m => m.Module == module);
        return item is null ? "/" : $"{item.Href}/create/{patientId}";
    }

    public static string QueueActionHref(AppModule module, Guid patientId)
        => module == AppModule.Pharmacy
            ? $"/pharmacy/dispense/{patientId}"
            : CreateHref(module, patientId);

    public static IReadOnlyList<ModuleNavItem> ReferralTargets { get; } = Clinical
        .Where(m => m.Module != AppModule.Triage)
        .ToList();
}

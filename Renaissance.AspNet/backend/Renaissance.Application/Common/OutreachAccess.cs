using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Common;

/// <summary>Which outreaches the signed-in user belongs to.</summary>
/// <param name="Restricted">True for front-line staff, who only see and record for their own outreaches.</param>
/// <param name="Assigned">Outreaches the user was added to. Registration needs one of these.</param>
/// <param name="Visible">Outreaches whose patients the user may see.</param>
public sealed record OutreachAccess(bool Restricted, IReadOnlyList<Guid> Assigned, IReadOnlyList<Guid> Visible)
{
    public static readonly OutreachAccess Unrestricted = new(false, [], []);

    private static readonly HashSet<AppModule> PatientModules =
    [
        AppModule.Clients, AppModule.Triage, AppModule.Consultations, AppModule.Pharmacy, AppModule.Laboratory,
        AppModule.Dental, AppModule.Ancillary, AppModule.Optometrists, AppModule.Ophthalmologists,
        AppModule.CancerCare, AppModule.PostEyeSurgery, AppModule.Ecg, AppModule.SecondaryOutreach
    ];

    /// <summary>
    /// Administrators and outreach managers work across all of their organization's outreaches.
    /// Everyone who records patient care is limited to the outreaches they were added to.
    /// </summary>
    public static bool IsRestricted(AppUser user)
    {
        if (user.TenantId is null || user.Role?.IsSystem == true)
        {
            return false;
        }

        var modules = UserModuleResolver.Resolve(user);
        return !modules.Contains(AppModule.Administration)
               && !modules.Contains(AppModule.CarePrograms)
               && modules.Any(PatientModules.Contains);
    }
}

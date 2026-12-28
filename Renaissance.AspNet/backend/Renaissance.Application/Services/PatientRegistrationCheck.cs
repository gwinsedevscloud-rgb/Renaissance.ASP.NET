using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Services;

/// <summary>MedReach's registration rules: name, sex and age are needed, and nobody is registered twice in a programme.</summary>
internal static class PatientRegistrationCheck
{
    public static bool AppliesTo(Guid? tenantId) => tenantId == Tenant.DefaultTenantId;

    public static void RequireDetails(string? name, string? sex, int age, string? ageUnit)
    {
        var problem = !PatientRules.IsRealName(name) ? "Enter the patient's name."
            : string.IsNullOrWhiteSpace(sex) ? "Choose the patient's sex."
            : PatientRules.AgeProblem(age, ageUnit);
        if (problem is not null)
        {
            throw new InvalidOperationException(problem);
        }
    }

    /// <param name="notSameAs">Patients the staff member already looked at and said are different people.</param>
    public static async Task ThrowIfRegisteredAsync(
        IApplicationDbContext db, Patient patient, IReadOnlyCollection<Guid> notSameAs, CancellationToken cancellationToken)
    {
        if (!PatientRules.IsRealName(patient.FullName))
        {
            return;
        }

        var registered = await db.Patients.AsNoTracking()
            .Where(p => !p.Archived
                && p.TenantId == patient.TenantId
                && p.CareProgramId == patient.CareProgramId
                && p.Sex == patient.Sex)
            .Select(p => new PatientMatchDto
            {
                Id = p.Id,
                ClientNumber = p.ClientNumber,
                FullName = p.FullName,
                Age = p.Age,
                AgeUnit = p.AgeUnit,
                Sex = p.Sex,
                PhoneNumber = p.PhoneNumber,
                RegisteredAt = p.CreatedDate
            })
            .ToListAsync(cancellationToken);

        var matches = registered
            .Where(p => !notSameAs.Contains(p.Id)
                && PatientRules.LooksLikeSamePerson(
                    patient.FullName, patient.Sex, patient.Age, patient.AgeUnit, patient.PhoneNumber,
                    p.FullName, p.Sex, p.Age, p.AgeUnit, p.PhoneNumber))
            .OrderByDescending(p => p.RegisteredAt)
            .ToList();
        if (matches.Count > 0)
        {
            throw new PossibleDuplicateException(matches);
        }
    }
}

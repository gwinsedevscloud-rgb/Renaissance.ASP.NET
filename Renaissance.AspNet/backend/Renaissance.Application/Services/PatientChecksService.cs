using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Helpers;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IPatientChecksService
{
    /// <summary>Null when the patient is not found, or the company does not work this way.</summary>
    Task<PatientChecksDto?> GetAsync(Guid patientId, CancellationToken cancellationToken = default);
}

/// <summary>MedReach: a patient's vitals and laboratory results, to guide consultation and pharmacy.</summary>
public class PatientChecksService(IApplicationDbContext db, ITenantContext tenant) : IPatientChecksService
{
    private const int MaxVitals = 4, MaxTests = 60;

    public async Task<PatientChecksDto?> GetAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        var tenantId = tenant.RequireTenantId();
        if (tenantId != Tenant.DefaultTenantId)
        {
            return null;
        }

        var patient = await db.Patients.AsNoTracking()
            .Where(p => p.Id == patientId && !p.Archived && p.TenantId == tenantId)
            .Select(p => new { p.Age, p.AgeUnit })
            .FirstOrDefaultAsync(cancellationToken);
        if (patient is null)
        {
            return null;
        }

        var tests = await db.Laboratories.AsNoTracking()
            .Where(l => l.PatientId == patientId && !l.Archived && l.TestName != null && l.TestName != "")
            .OrderByDescending(l => l.CreatedDate)
            .Take(MaxTests)
            .ToListAsync(cancellationToken);
        var waiting = await db.Referrals.AsNoTracking()
            .Where(r => r.PatientId == patientId && !r.Archived
                && (r.TargetModule == AppModule.Triage || r.TargetModule == AppModule.Laboratory)
                && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress))
            .Select(r => r.TargetModule)
            .ToListAsync(cancellationToken);

        return new PatientChecksDto
        {
            AgeYears = ClinicalRanges.AgeInYears(patient.Age, patient.AgeUnit),
            Vitals = await db.Triages.AsNoTracking()
                .Where(t => t.PatientId == patientId && !t.Archived)
                .OrderByDescending(t => t.CreatedDate)
                .Take(MaxVitals)
                .ToListAsync(cancellationToken),
            Tests = tests,
            PositiveTestIds = tests.Where(t => LaboratorySurveillanceHelper.IsPositiveResult(t.TestName, t.Result)).Select(t => t.Id).ToList(),
            WaitingForTriage = waiting.Contains(AppModule.Triage),
            WaitingForLaboratory = waiting.Contains(AppModule.Laboratory)
        };
    }
}

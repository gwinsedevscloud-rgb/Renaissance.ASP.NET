using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Helpers;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class TriageService : ITriageService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IOutreachModeService _outreach;

    public TriageService(IApplicationDbContext db, IReferralService referrals, IOutreachModeService outreach)
    {
        _db = db;
        _referrals = referrals;
        _outreach = outreach;
    }

    public async Task<List<Triage>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Triages.AsNoTracking()
            .Where(t => !t.Archived)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<List<PositiveTestDto>> GetPositiveTestsAsync(int recent, CancellationToken cancellationToken = default)
    {
        var patients = (await _db.Triages.AsNoTracking()
            .Where(t => !t.Archived)
            .OrderByDescending(t => t.CreatedDate)
            .Take(Math.Clamp(recent, 1, 200))
            .Select(t => t.PatientId)
            .ToListAsync(cancellationToken)).Distinct().ToList();

        var tests = await _db.Laboratories.AsNoTracking()
            .Where(l => patients.Contains(l.PatientId) && !l.Archived && l.TestName != null && l.Result != null && l.Result != "")
            .Select(l => new PositiveTestDto { PatientId = l.PatientId, TestName = l.TestName!, Result = l.Result!, Date = l.CreatedDate })
            .ToListAsync(cancellationToken);

        var screenings = await _db.ServiceRecords.AsNoTracking()
            .Where(r => patients.Contains(r.PatientId) && !r.Archived && r.Module == AppModule.CancerCare)
            .Select(r => new { r.PatientId, r.Answers, r.CreatedDate })
            .ToListAsync(cancellationToken);
        tests.AddRange(screenings
            .Select(r => new PositiveTestDto
            {
                PatientId = r.PatientId, TestName = "Cervical screening", Result = r.Answers.GetValueOrDefault("acetic") ?? "", Date = r.CreatedDate
            })
            .Where(r => r.Result is not ("" or "Not done")));

        // A repeated test replaces the earlier one, so someone who has since tested negative is not shown.
        return tests
            .GroupBy(t => (t.PatientId, Name: t.TestName.Trim().ToLowerInvariant()))
            .Select(g => g.OrderByDescending(t => t.Date).First())
            .Where(t => LaboratorySurveillanceHelper.IsPositiveResult(t.TestName, t.Result))
            .OrderByDescending(t => t.Date)
            .ToList();
    }

    public async Task<Triage?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _db.Triages.AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id && !t.Archived, cancellationToken);
    }

    public async Task<List<Triage>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.Triages.AsNoTracking()
            .Where(t => t.PatientId == patientId && !t.Archived)
            .OrderByDescending(t => t.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Triage> CreateAsync(Triage triage, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == triage.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        if (triage.Id == Guid.Empty)
        {
            triage.Id = Guid.NewGuid();
        }

        if (await SkipsBloodPressureAsync(triage.PatientId, cancellationToken))
        {
            triage.SystolicBp = triage.DiastolicBp = null;
        }

        AuditHelper.SetCreated(triage);
        _db.Triages.Add(triage);
        await _db.SaveChangesAsync(cancellationToken);

        await _referrals.CompleteActiveForPatientModuleAsync(
            triage.PatientId, AppModule.Triage, triage.CreatedBy ?? "system", cancellationToken);
        await EnsureConsultationReferralAsync(triage, cancellationToken);
        return triage;
    }

    /// <summary>MedReach: no blood pressure for children under 5, also when an older tablet still sends one.</summary>
    private async Task<bool> SkipsBloodPressureAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var patient = await _db.Patients.AsNoTracking()
            .Where(p => p.Id == patientId)
            .Select(p => new { p.TenantId, p.Age, p.AgeUnit })
            .FirstOrDefaultAsync(cancellationToken);
        return patient?.TenantId == Tenant.DefaultTenantId
            && !ClinicalRanges.TakesBloodPressure(ClinicalRanges.AgeInYears(patient.Age, patient.AgeUnit));
    }

    private async Task EnsureConsultationReferralAsync(Triage triage, CancellationToken cancellationToken)
    {
        var actor = triage.CreatedBy ?? "system";
        var targetModule = await _outreach.GetNextModuleAfterAsync(AppModule.Triage, triage.PatientId, cancellationToken)
            ?? AppModule.Consultations;
        if (!ProgrammeFlow.Has(await ProgrammeFlow.ForPatientAsync(_db, triage.PatientId, cancellationToken), targetModule))
        {
            return;
        }

        var hasActive = await _db.Referrals.AnyAsync(
            r => !r.Archived
                 && r.PatientId == triage.PatientId
                 && r.TargetModule == targetModule
                 && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress),
            cancellationToken);

        if (hasActive)
        {
            return;
        }

        await _referrals.CreateAsync(new CreateReferralsRequest
        {
            PatientId = triage.PatientId,
            SourceModule = AppModule.Triage,
            SourceRecordId = triage.Id,
            TargetModules = [targetModule],
            Notes = targetModule == AppModule.Laboratory
                ? "Auto-referred to laboratory after triage (outreach)"
                : "Auto-referred after triage",
            Priority = ReferralPriority.Routine
        }, actor, cancellationToken);
    }

    public async Task<Triage?> UpdateAsync(Guid id, Triage incoming, CancellationToken cancellationToken = default)
    {
        var triage = await _db.Triages.FirstOrDefaultAsync(t => t.Id == id && !t.Archived, cancellationToken);
        if (triage is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(triage, incoming.UpdatedDate);

        triage.PatientId = incoming.PatientId;
        triage.Diabetes = incoming.Diabetes;
        triage.Asthma = incoming.Asthma;
        triage.SickleCell = incoming.SickleCell;
        triage.Smoking = incoming.Smoking;
        triage.Weight = incoming.Weight;
        triage.Height = incoming.Height;
        triage.Temperature = incoming.Temperature;
        // A reading saved before this rule stays as it was.
        if (!await SkipsBloodPressureAsync(triage.PatientId, cancellationToken))
        {
            triage.SystolicBp = incoming.SystolicBp;
            triage.DiastolicBp = incoming.DiastolicBp;
        }

        triage.PulseRate = incoming.PulseRate;
        triage.RespiratoryRate = incoming.RespiratoryRate;
        AuditHelper.SetUpdated(triage);

        await _db.SaveChangesAsync(cancellationToken);
        return triage;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var triage = await _db.Triages.FirstOrDefaultAsync(t => t.Id == id && !t.Archived, cancellationToken);
        if (triage is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(triage);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class LaboratoryService : ILaboratoryService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IOutreachModeService _outreach;

    public LaboratoryService(IApplicationDbContext db, IReferralService referrals, IOutreachModeService outreach)
    {
        _db = db;
        _referrals = referrals;
        _outreach = outreach;
    }

    public async Task<List<Laboratory>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Laboratories.AsNoTracking()
            .Where(l => !l.Archived)
            .OrderByDescending(l => l.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Laboratory?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _db.Laboratories.AsNoTracking()
            .FirstOrDefaultAsync(l => l.Id == id && !l.Archived, cancellationToken);
    }

    public async Task<List<Laboratory>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.Laboratories.AsNoTracking()
            .Where(l => l.PatientId == patientId && !l.Archived)
            .OrderByDescending(l => l.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Laboratory> CreateAsync(Laboratory laboratory, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == laboratory.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        await RequireOfferedAsync(laboratory, cancellationToken);

        if (laboratory.Id == Guid.Empty)
        {
            laboratory.Id = Guid.NewGuid();
        }

        AuditHelper.SetCreated(laboratory);
        _db.Laboratories.Add(laboratory);
        await _db.SaveChangesAsync(cancellationToken);
        await _referrals.CompleteActiveForPatientModuleAsync(
            laboratory.PatientId, AppModule.Laboratory, laboratory.CreatedBy ?? "system", cancellationToken);
        await EnsureOutreachNextReferralAsync(laboratory, cancellationToken);
        return laboratory;
    }

    /// <summary>An outreach made with the guided setup offers only the tests entered for it. Work already done offline is kept.</summary>
    private async Task RequireOfferedAsync(Laboratory laboratory, CancellationToken cancellationToken)
    {
        if (_db.AllowStockShortfall)
        {
            return;
        }

        var programId = await _db.Patients.Where(p => p.Id == laboratory.PatientId).Select(p => p.CareProgramId).FirstOrDefaultAsync(cancellationToken);
        if (!await _db.CarePrograms.AnyAsync(p => p.Id == programId && p.SetupStep > 0, cancellationToken))
        {
            return;
        }

        var name = laboratory.TestName?.Trim() ?? string.Empty;
        if (!await _db.OutreachStockItems.AnyAsync(i => i.CareProgramId == programId && !i.Archived
                && i.Category == StockCategory.LabItem && i.Name == name, cancellationToken))
        {
            throw new InvalidOperationException($"{name} is not one of this outreach's lab tests. An administrator can add it under Outreach stock.");
        }
    }

    private async Task EnsureOutreachNextReferralAsync(Laboratory laboratory, CancellationToken cancellationToken)
    {
        var nextModule = await _outreach.GetNextModuleAfterAsync(AppModule.Laboratory, laboratory.PatientId, cancellationToken);
        if (nextModule is null)
        {
            return;
        }

        var actor = laboratory.CreatedBy ?? "system";
        var hasActive = await _db.Referrals.AnyAsync(
            r => !r.Archived
                 && r.PatientId == laboratory.PatientId
                 && r.TargetModule == nextModule
                 && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress),
            cancellationToken);

        if (hasActive)
        {
            return;
        }

        await _referrals.CreateAsync(new CreateReferralsRequest
        {
            PatientId = laboratory.PatientId,
            SourceModule = AppModule.Laboratory,
            SourceRecordId = laboratory.Id,
            TargetModules = [nextModule.Value],
            Notes = "Auto-referred after laboratory (outreach)",
            Priority = ReferralPriority.Routine
        }, actor, cancellationToken);
    }

    public async Task<Laboratory?> UpdateAsync(Guid id, Laboratory incoming, CancellationToken cancellationToken = default)
    {
        var laboratory = await _db.Laboratories.FirstOrDefaultAsync(l => l.Id == id && !l.Archived, cancellationToken);
        if (laboratory is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(laboratory, incoming.UpdatedDate);

        laboratory.PatientId = incoming.PatientId;
        laboratory.TestName = incoming.TestName;
        laboratory.Result = incoming.Result;
        laboratory.Note = incoming.Note;
        AuditHelper.SetUpdated(laboratory);

        await _db.SaveChangesAsync(cancellationToken);
        return laboratory;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var laboratory = await _db.Laboratories.FirstOrDefaultAsync(l => l.Id == id && !l.Archived, cancellationToken);
        if (laboratory is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(laboratory);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

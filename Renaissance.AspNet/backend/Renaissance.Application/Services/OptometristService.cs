using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;

using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class OptometristService : IOptometristService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IDrugListService _drugs;

    public OptometristService(IApplicationDbContext db, IReferralService referrals, IDrugListService drugs)
    {
        _db = db;
        _referrals = referrals;
        _drugs = drugs;
    }

    public async Task<List<Optometrist>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Optometrists.AsNoTracking()
            .Where(o => !o.Archived)
            .OrderByDescending(o => o.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Optometrist?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _db.Optometrists.AsNoTracking()
            .FirstOrDefaultAsync(o => o.Id == id && !o.Archived, cancellationToken);
    }

    public async Task<List<Optometrist>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.Optometrists.AsNoTracking()
            .Where(o => o.PatientId == patientId && !o.Archived)
            .OrderByDescending(o => o.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Optometrist> CreateAsync(Optometrist optometrist, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == optometrist.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        if (optometrist.Id == Guid.Empty)
        {
            optometrist.Id = Guid.NewGuid();
        }

        await _drugs.RequireListedAsync(optometrist.PatientId, optometrist.Medications ?? [], cancellationToken);
        CheckEyeFindings(optometrist);
        AuditHelper.SetCreated(optometrist);
        _db.Optometrists.Add(optometrist);
        await _db.SaveChangesAsync(cancellationToken);
        await _referrals.CompleteActiveForPatientModuleAsync(
            optometrist.PatientId, AppModule.Optometrists, optometrist.CreatedBy ?? "system", cancellationToken);
        return optometrist;
    }

    public async Task<Optometrist?> UpdateAsync(Guid id, Optometrist incoming, CancellationToken cancellationToken = default)
    {
        var optometrist = await _db.Optometrists.FirstOrDefaultAsync(o => o.Id == id && !o.Archived, cancellationToken);
        if (optometrist is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(optometrist, incoming.UpdatedDate);

        // Medicines already on the record stay, even if they have left the list since.
        await _drugs.RequireListedAsync(incoming.PatientId,
            (incoming.Medications ?? []).Except(optometrist.Medications, StringComparer.OrdinalIgnoreCase), cancellationToken);
        CheckEyeFindings(incoming);
        optometrist.PatientId = incoming.PatientId;
        optometrist.VisualAcuityRight = incoming.VisualAcuityRight;
        optometrist.VisualAcuityLeft = incoming.VisualAcuityLeft;
        optometrist.Diagnoses = incoming.Diagnoses ?? [];
        optometrist.Treatments = incoming.Treatments ?? [];
        optometrist.Services = incoming.Services ?? [];
        optometrist.Medications = incoming.Medications ?? [];
        optometrist.GlassesDispensed = incoming.GlassesDispensed;
        optometrist.Referred = incoming.Referred;
        optometrist.TonometryRight = incoming.TonometryRight;
        optometrist.TonometryLeft = incoming.TonometryLeft;
        optometrist.RecommendedSurgery = incoming.RecommendedSurgery;
        optometrist.SurgeryAccepted = incoming.SurgeryAccepted;
        optometrist.SurgeryRefusalReason = incoming.SurgeryRefusalReason;
        AuditHelper.SetUpdated(optometrist);

        await _db.SaveChangesAsync(cancellationToken);
        return optometrist;
    }

    private static void CheckEyeFindings(Optometrist eye)
    {
        if (eye.TonometryRight is < 0 or > 90 || eye.TonometryLeft is < 0 or > 90)
        {
            throw new InvalidOperationException("Eye pressure must be between 0 and 90 mmHg.");
        }

        // Answers to follow-up questions that no longer apply are dropped.
        eye.RecommendedSurgery = string.IsNullOrWhiteSpace(eye.RecommendedSurgery) ? null : eye.RecommendedSurgery.Trim();
        eye.SurgeryAccepted = eye.RecommendedSurgery is null ? null : eye.SurgeryAccepted;
        eye.SurgeryRefusalReason = eye.SurgeryAccepted == false && !string.IsNullOrWhiteSpace(eye.SurgeryRefusalReason)
            ? eye.SurgeryRefusalReason.Trim()
            : null;
        if (eye.RecommendedSurgery?.Length > 200 || eye.SurgeryRefusalReason?.Length > 200)
        {
            throw new InvalidOperationException("The surgery details are too long.");
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var optometrist = await _db.Optometrists.FirstOrDefaultAsync(o => o.Id == id && !o.Archived, cancellationToken);
        if (optometrist is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(optometrist);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

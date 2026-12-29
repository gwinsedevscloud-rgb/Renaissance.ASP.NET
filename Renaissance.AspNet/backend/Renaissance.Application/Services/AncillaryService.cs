using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;

using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class AncillaryService : IAncillaryService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IDrugListService _drugs;

    public AncillaryService(IApplicationDbContext db, IReferralService referrals, IDrugListService drugs)
    {
        _drugs = drugs;
        _db = db;
        _referrals = referrals;
    }

    public async Task<List<Ancillary>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Ancillaries.AsNoTracking()
            .Where(a => !a.Archived)
            .OrderByDescending(a => a.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Ancillary?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _db.Ancillaries.AsNoTracking()
            .FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
    }

    public async Task<List<Ancillary>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.Ancillaries.AsNoTracking()
            .Where(a => a.PatientId == patientId && !a.Archived)
            .OrderByDescending(a => a.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Ancillary> CreateAsync(Ancillary ancillary, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == ancillary.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        if (ancillary.Id == Guid.Empty)
        {
            ancillary.Id = Guid.NewGuid();
        }

        CheckCondoms(ancillary);
        await CheckHimAsync(ancillary, 0, false, cancellationToken);
        ancillary.Services ??= new List<string>();
        AuditHelper.SetCreated(ancillary);
        _db.Ancillaries.Add(ancillary);
        var orderClosed = await SettleNetOrderAsync(ancillary, ancillary.NetDispensed == true, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        if (orderClosed)
        {
            await CompletePharmacyReferralAsync(ancillary, cancellationToken);
        }

        await _referrals.CompleteActiveForPatientModuleAsync(
            ancillary.PatientId, AppModule.Ancillary, ancillary.CreatedBy ?? "system", cancellationToken);
        return ancillary;
    }

    public async Task<Ancillary?> UpdateAsync(Guid id, Ancillary incoming, CancellationToken cancellationToken = default)
    {
        var ancillary = await _db.Ancillaries.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (ancillary is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(ancillary, incoming.UpdatedDate);

        var (condomsBefore, netBefore) = (ancillary.CondomsDispensed ?? 0, ancillary.NetDispensed == true);
        ancillary.PatientId = incoming.PatientId;
        ancillary.Services = incoming.Services ?? new List<string>();
        ancillary.PregnancyStatus = incoming.PregnancyStatus;
        ancillary.CondomsDispensed = incoming.CondomsDispensed;
        ancillary.DewormingGiven = incoming.DewormingGiven;
        ancillary.NetDispensed = incoming.NetDispensed;
        CheckCondoms(ancillary);
        await CheckHimAsync(ancillary, condomsBefore, netBefore, cancellationToken);
        AuditHelper.SetUpdated(ancillary);
        var orderClosed = await SettleNetOrderAsync(ancillary, ancillary.NetDispensed == true, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        if (orderClosed)
        {
            await CompletePharmacyReferralAsync(ancillary, cancellationToken);
        }

        return ancillary;
    }

    /// <summary>
    /// A net given here fulfils the net ordered in the consultation, so the pharmacy stops waiting for it.
    /// When the answer is corrected to "No", the order waits at the pharmacy again. Returns true when an order was closed.
    /// </summary>
    private async Task<bool> SettleNetOrderAsync(Ancillary ancillary, bool given, CancellationToken cancellationToken)
    {
        var settled = await _db.PharmacyPrescriptions
            .Where(p => p.AncillaryId == ancillary.Id && !p.Archived)
            .ToListAsync(cancellationToken);
        if (given && settled.Any(p => p.PatientId == ancillary.PatientId))
        {
            return false;
        }

        foreach (var order in settled)
        {
            order.AncillaryId = null;
            order.Status = DispensationStatus.PENDING;
            order.Dispensed = false;
            order.QuantityDispensed = null;
            order.DispensationNote = null;
            AuditHelper.SetUpdated(order);
            await MarkConsultationAsync(order, false, cancellationToken);
        }

        if (!given)
        {
            return false;
        }

        var waiting = await _db.PharmacyPrescriptions
            .Where(p => p.PatientId == ancillary.PatientId && !p.Archived
                        && p.DrugCategory == Medicines.Net && p.Status == DispensationStatus.PENDING)
            .OrderByDescending(p => p.CreatedDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (waiting is null)
        {
            return false;
        }

        waiting.AncillaryId = ancillary.Id;
        waiting.Status = DispensationStatus.DISPENSED;
        waiting.Dispensed = true;
        waiting.QuantityDispensed = 1;
        waiting.DispensationNote = Medicines.GivenAtAncillary;
        AuditHelper.SetUpdated(waiting);
        await MarkConsultationAsync(waiting, true, cancellationToken);
        return true;
    }

    private async Task MarkConsultationAsync(PharmacyPrescription order, bool given, CancellationToken cancellationToken)
    {
        // Orders made before prescriptions were linked to a consultation belong to the latest one that asked for a net.
        var consultation = await _db.Consultations
            .Where(c => c.PatientId == order.PatientId && !c.Archived && c.ItnOrder == true
                        && (order.ConsultationId == null || c.Id == order.ConsultationId))
            .OrderByDescending(c => c.CreatedDate)
            .FirstOrDefaultAsync(cancellationToken);
        if (consultation is not null && (consultation.ItnDispense == true) != given)
        {
            consultation.ItnDispense = given;
            AuditHelper.SetUpdated(consultation);
        }
    }

    private async Task CompletePharmacyReferralAsync(Ancillary ancillary, CancellationToken cancellationToken)
    {
        var stillWaiting = await _db.PharmacyPrescriptions.AnyAsync(
            p => p.PatientId == ancillary.PatientId && !p.Archived && p.Status == DispensationStatus.PENDING, cancellationToken);
        if (!stillWaiting)
        {
            await _referrals.CompleteActiveForPatientModuleAsync(
                ancillary.PatientId, AppModule.Pharmacy, ancillary.UpdatedBy ?? "system", cancellationToken);
        }
    }

    /// <summary>
    /// In Health-in-Motion condoms and nets are prescribed in Consultation and given at the Pharmacy. Older records
    /// stay as they are and can be corrected downwards; what a tablet already gave out is still recorded.
    /// </summary>
    private async Task CheckHimAsync(Ancillary ancillary, int condomsBefore, bool netBefore, CancellationToken cancellationToken)
    {
        var more = (ancillary.CondomsDispensed ?? 0) > condomsBefore || (ancillary.NetDispensed == true && !netBefore);
        if (more && !_db.AllowStockShortfall && await _drugs.IsHimPatientAsync(ancillary.PatientId, cancellationToken))
        {
            throw new InvalidOperationException(
                "In Health-in-Motion, condoms and nets are prescribed in Consultation and given at the Pharmacy, not here.");
        }
    }

    private static void CheckCondoms(Ancillary ancillary)
    {
        if (ancillary.CondomsDispensed is < 0 or > 500)
        {
            throw new InvalidOperationException("Condoms given must be between 0 and 500.");
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var ancillary = await _db.Ancillaries.FirstOrDefaultAsync(a => a.Id == id, cancellationToken);
        if (ancillary is null)
        {
            return false;
        }

        await SettleNetOrderAsync(ancillary, false, cancellationToken);
        _db.Ancillaries.Remove(ancillary);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

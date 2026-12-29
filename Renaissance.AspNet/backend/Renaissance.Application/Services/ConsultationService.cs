using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class ConsultationService : IConsultationService
{
    public const string ItnDrugCategory = Medicines.Net;
    private const string ItnDrugName = Medicines.NetName;
    private const string HimNetRule = "In Health-in-Motion, prescribe the net under Medicines prescribed, with how many. The pharmacy gives it.";

    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IOutreachModeService _outreach;
    private readonly IDrugListService _drugs;

    public ConsultationService(IApplicationDbContext db, IReferralService referrals, IOutreachModeService outreach, IDrugListService drugs)
    {
        _db = db;
        _referrals = referrals;
        _outreach = outreach;
        _drugs = drugs;
    }

    public async Task<List<Consultation>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.Consultations.AsNoTracking()
            .Where(c => !c.Archived)
            .OrderByDescending(c => c.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Consultation?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var consultation = await _db.Consultations.AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == id && !c.Archived, cancellationToken);
        if (consultation is not null && _drugs.Applies)
        {
            var him = await _drugs.IsHimPatientAsync(consultation.PatientId, cancellationToken);
            consultation.Prescriptions = await _db.PharmacyPrescriptions.AsNoTracking()
                .Where(p => p.ConsultationId == id && !p.Archived && (him || p.DrugCategory != ItnDrugCategory))
                .OrderBy(p => p.CreatedDate).ThenBy(p => p.DrugName)
                .ToListAsync(cancellationToken);
        }

        return consultation;
    }

    public async Task<List<Consultation>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.Consultations.AsNoTracking()
            .Where(c => c.PatientId == patientId && !c.Archived)
            .OrderByDescending(c => c.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<Consultation> CreateAsync(Consultation consultation, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == consultation.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        if (consultation.Id == Guid.Empty)
        {
            consultation.Id = Guid.NewGuid();
        }

        var him = await _drugs.IsHimPatientAsync(consultation.PatientId, cancellationToken);
        if (him && (consultation.ItnOrder == true || consultation.ItnDispense == true))
        {
            throw new InvalidOperationException(HimNetRule);
        }

        if (consultation.ItnDispense == true)
        {
            await EnsureNetInStockAsync(consultation.PatientId, cancellationToken);
        }

        NormalizeLists(consultation);
        AuditHelper.SetCreated(consultation);
        _db.Consultations.Add(consultation);
        var prescribed = await ApplyPrescriptionsAsync(consultation, consultation.Prescriptions, him, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);

        await _referrals.CompleteActiveForPatientModuleAsync(
            consultation.PatientId, AppModule.Consultations, consultation.CreatedBy ?? "system", cancellationToken);

        if (prescribed)
        {
            await EnsurePharmacyReferralAsync(consultation, consultation.CreatedBy ?? "system", "Medicines prescribed in consultation", cancellationToken);
        }

        // Nothing to collect at the pharmacy when the only order was a net Ancillary already gave.
        var nothingToCollect = !prescribed && consultation is { ItnOrder: true, ItnDispense: not true }
            && await NetGivenAtAncillaryAsync(consultation.PatientId, cancellationToken) is not null;
        if (!nothingToCollect)
        {
            await EnsureOutreachPharmacyReferralAsync(consultation, cancellationToken);
        }

        if (!him)
        {
            await SyncItnWorkflowAsync(consultation, wasItnOrder: false, wasItnDispense: false, cancellationToken);
        }

        return consultation;
    }

    /// <summary>
    /// Saves the medicines a clinician prescribed. Medicines the pharmacy already handled are never changed;
    /// ones taken off the consultation before that are withdrawn. Returns true when something waits for the pharmacy.
    /// In Health-in-Motion nets are prescribed here like everything else, and the ITN marks follow from them.
    /// </summary>
    private async Task<bool> ApplyPrescriptionsAsync(
        Consultation consultation, List<PharmacyPrescription>? incoming, bool him, CancellationToken cancellationToken)
    {
        if (incoming is null || !_drugs.Applies)
        {
            return false;
        }

        var wanted = incoming.Where(p => !string.IsNullOrWhiteSpace(p.DrugName)).ToList();
        var ids = wanted.Select(p => p.Id).ToList();
        var saved = await _db.PharmacyPrescriptions
            .Where(p => p.PatientId == consultation.PatientId && (p.ConsultationId == consultation.Id || ids.Contains(p.Id)))
            .ToListAsync(cancellationToken);

        await _drugs.RequireListedAsync(
            consultation.PatientId,
            wanted.Where(p => saved.All(s => s.Id != p.Id || !Medicines.Same(s.DrugName, p.DrugName))).Select(p => p.DrugName),
            cancellationToken, inConsultation: true);

        var waiting = false;
        consultation.Prescriptions = [];
        foreach (var item in wanted)
        {
            if (item.QuantityPrescribed is < 1 or > 1000)
            {
                throw new InvalidOperationException($"{item.DrugName}: enter a quantity from 1 to 1000.");
            }

            var prescription = saved.FirstOrDefault(s => s.Id == item.Id);
            if (prescription is null)
            {
                prescription = new PharmacyPrescription
                {
                    Id = item.Id == Guid.Empty ? Guid.NewGuid() : item.Id,
                    PatientId = consultation.PatientId,
                    CreatedBy = consultation.CreatedBy
                };
                AuditHelper.SetCreated(prescription);
                _db.PharmacyPrescriptions.Add(prescription);
            }
            else if (prescription.Archived || prescription.Status != DispensationStatus.PENDING)
            {
                // Given on a tablet that reached the server before this consultation did, or handled since.
                prescription.ConsultationId = consultation.Id;
                prescription.QuantityPrescribed ??= item.QuantityPrescribed;
                consultation.Prescriptions.Add(prescription);
                continue;
            }

            prescription.ConsultationId = consultation.Id;
            prescription.DrugCategory = (him ? Medicines.SupplyGroup(item.DrugCategory, item.DrugName) : null) ?? item.DrugCategory;
            prescription.DrugName = item.DrugName!.Trim();
            prescription.Dosage = item.Dosage;
            prescription.Frequency = item.Frequency;
            prescription.Duration = item.Duration;
            prescription.QuantityPrescribed = item.QuantityPrescribed ?? 1;
            consultation.Prescriptions.Add(prescription);
            waiting = true;
        }

        var withdrawn = saved.Where(s => !s.Archived && s.Status == DispensationStatus.PENDING
            && (him || s.DrugCategory != ItnDrugCategory) && !ids.Contains(s.Id)).ToList();
        withdrawn.ForEach(p => AuditHelper.SoftDelete(p));

        if (him)
        {
            var nets = consultation.Prescriptions.Where(p => p.DrugCategory == ItnDrugCategory).ToList();
            if (nets.Count > 0 || withdrawn.Any(p => p.DrugCategory == ItnDrugCategory))
            {
                consultation.ItnOrder = nets.Count > 0;
                consultation.ItnDispense = nets.Any(p => !p.Archived && p.Status == DispensationStatus.DISPENSED);
            }
        }

        return waiting;
    }

    private async Task EnsureOutreachPharmacyReferralAsync(Consultation consultation, CancellationToken cancellationToken)
    {
        var nextModule = await _outreach.GetNextModuleAfterAsync(AppModule.Consultations, consultation.PatientId, cancellationToken);
        if (nextModule != AppModule.Pharmacy)
        {
            return;
        }

        var actor = consultation.CreatedBy ?? "system";
        var hasActive = await _db.Referrals.AnyAsync(
            r => !r.Archived
                 && r.PatientId == consultation.PatientId
                 && r.TargetModule == AppModule.Pharmacy
                 && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress),
            cancellationToken);

        if (hasActive)
        {
            return;
        }

        await _referrals.CreateAsync(new CreateReferralsRequest
        {
            PatientId = consultation.PatientId,
            SourceModule = AppModule.Consultations,
            SourceRecordId = consultation.Id,
            TargetModules = [AppModule.Pharmacy],
            Notes = "Auto-referred to pharmacy after consultation (outreach)",
            Priority = ReferralPriority.Routine
        }, actor, cancellationToken);
    }

    public async Task<Consultation?> UpdateAsync(Guid id, Consultation incoming, CancellationToken cancellationToken = default)
    {
        var consultation = await _db.Consultations.FirstOrDefaultAsync(c => c.Id == id && !c.Archived, cancellationToken);
        if (consultation is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(consultation, incoming.UpdatedDate);

        var wasItnOrder = consultation.ItnOrder == true;
        var wasItnDispense = consultation.ItnDispense == true;
        var him = await _drugs.IsHimPatientAsync(incoming.PatientId, cancellationToken);
        if (him && ((incoming.ItnOrder == true && !wasItnOrder) || (incoming.ItnDispense == true && !wasItnDispense)))
        {
            throw new InvalidOperationException(HimNetRule);
        }

        if (incoming.ItnDispense == true && !wasItnDispense)
        {
            await EnsureNetInStockAsync(incoming.PatientId, cancellationToken);
        }

        consultation.PatientId = incoming.PatientId;
        consultation.Diagnoses = incoming.Diagnoses ?? new List<string>();
        consultation.Treatments = incoming.Treatments ?? new List<string>();
        consultation.ServicesReferred = incoming.ServicesReferred ?? new List<string>();
        consultation.OthersDiagnosis = incoming.OthersDiagnosis ?? new List<string>();
        consultation.OthersTreatment = incoming.OthersTreatment ?? new List<string>();
        consultation.Referred = incoming.Referred;
        if (!him)
        {
            consultation.ItnOrder = incoming.ItnOrder;
            consultation.ItnDispense = incoming.ItnDispense;
        }

        AuditHelper.SetUpdated(consultation);
        var prescribed = await ApplyPrescriptionsAsync(consultation, incoming.Prescriptions, him, cancellationToken);

        await _db.SaveChangesAsync(cancellationToken);
        if (prescribed)
        {
            await EnsurePharmacyReferralAsync(consultation, consultation.UpdatedBy ?? "system", "Medicines prescribed in consultation", cancellationToken);
        }

        if (!him)
        {
            await SyncItnWorkflowAsync(consultation, wasItnOrder, wasItnDispense, cancellationToken);
        }

        return consultation;
    }

    public async Task<Consultation?> UpdateItnDispenseAsync(Guid id, bool itnDispense, CancellationToken cancellationToken = default)
    {
        var consultation = await _db.Consultations.FirstOrDefaultAsync(c => c.Id == id && !c.Archived, cancellationToken);
        if (consultation is null)
        {
            return null;
        }

        if (await _drugs.IsHimPatientAsync(consultation.PatientId, cancellationToken))
        {
            throw new InvalidOperationException(HimNetRule);
        }

        var wasItnDispense = consultation.ItnDispense == true;
        if (itnDispense && !wasItnDispense)
        {
            await EnsureNetInStockAsync(consultation.PatientId, cancellationToken);
        }

        consultation.ItnDispense = itnDispense;
        if (itnDispense && consultation.ItnOrder != true)
        {
            consultation.ItnOrder = true;
        }

        AuditHelper.SetUpdated(consultation);
        await _db.SaveChangesAsync(cancellationToken);

        if (itnDispense && !wasItnDispense)
        {
            await DispenseItnPrescriptionAsync(consultation.PatientId, consultation.UpdatedBy ?? consultation.CreatedBy ?? "system", cancellationToken);
        }

        return consultation;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var consultation = await _db.Consultations.FirstOrDefaultAsync(c => c.Id == id && !c.Archived, cancellationToken);
        if (consultation is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(consultation);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    internal static async Task SyncConsultationItnDispenseFromPharmacyAsync(
        IApplicationDbContext db,
        Guid patientId,
        CancellationToken cancellationToken = default)
    {
        var hasPendingItn = await db.PharmacyPrescriptions.AsNoTracking()
            .AnyAsync(p => p.PatientId == patientId
                           && !p.Archived
                           && p.DrugCategory == ItnDrugCategory
                           && p.Status == DispensationStatus.PENDING,
                cancellationToken);

        if (hasPendingItn)
        {
            return;
        }

        var hasDispensedItn = await db.PharmacyPrescriptions.AsNoTracking()
            .AnyAsync(p => p.PatientId == patientId
                           && !p.Archived
                           && p.DrugCategory == ItnDrugCategory
                           && p.Status == DispensationStatus.DISPENSED,
                cancellationToken);

        if (!hasDispensedItn)
        {
            return;
        }

        var consultation = await db.Consultations
            .Where(c => c.PatientId == patientId && !c.Archived && c.ItnOrder == true)
            .OrderByDescending(c => c.CreatedDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (consultation is null || consultation.ItnDispense == true)
        {
            return;
        }

        consultation.ItnDispense = true;
        AuditHelper.SetUpdated(consultation);
        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task SyncItnWorkflowAsync(
        Consultation consultation,
        bool wasItnOrder,
        bool wasItnDispense,
        CancellationToken cancellationToken)
    {
        var actor = consultation.UpdatedBy ?? consultation.CreatedBy ?? "system";

        if (consultation.ItnOrder == true && !wasItnOrder)
        {
            if (await EnsureItnPrescriptionAsync(consultation, cancellationToken))
            {
                await EnsurePharmacyReferralAsync(consultation, actor, "ITN ordered during consultation", cancellationToken);
            }
        }

        if (consultation.ItnDispense == true && !wasItnDispense)
        {
            if (consultation.ItnOrder != true)
            {
                consultation.ItnOrder = true;
                AuditHelper.SetUpdated(consultation);
                await _db.SaveChangesAsync(cancellationToken);
                if (await EnsureItnPrescriptionAsync(consultation, cancellationToken))
                {
                    await EnsurePharmacyReferralAsync(consultation, actor, "ITN ordered during consultation", cancellationToken);
                }
            }

            await DispenseItnPrescriptionAsync(consultation.PatientId, actor, cancellationToken);
        }
    }

    /// <summary>Returns false when Ancillary has already handed the net out, so nothing waits at the pharmacy.</summary>
    private async Task<bool> EnsureItnPrescriptionAsync(Consultation consultation, CancellationToken cancellationToken)
    {
        var patientId = consultation.PatientId;
        var hasPending = await _db.PharmacyPrescriptions
            .AnyAsync(p => p.PatientId == patientId
                           && !p.Archived
                           && p.DrugCategory == ItnDrugCategory
                           && p.Status == DispensationStatus.PENDING,
                cancellationToken);

        if (hasPending)
        {
            return true;
        }

        var given = await NetGivenAtAncillaryAsync(patientId, cancellationToken);
        var prescription = new PharmacyPrescription
        {
            Id = Guid.NewGuid(),
            PatientId = patientId,
            ConsultationId = consultation.Id,
            DrugCategory = ItnDrugCategory,
            DrugName = ItnDrugName,
            Dosage = "1 net",
            Frequency = "Once",
            Duration = "Single issue",
            Status = DispensationStatus.PENDING,
            Dispensed = false
        };
        AuditHelper.SetCreated(prescription);
        if (given is not null)
        {
            prescription.AncillaryId = given.Id;
            prescription.Status = DispensationStatus.DISPENSED;
            prescription.Dispensed = true;
            prescription.QuantityDispensed = 1;
            prescription.DispensationNote = Medicines.GivenAtAncillary;
            prescription.DispensedBy = given.CreatedBy?.Split('|')[0];
            prescription.DispensedDate = given.CreatedDate;
            consultation.ItnDispense = true;
            AuditHelper.SetUpdated(consultation);
        }

        _db.PharmacyPrescriptions.Add(prescription);
        await _db.SaveChangesAsync(cancellationToken);
        return given is null;
    }

    /// <summary>The patient may pass Ancillary before the clinician saves the order: a net given in the last day that no order has used.</summary>
    private Task<Ancillary?> NetGivenAtAncillaryAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var since = DateTime.UtcNow.AddHours(-24);
        return _db.Ancillaries.AsNoTracking()
            .Where(a => a.PatientId == patientId && !a.Archived && a.NetDispensed == true && a.CreatedDate >= since
                        && !_db.PharmacyPrescriptions.Any(p => p.AncillaryId == a.Id && !p.Archived))
            .OrderByDescending(a => a.CreatedDate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task EnsurePharmacyReferralAsync(Consultation consultation, string actor, string notes, CancellationToken cancellationToken)
    {
        var hasActive = await _db.Referrals.AnyAsync(
            r => !r.Archived
                 && r.PatientId == consultation.PatientId
                 && r.TargetModule == AppModule.Pharmacy
                 && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress),
            cancellationToken);

        if (hasActive)
        {
            return;
        }

        await _referrals.CreateAsync(new CreateReferralsRequest
        {
            PatientId = consultation.PatientId,
            SourceModule = AppModule.Consultations,
            SourceRecordId = consultation.Id,
            TargetModules = [AppModule.Pharmacy],
            Notes = notes,
            Priority = ReferralPriority.Routine
        }, actor, cancellationToken);
    }

    private async Task DispenseItnPrescriptionAsync(Guid patientId, string actor, CancellationToken cancellationToken)
    {
        var prescription = await _db.PharmacyPrescriptions
            .Where(p => p.PatientId == patientId
                        && !p.Archived
                        && p.DrugCategory == ItnDrugCategory
                        && p.Status == DispensationStatus.PENDING)
            .OrderByDescending(p => p.CreatedDate)
            .FirstOrDefaultAsync(cancellationToken);

        if (prescription is null)
        {
            return;
        }

        prescription.Status = DispensationStatus.DISPENSED;
        prescription.Dispensed = true;
        prescription.QuantityDispensed ??= 1;
        prescription.DispensationNote ??= "Dispensed via consultation";
        AuditHelper.SetUpdated(prescription);
        await _db.SaveChangesAsync(cancellationToken);

        await _referrals.CompleteActiveForPatientModuleAsync(patientId, AppModule.Pharmacy, actor, cancellationToken);
    }

    /// <summary>
    /// A consultation saves in several steps, so an empty net store is refused before the first one.
    /// </summary>
    private async Task EnsureNetInStockAsync(Guid patientId, CancellationToken cancellationToken)
    {
        if (_db.AllowStockShortfall)
        {
            return;
        }

        var programId = await _db.Patients.AsNoTracking()
            .Where(p => p.Id == patientId)
            .Select(p => p.CareProgramId)
            .FirstOrDefaultAsync(cancellationToken);

        var net = await _db.OutreachStockItems.AsNoTracking()
            .Where(i => !i.Archived && i.Category == StockCategory.Net
                && (i.CareProgramId == programId || i.CareProgram!.Status == CareProgramStatus.Active))
            .OrderByDescending(i => i.CareProgramId == programId)
            .ThenBy(i => i.Name)
            .FirstOrDefaultAsync(cancellationToken);

        if (net is { QuantityOnHand: <= 0 })
        {
            throw new InvalidOperationException($"{net.Name} is out of stock.");
        }
    }

    private static void NormalizeLists(Consultation consultation)
    {
        consultation.Diagnoses ??= new List<string>();
        consultation.Treatments ??= new List<string>();
        consultation.ServicesReferred ??= new List<string>();
        consultation.OthersDiagnosis ??= new List<string>();
        consultation.OthersTreatment ??= new List<string>();
    }
}

using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class PharmacyService : IPharmacyService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;
    private readonly IDrugListService _drugs;

    public PharmacyService(IApplicationDbContext db, IReferralService referrals, IDrugListService drugs)
    {
        _db = db;
        _referrals = referrals;
        _drugs = drugs;
    }

    public async Task<List<PharmacyPrescription>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        return await _db.PharmacyPrescriptions.AsNoTracking()
            .Where(p => !p.Archived)
            .OrderByDescending(p => p.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<PharmacyPrescription?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        return await _db.PharmacyPrescriptions.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
    }

    public async Task<List<PharmacyPrescription>> GetByPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.PharmacyPrescriptions.AsNoTracking()
            .Where(p => p.PatientId == patientId && !p.Archived)
            .OrderByDescending(p => p.CreatedDate)
            .ToListAsync(cancellationToken);
    }

    public async Task<bool> HasPendingAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        return await _db.PharmacyPrescriptions.AsNoTracking()
            .AnyAsync(p => p.PatientId == patientId && !p.Archived && p.Status == DispensationStatus.PENDING, cancellationToken);
    }

    public async Task<PharmacyPrescription> CreateAsync(PharmacyPrescription prescription, CancellationToken cancellationToken = default)
    {
        if (!await _db.Patients.AnyAsync(p => p.Id == prescription.PatientId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Patient not found.");
        }

        if (prescription.Id == Guid.Empty)
        {
            prescription.Id = Guid.NewGuid();
        }

        prescription.AncillaryId = null;
        CheckDays(prescription);
        await PrepareNewAsync([prescription], cancellationToken);
        await CheckSubstituteAsync(prescription, cancellationToken);
        AuditHelper.SetCreated(prescription);
        _db.PharmacyPrescriptions.Add(prescription);
        await _db.SaveChangesAsync(cancellationToken);
        if (prescription.Status == DispensationStatus.DISPENSED)
        {
            await CompleteReferralWhenNothingWaitsAsync(prescription.PatientId, prescription.CreatedBy ?? "system", cancellationToken);
        }
        return prescription;
    }

    public async Task CreateBulkAsync(List<PharmacyPrescription> prescriptions, CancellationToken cancellationToken = default)
    {
        await PrepareNewAsync(prescriptions, cancellationToken);
        foreach (var prescription in prescriptions)
        {
            if (!await _db.Patients.AnyAsync(p => p.Id == prescription.PatientId && !p.Archived, cancellationToken))
            {
                throw new InvalidOperationException($"Patient not found: {prescription.PatientId}");
            }

            if (prescription.Id == Guid.Empty)
            {
                prescription.Id = Guid.NewGuid();
            }

            prescription.Status = DispensationStatus.PENDING;
            prescription.AncillaryId = null;
            await CheckSubstituteAsync(prescription, cancellationToken);
            AuditHelper.SetCreated(prescription);
            _db.PharmacyPrescriptions.Add(prescription);
        }

        await _db.SaveChangesAsync(cancellationToken);
        if (prescriptions.Count > 0)
        {
            var first = prescriptions[0];
            await _referrals.CompleteActiveForPatientModuleAsync(
                first.PatientId, AppModule.Pharmacy, first.CreatedBy ?? "system", cancellationToken);
        }
    }

    public async Task<PharmacyPrescription?> UpdateAsync(Guid id, PharmacyPrescription incoming, CancellationToken cancellationToken = default)
    {
        var prescription = await _db.PharmacyPrescriptions.FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
        if (prescription is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(prescription, incoming.UpdatedDate);

        // At MedReach what was prescribed is kept for audit; the pharmacy records only what it gave.
        if (!_drugs.Applies)
        {
            prescription.PatientId = incoming.PatientId;
            prescription.DrugCategory = incoming.DrugCategory;
            prescription.DrugName = incoming.DrugName;
            prescription.Dosage = incoming.Dosage;
            prescription.Frequency = incoming.Frequency;
            prescription.Duration = incoming.Duration;
        }

        prescription.Dispensed = incoming.Dispensed;
        prescription.DispensationNote = incoming.DispensationNote;
        prescription.Status = incoming.Status;
        if (prescription.Status != DispensationStatus.DISPENSED)
        {
            prescription.AncillaryId = null;
        }

        prescription.QuantityDispensed = incoming.QuantityDispensed;
        prescription.DaysSupplied = incoming.DaysSupplied;
        CheckDays(prescription);
        prescription.Substituted = incoming.Substituted;
        prescription.SubstituteDrug = incoming.SubstituteDrug;
        prescription.SubstituteDose = incoming.SubstituteDose;
        prescription.SubstituteReason = incoming.SubstituteReason;
        await CheckSubstituteAsync(prescription, cancellationToken);
        AuditHelper.SetUpdated(prescription);

        await _db.SaveChangesAsync(cancellationToken);
        return prescription;
    }

    public async Task DispenseBulkAsync(List<PharmacyDispenseUpdateDto> updates, CancellationToken cancellationToken = default)
    {
        var itnDispensedPatients = new HashSet<Guid>();
        var dispensedPatients = new HashSet<Guid>();
        var actor = "system";

        foreach (var update in updates)
        {
            var prescription = await _db.PharmacyPrescriptions
                .FirstOrDefaultAsync(p => p.Id == update.Id && !p.Archived, cancellationToken);

            if (prescription is null)
            {
                throw new InvalidOperationException($"Prescription not found: {update.Id}");
            }

            // Two people can have the same waiting list open; the medicine is given, and stock taken, only once.
            if (prescription.Status != DispensationStatus.PENDING)
            {
                var by = prescription.UpdatedBy?.Split('|')[0];
                var done = prescription.Status == DispensationStatus.DISPENSED ? "given" : "declined";
                var where = prescription.AncillaryId is null ? string.Empty : " at Ancillary";
                throw new RecordChangedException(
                    $"{prescription.DrugName ?? "This medicine"} was already {done}{where}"
                    + (string.IsNullOrWhiteSpace(by) || by == "system" ? "." : $" by {by}."));
            }

            prescription.Status = update.Status;
            prescription.QuantityDispensed = update.QuantityDispensed;
            prescription.DaysSupplied = update.Status == DispensationStatus.DISPENSED ? update.DaysSupplied : null;
            CheckDays(prescription);
            prescription.DispensationNote = update.DispensationNote;
            prescription.Dispensed = update.Dispensed || update.Status == DispensationStatus.DISPENSED;
            prescription.Substituted = update.Substituted;
            prescription.SubstituteDrug = update.SubstituteDrug;
            prescription.SubstituteDose = update.SubstituteDose;
            prescription.SubstituteReason = update.SubstituteReason;
            await CheckSubstituteAsync(prescription, cancellationToken);
            AuditHelper.SetUpdated(prescription);

            if (prescription.Status == DispensationStatus.DISPENSED)
            {
                dispensedPatients.Add(prescription.PatientId);
            }

            if (prescription.DrugCategory == ConsultationService.ItnDrugCategory
                && prescription.Status == DispensationStatus.DISPENSED)
            {
                itnDispensedPatients.Add(prescription.PatientId);
            }
        }

        await _db.SaveChangesAsync(cancellationToken);

        // Read after saving, when the record carries the signed-in staff member's name.
        actor = updates.Count == 0
            ? actor
            : await _db.PharmacyPrescriptions.AsNoTracking()
                .Where(p => p.Id == updates[0].Id)
                .Select(p => p.UpdatedBy)
                .FirstOrDefaultAsync(cancellationToken) ?? actor;

        foreach (var patientId in itnDispensedPatients)
        {
            await ConsultationService.SyncConsultationItnDispenseFromPharmacyAsync(_db, patientId, cancellationToken);
            await _referrals.CompleteActiveForPatientModuleAsync(patientId, AppModule.Pharmacy, actor, cancellationToken);
        }

        foreach (var patientId in dispensedPatients.Except(itnDispensedPatients))
        {
            await CompleteReferralWhenNothingWaitsAsync(patientId, actor, cancellationToken);
        }
    }

    public async Task<List<PharmacyConsultationDto>> GetConsultationsAsync(Guid patientId, CancellationToken cancellationToken = default)
    {
        var consultations = await _db.Consultations.AsNoTracking()
            .Where(c => c.PatientId == patientId && !c.Archived)
            .OrderByDescending(c => c.CreatedDate)
            .Take(10)
            .ToListAsync(cancellationToken);
        if (consultations.Count == 0)
        {
            return [];
        }

        var tenantId = await _db.Patients.Where(p => p.Id == patientId).Select(p => p.TenantId).FirstAsync(cancellationToken);
        var staff = await StaffNames.LoadAsync(_db, tenantId, cancellationToken);
        return consultations.Select(c => new PharmacyConsultationDto
        {
            Id = c.Id,
            Date = c.CreatedDate,
            Clinician = StaffNames.Display(staff, c.CreatedBy),
            Diagnoses = [.. c.Diagnoses, .. c.OthersDiagnosis],
            Treatments = [.. c.Treatments, .. c.OthersTreatment]
        }).ToList();
    }

    /// <summary>MedReach: only listed medicines, tied to the patient's latest consultation when none is named.</summary>
    private async Task PrepareNewAsync(List<PharmacyPrescription> prescriptions, CancellationToken cancellationToken)
    {
        if (!_drugs.Applies)
        {
            return;
        }

        foreach (var patient in prescriptions.GroupBy(p => p.PatientId))
        {
            if (patient.Any(p => string.IsNullOrWhiteSpace(p.DrugName)))
            {
                throw new InvalidOperationException("Choose a medicine from the list.");
            }

            await _drugs.RequireListedAsync(patient.Key, patient.Select(p => p.DrugName), cancellationToken);
            var latest = await _db.Consultations.AsNoTracking()
                .Where(c => c.PatientId == patient.Key && !c.Archived)
                .OrderByDescending(c => c.CreatedDate)
                .Select(c => (Guid?)c.Id)
                .FirstOrDefaultAsync(cancellationToken);
            foreach (var prescription in patient)
            {
                prescription.ConsultationId ??= latest;
            }
        }
    }

    private static void CheckDays(PharmacyPrescription prescription)
    {
        if (prescription.DaysSupplied is < 1 or > 365)
        {
            throw new InvalidOperationException("The number of days must be between 1 and 365.");
        }
    }

    /// <summary>Checks the medicine given instead of the one prescribed, and clears it when there was none.</summary>
    private async Task CheckSubstituteAsync(PharmacyPrescription prescription, CancellationToken cancellationToken)
    {
        if (!_drugs.Applies || !prescription.Substituted || prescription.Status != DispensationStatus.DISPENSED)
        {
            prescription.Substituted = false;
            prescription.SubstituteDrug = prescription.SubstituteDose = prescription.SubstituteReason = null;
            return;
        }

        var prescribed = prescription.DrugName ?? "this medicine";
        prescription.SubstituteDrug = prescription.SubstituteDrug?.Trim();
        prescription.SubstituteDose = prescription.SubstituteDose?.Trim();
        prescription.SubstituteReason = prescription.SubstituteReason?.Trim();
        var problem = prescription switch
        {
            _ when string.IsNullOrEmpty(prescription.SubstituteDrug) => $"Choose the medicine given instead of {prescribed}.",
            _ when Medicines.Same(prescription.SubstituteDrug, prescription.DrugName) => $"The substitute for {prescribed} must be a different medicine.",
            _ when prescription.DrugCategory == Medicines.Net || Medicines.Same(prescription.SubstituteDrug, Medicines.NetName)
                => "A net cannot be a substitute for a medicine, or be substituted by one.",
            _ when prescription.DrugCategory == Medicines.Condoms || ServiceForms.IsCondom(prescription.SubstituteDrug)
                => "Condoms cannot be a substitute for a medicine, or be substituted by one.",
            _ when string.IsNullOrEmpty(prescription.SubstituteReason) => $"Say why {prescribed} was substituted.",
            _ when prescription.QuantityDispensed is null or < 1 => $"Enter how many of {prescription.SubstituteDrug} were given.",
            _ when prescription.SubstituteReason.Length > 200 || prescription.SubstituteDose?.Length > 320 => "The reason for the substitution is too long.",
            _ => null
        };
        if (problem is not null)
        {
            throw new InvalidOperationException(problem);
        }

        await _drugs.RequireListedAsync(prescription.PatientId, [prescription.SubstituteDrug], cancellationToken);
    }

    private async Task CompleteReferralWhenNothingWaitsAsync(Guid patientId, string actor, CancellationToken cancellationToken)
    {
        if (!await HasPendingAsync(patientId, cancellationToken))
        {
            await _referrals.CompleteActiveForPatientModuleAsync(patientId, AppModule.Pharmacy, actor, cancellationToken);
        }
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var prescription = await _db.PharmacyPrescriptions.FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
        if (prescription is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(prescription);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }
}

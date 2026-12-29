using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class PatientService : IPatientService
{
    private readonly IApplicationDbContext _db;
    private readonly IClientNumberGenerator _clientNumberGenerator;
    private readonly ITenantContext _tenant;
    private readonly IReferralService _referrals;

    public PatientService(
        IApplicationDbContext db,
        IClientNumberGenerator clientNumberGenerator,
        ITenantContext tenant,
        IReferralService referrals)
    {
        _referrals = referrals;
        _db = db;
        _clientNumberGenerator = clientNumberGenerator;
        _tenant = tenant;
    }

    public async Task<List<PatientListItemDto>> GetAllAsync(string? q, bool history = true, CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.RequireTenantId();
        var query = _db.Patients.AsNoTracking().Where(p => !p.Archived && p.TenantId == tenantId);

        if (!string.IsNullOrWhiteSpace(q))
        {
            var term = q.Trim();
            query = query.Where(p =>
                p.ClientNumber.Contains(term) ||
                p.FullName.Contains(term) ||
                (p.PhoneNumber != null && p.PhoneNumber.Contains(term)) ||
                (p.Address != null && p.Address.Contains(term)) ||
                (p.CareProgram != null && p.CareProgram.Name.Contains(term)) ||
                (p.CareProgram != null && p.CareProgram.OutreachCode.Contains(term)));
        }

        var patients = await query
            .Include(p => p.CareProgram)
            .OrderByDescending(p => p.CreatedDate)
            .ToListAsync(cancellationToken);

        if (patients.Count == 0)
        {
            return [];
        }

        var patientIds = patients.Select(p => p.Id).ToList();

        var programIdRows = await _db.ProgramPatientIds.AsNoTracking()
            .Where(x => x.PatientId != null && patientIds.Contains(x.PatientId.Value) && !x.Archived)
            .Select(x => new { PatientId = x.PatientId!.Value, x.RegisteredAtUtc })
            .ToListAsync(cancellationToken);

        var programIdByPatient = programIdRows
            .GroupBy(x => x.PatientId)
            .ToDictionary(g => g.Key, g => g.First().RegisteredAtUtc);

        var visits = history ? await BuildClinicalHistoryAsync(patientIds, cancellationToken) : [];
        var staff = await StaffNames.LoadAsync(_db, tenantId, cancellationToken);

        return patients.Select(p => new PatientListItemDto
        {
            Id = p.Id,
            ClientNumber = p.ClientNumber,
            FullName = p.FullName,
            Age = p.Age,
            AgeUnit = p.AgeUnit,
            Sex = p.Sex,
            MaritalStatus = p.MaritalStatus,
            Tribe = p.Tribe,
            Religion = p.Religion,
            Occupation = p.Occupation,
            Education = p.Education,
            MonthlyIncome = p.MonthlyIncome,
            Address = p.Address,
            PhoneNumber = p.PhoneNumber,
            CreatedBy = p.CreatedBy,
            RegisteredByName = StaffNames.Display(staff, p.CreatedBy),
            CreatedDate = p.CreatedDate,
            UpdatedBy = p.UpdatedBy,
            UpdatedDate = p.UpdatedDate,
            Archived = p.Archived,
            CareProgramId = p.CareProgramId,
            CareProgramName = p.CareProgram?.Name,
            CareProgramType = p.CareProgram?.ProgramType.ToString(),
            OutreachCode = p.CareProgram?.OutreachCode,
            OutreachRegisteredAt = programIdByPatient.GetValueOrDefault(p.Id) ?? p.CreatedDate,
            ClinicalHistory = visits.GetValueOrDefault(p.Id, [])
        }).ToList();
    }

    public async Task<Patient?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var patient = await _db.Patients.AsNoTracking()
            .Include(p => p.CareProgram)
            .FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
        if (patient is not null)
        {
            var staff = await StaffNames.LoadAsync(_db, patient.TenantId, cancellationToken);
            patient.RegisteredByName = StaffNames.Display(staff, patient.CreatedBy);
        }

        return patient;
    }

    public Task<string> PeekNextClientNumberAsync(CancellationToken cancellationToken = default)
    {
        return _clientNumberGenerator.PeekNextAsync(cancellationToken);
    }

    public async Task<Patient> CreateAsync(Patient patient, IReadOnlyCollection<Guid>? notSameAs = null, CancellationToken cancellationToken = default)
    {
        if (patient.Id == Guid.Empty)
        {
            patient.Id = Guid.NewGuid();
        }

        if (string.IsNullOrWhiteSpace(patient.FullName))
        {
            throw new InvalidOperationException("Full name is required.");
        }

        patient.FullName = patient.FullName.Trim();
        patient.TenantId = _tenant.RequireTenantId();
        var checks = PatientRegistrationCheck.AppliesTo(patient.TenantId);
        if (checks)
        {
            PatientRegistrationCheck.RequireDetails(patient.FullName, patient.Sex, patient.Age, patient.AgeUnit);
        }

        var created = await _clientNumberGenerator.WithNumberLockAsync(async ct =>
        {
            if (checks)
            {
                await PatientRegistrationCheck.ThrowIfRegisteredAsync(_db, patient, notSameAs ?? [], ct);
            }

            patient.ClientNumber = await _clientNumberGenerator.GenerateAsync(ct);
            AuditHelper.SetCreated(patient);
            _db.Patients.Add(patient);
            await _db.SaveChangesAsync(ct);
            return patient;
        }, cancellationToken);
        await _referrals.QueueForTriageAsync(created, created.CreatedBy ?? "system", cancellationToken);
        return created;
    }

    public async Task<Patient?> UpdateAsync(Guid id, Patient incoming, CancellationToken cancellationToken = default)
    {
        var patient = await _db.Patients.FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
        if (patient is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(patient, incoming.UpdatedDate);

        // Older records keep an age written the old way until someone corrects it.
        if (PatientRegistrationCheck.AppliesTo(patient.TenantId)
            && (patient.Age != incoming.Age || patient.AgeUnit != incoming.AgeUnit)
            && PatientRules.AgeProblem(incoming.Age, incoming.AgeUnit) is { } problem)
        {
            throw new InvalidOperationException(problem);
        }

        // The patient number is issued once and never edited, so it cannot be made to duplicate another.
        patient.FullName = incoming.FullName.Trim();
        patient.Age = incoming.Age;
        patient.AgeUnit = incoming.AgeUnit;
        patient.Sex = incoming.Sex;
        patient.MaritalStatus = incoming.MaritalStatus;
        patient.Tribe = incoming.Tribe;
        patient.Religion = incoming.Religion;
        patient.Occupation = incoming.Occupation;
        patient.Education = incoming.Education;
        patient.MonthlyIncome = PatientRules.Income(incoming.MonthlyIncome, incoming.Age, incoming.AgeUnit);
        patient.Address = incoming.Address;
        patient.PhoneNumber = incoming.PhoneNumber;
        AuditHelper.SetUpdated(patient);

        await _db.SaveChangesAsync(cancellationToken);
        return patient;
    }

    public async Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var patient = await _db.Patients.FirstOrDefaultAsync(p => p.Id == id && !p.Archived, cancellationToken);
        if (patient is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(patient);

        // Triage must not keep waiting for a patient who was removed.
        var waiting = await _db.Referrals
            .Where(r => r.PatientId == id && !r.Archived && r.TargetModule == AppModule.Triage
                && (r.Status == ReferralStatus.Pending || r.Status == ReferralStatus.InProgress))
            .ToListAsync(cancellationToken);
        waiting.ForEach(r => AuditHelper.SoftDelete(r));
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<Dictionary<Guid, List<PatientClinicalHistoryItemDto>>> BuildClinicalHistoryAsync(
        List<Guid> patientIds,
        CancellationToken cancellationToken)
    {
        var result = patientIds.ToDictionary(id => id, _ => new List<PatientClinicalHistoryItemDto>());

        await AddModuleStatsAsync(result, "Triage", _db.Triages.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Consultation", _db.Consultations.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Pharmacy", _db.PharmacyPrescriptions.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Laboratory", _db.Laboratories.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Dental", _db.DentalConsultations.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Ancillary", _db.Ancillaries.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Optometry", _db.Optometrists.AsNoTracking(), patientIds, cancellationToken);
        await AddModuleStatsAsync(result, "Ophthalmology", _db.Ophthalmologists.AsNoTracking(), patientIds, cancellationToken);
        if (_tenant.TenantId == Tenant.DefaultTenantId)
        {
            foreach (var module in HospitalModuleCatalog.MedReachModules)
            {
                await AddModuleStatsAsync(result, AppModuleCatalog.DisplayName(module),
                    _db.ServiceRecords.AsNoTracking().Where(r => r.Module == module), patientIds, cancellationToken);
            }
        }

        foreach (var list in result.Values)
        {
            list.Sort((a, b) => Nullable.Compare(b.LastDate, a.LastDate));
        }

        return result;
    }

    private static async Task AddModuleStatsAsync<T>(
        Dictionary<Guid, List<PatientClinicalHistoryItemDto>> result,
        string moduleName,
        IQueryable<T> query,
        List<Guid> patientIds,
        CancellationToken cancellationToken) where T : AuditEntity
    {
        var stats = await query
            .Where(e => patientIds.Contains(EF.Property<Guid>(e, "PatientId")) && !e.Archived)
            .GroupBy(e => EF.Property<Guid>(e, "PatientId"))
            .Select(g => new
            {
                PatientId = g.Key,
                Count = g.Count(),
                LastDate = g.Max(e => e.CreatedDate)
            })
            .ToListAsync(cancellationToken);

        foreach (var stat in stats)
        {
            if (result.TryGetValue(stat.PatientId, out var list))
            {
                list.Add(new PatientClinicalHistoryItemDto
                {
                    Module = moduleName,
                    Count = stat.Count,
                    LastDate = stat.LastDate
                });
            }
        }
    }
}

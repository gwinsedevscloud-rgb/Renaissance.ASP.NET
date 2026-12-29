using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IPerformanceService
{
    Task<StaffPerformanceReportDto> GetAsync(Guid? careProgramId, DateTime? fromUtc, DateTime? toUtc, CancellationToken cancellationToken = default);
}

/// <summary>Counts what each staff member recorded, for measuring performance on outreaches.</summary>
public class PerformanceService : IPerformanceService
{
    private enum Work { Registered, Triage, Consultation, Laboratory, Pharmacy, Dental, Eye, Ancillary, CancerCare, PostEyeSurgery, Ecg }

    private sealed record Entry(Work Work, string? RecordedBy, Guid PatientId, DateTime? At);

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public PerformanceService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<StaffPerformanceReportDto> GetAsync(
        Guid? careProgramId, DateTime? fromUtc, DateTime? toUtc, CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.RequireTenantId();
        var from = fromUtc ?? DateTime.MinValue;
        var to = toUtc ?? DateTime.MaxValue;
        var entries = await LoadEntriesAsync(tenantId, careProgramId, from, to, cancellationToken);

        var users = await _db.Users.AsNoTracking()
            .Where(u => u.TenantId == tenantId)
            .OrderBy(u => u.Archived)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.FullName,
                RoleName = u.Role!.Name,
                IsActive = u.IsActive && !u.Archived,
                IsAdmin = u.Role!.IsSystem || u.RoleId == TenantService.TenantAdministratorRoleId
            })
            .ToListAsync(cancellationToken);

        var assigned = careProgramId is null
            ? null
            : (await _db.CareProgramStaff.AsNoTracking()
                .Where(s => s.CareProgramId == careProgramId)
                .Select(s => s.UserId)
                .ToListAsync(cancellationToken)).ToHashSet();

        var byUser = entries
            .Where(e => StaffNames.UserName(e.RecordedBy) is not null)
            .ToLookup(e => StaffNames.UserName(e.RecordedBy)!, StringComparer.OrdinalIgnoreCase);

        // Demo data and old records name no member of staff; they count only in the totals.
        var known = users.Select(u => u.UserName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        bool Unnamed(Entry e) => StaffNames.UserName(e.RecordedBy) is not { } name || !known.Contains(name);

        var report = new StaffPerformanceReportDto
        {
            TotalRegistered = entries.Count(e => e.Work == Work.Registered),
            TotalPatientsAttended = entries.Where(e => e.Work != Work.Registered).Select(e => e.PatientId).Distinct().Count(),
            UnnamedRegistrations = entries.Count(e => e.Work == Work.Registered && Unnamed(e)),
            UnnamedServices = entries.Count(e => e.Work != Work.Registered && Unnamed(e))
        };

        var hideAdmins = await AdminAccounts.AreHiddenAsync(_db, _tenant, cancellationToken);
        var listed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var user in users)
        {
            if (user.IsAdmin && hideAdmins)
            {
                continue;
            }

            var mine = byUser[user.UserName].ToList();
            // Staff with nothing recorded are still listed, so a blank row is visible.
            var expected = user.IsActive && user.RoleName != "Stakeholder" && (assigned is null || assigned.Contains(user.Id));
            if ((mine.Count == 0 && !expected) || !listed.Add(user.UserName))
            {
                continue;
            }

            report.Staff.Add(Row(user.UserName, user.FullName, user.RoleName, user.IsActive, mine));
        }

        report.Staff = report.Staff
            .OrderByDescending(r => r.Registered + r.Attended)
            .ThenBy(r => r.FullName)
            .ToList();
        return report;
    }

    private static StaffPerformanceRowDto Row(string userName, string fullName, string? roleName, bool isActive, List<Entry> entries)
    {
        int Patients(Work work) => entries.Where(e => e.Work == work).Select(e => e.PatientId).Distinct().Count();

        return new StaffPerformanceRowDto
        {
            UserName = userName,
            FullName = string.IsNullOrWhiteSpace(fullName) ? userName : fullName,
            RoleName = roleName,
            IsActive = isActive,
            Registered = Patients(Work.Registered),
            Triage = Patients(Work.Triage),
            Consultation = Patients(Work.Consultation),
            Laboratory = Patients(Work.Laboratory),
            Pharmacy = Patients(Work.Pharmacy),
            Dental = Patients(Work.Dental),
            Eye = Patients(Work.Eye),
            Ancillary = Patients(Work.Ancillary),
            CancerCare = Patients(Work.CancerCare),
            PostEyeSurgery = Patients(Work.PostEyeSurgery),
            Ecg = Patients(Work.Ecg),
            Attended = entries.Where(e => e.Work != Work.Registered).Select(e => e.PatientId).Distinct().Count(),
            LastActivityUtc = entries.Count == 0 ? null : entries.Max(e => e.At)
        };
    }

    private async Task<List<Entry>> LoadEntriesAsync(
        Guid tenantId, Guid? programId, DateTime from, DateTime to, CancellationToken ct)
    {
        var entries = new List<Entry>();

        void Add(Work work, IEnumerable<(string? By, Guid PatientId, DateTime? At)> rows)
            => entries.AddRange(rows.Select(r => new Entry(work, r.By, r.PatientId, r.At)));

        var patients = await _db.Patients.AsNoTracking()
            .Where(p => !p.Archived && p.TenantId == tenantId && p.CreatedDate >= from && p.CreatedDate < to
                        && (programId == null || p.CareProgramId == programId))
            .Select(p => new { p.CreatedBy, p.Id, p.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Registered, patients.Select(p => (p.CreatedBy, p.Id, p.CreatedDate)));

        // Secondary outreach registrations are people in their own right, with no patient file.
        var secondary = await _db.SecondaryOutreachRegistrations.AsNoTracking()
            .Where(r => !r.Archived && r.CareProgram!.TenantId == tenantId && r.CreatedDate >= from && r.CreatedDate < to
                        && (programId == null || r.CareProgramId == programId))
            .Select(r => new { r.CreatedBy, r.Id, r.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Registered, secondary.Select(r => (r.CreatedBy, r.Id, r.CreatedDate)));

        var triage = await _db.Triages.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Triage, triage.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var consultations = await _db.Consultations.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Consultation, consultations.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var laboratory = await _db.Laboratories.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Laboratory, laboratory.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        // Pharmacy credit goes to whoever dispensed, not whoever prescribed. A net given at Ancillary counts there.
        var pharmacy = await _db.PharmacyPrescriptions.AsNoTracking()
            .Where(x => !x.Archived && x.Status == DispensationStatus.DISPENSED && x.AncillaryId == null && x.Patient!.TenantId == tenantId
                        && (x.DispensedDate ?? x.CreatedDate) >= from && (x.DispensedDate ?? x.CreatedDate) < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { By = x.DispensedBy ?? x.CreatedBy, x.PatientId, At = x.DispensedDate ?? x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Pharmacy, pharmacy.Select(x => (x.By, x.PatientId, x.At)));

        var dental = await _db.DentalConsultations.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Dental, dental.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var optometry = await _db.Optometrists.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Eye, optometry.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var ophthalmology = await _db.Ophthalmologists.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Eye, ophthalmology.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var ancillary = await _db.Ancillaries.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        Add(Work.Ancillary, ancillary.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));

        var services = await _db.ServiceRecords.AsNoTracking()
            .Where(x => !x.Archived && x.Patient!.TenantId == tenantId && x.CreatedDate >= from && x.CreatedDate < to
                        && (programId == null || x.Patient.CareProgramId == programId))
            .Select(x => new { x.Module, x.CreatedBy, x.PatientId, x.CreatedDate })
            .ToListAsync(ct);
        foreach (var station in services.GroupBy(x => x.Module))
        {
            Add(Enum.Parse<Work>(station.Key.ToString()), station.Select(x => (x.CreatedBy, x.PatientId, x.CreatedDate)));
        }

        return entries;
    }
}
using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Services;

/// <summary>What an outreach computer keeps ready to upload to the cloud after the outreach.</summary>
public static class CloudQueue
{
    /// <summary>What the outreach computer calls itself in the cloud, next to the names of the tablets.</summary>
    public const string ComputerDeviceId = "outreach-computer";
    public const string ComputerLabel = "Outreach computer";
    public const string VisitRecordType = "Visit";

    public static readonly string[] VisitKinds =
    [
        nameof(Triage), nameof(Laboratory), nameof(Consultation), nameof(PharmacyPrescription), nameof(DentalConsultation),
        nameof(Optometrist), nameof(Ophthalmologist), nameof(Ancillary), nameof(ServiceRecord)
    ];

    /// <summary>Records made by the sample data, not by a member of staff.</summary>
    private static readonly string[] SampleAuthors = ["seed", "sample-seed", "sample-2026-12", "demo-clinical", "demo-surveillance"];

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>Adds a patient who was registered on the computer itself. Saved together with the caller's own changes.</summary>
    public static async Task AddPatientAsync(IApplicationDbContext db, Patient patient, string deviceId, CancellationToken cancellationToken)
    {
        if (await db.FieldForwardOutboxes.FindAsync([patient.Id], cancellationToken) is not null)
        {
            return;
        }

        var capturedAt = patient.CreatedDate ?? DateTime.UtcNow;
        db.FieldForwardOutboxes.Add(new FieldForwardOutbox
        {
            ClientRecordId = patient.Id,
            RecordType = "Patient",
            DeviceId = deviceId,
            PayloadJson = JsonSerializer.Serialize(new FieldPendingPatientDto
            {
                ClientRecordId = patient.Id,
                CapturedBy = patient.CreatedBy?.Split('|')[0],
                CapturedAtUtc = capturedAt,
                CareProgramId = patient.CareProgramId,
                ClientNumber = patient.ClientNumber,
                // Joins the cloud's patient of this number if there is one; otherwise registers them under it.
                SamePatientNumber = patient.ClientNumber,
                FullName = patient.FullName,
                Age = patient.Age,
                AgeUnit = patient.AgeUnit,
                Sex = patient.Sex,
                MaritalStatus = patient.MaritalStatus,
                Tribe = patient.Tribe,
                Religion = patient.Religion,
                Occupation = patient.Occupation,
                Education = patient.Education,
                MonthlyIncome = patient.MonthlyIncome,
                Address = patient.Address,
                PhoneNumber = patient.PhoneNumber
            }, Json),
            ClientNumber = patient.ClientNumber,
            LanServerId = patient.Id,
            Status = FieldForwardStatuses.Pending,
            CapturedAtUtc = capturedAt,
            QueuedAtUtc = DateTime.UtcNow
        });
    }

    private sealed record Queued(Guid ClientRecordId, Guid LocalId, string RecordType, string? Number, DateTime CapturedAtUtc, DateTime QueuedAtUtc);

    /// <summary>
    /// Finds everything typed or changed on the computer's own pages since it was last queued, and queues it with its patient.
    /// Looking for it here, rather than at every save, also catches records made before this existed.
    /// </summary>
    public static async Task AddVisitsAsync(IApplicationDbContext db, CancellationToken cancellationToken)
    {
        var queued = (await db.FieldForwardOutboxes.AsNoTracking()
                .Select(x => new { x.ClientRecordId, x.LanServerId, x.RecordType, x.ClientNumber, x.CapturedAtUtc, x.QueuedAtUtc })
                .ToListAsync(cancellationToken))
            .Select(x => new Queued(x.ClientRecordId, x.LanServerId, x.RecordType, x.ClientNumber, x.CapturedAtUtc, x.QueuedAtUtc))
            .OrderBy(x => x.QueuedAtUtc)
            .ToList();
        var visits = queued.Where(x => x.RecordType == VisitRecordType).ToDictionary(x => x.LocalId);
        var patients = queued.Where(x => x.RecordType == "Patient").DistinctBy(x => x.LocalId).ToDictionary(x => x.LocalId, x => (Id: x.ClientRecordId, x.Number));
        var tablet = queued.Where(x => x.RecordType is not (VisitRecordType or "Patient")).ToLookup(x => x.LocalId);

        await AddAsync(db.Consultations, c => c.Id, c => c.PatientId);
        await AddAsync(db.Ancillaries, a => a.Id, a => a.PatientId);
        await AddAsync(db.Triages, t => t.Id, t => t.PatientId);
        await AddAsync(db.Laboratories, l => l.Id, l => l.PatientId);
        await AddAsync(db.DentalConsultations, d => d.Id, d => d.PatientId);
        await AddAsync(db.Optometrists, o => o.Id, o => o.PatientId);
        await AddAsync(db.Ophthalmologists, o => o.Id, o => o.PatientId);
        await AddAsync(db.ServiceRecords, s => s.Id, s => s.PatientId);
        await AddAsync(db.PharmacyPrescriptions, p => p.Id, p => p.PatientId);
        await AddSideRegistrationsAsync();
        await db.SaveChangesAsync(cancellationToken);

        async Task AddAsync<T>(IQueryable<T> records, Expression<Func<T, Guid>> idOf, Expression<Func<T, Guid>> patientOf) where T : AuditEntity
        {
            var (id, patient) = (idOf.Compile(), patientOf.Compile());

            var all = await records.AsNoTracking()
                .Where(r => r.CreatedBy == null || !SampleAuthors.Contains(r.CreatedBy))
                .ToListAsync(cancellationToken);
            foreach (var record in all.Where(r => !IsQueued(r, id(r))).OrderBy(r => r.CreatedDate))
            {
                await QueueAsync(record, id(record), patient(record));
            }
        }

        bool IsQueued(AuditEntity record, Guid id)
        {
            var changed = record.UpdatedDate ?? record.CreatedDate ?? DateTime.MinValue;
            if (visits.TryGetValue(id, out var visit) && visit.CapturedAtUtc >= changed)
            {
                return true;
            }

            var fromTablet = record.CreatedBy?.Contains("|field:") == true;
            var sent = tablet[id];
            if (record is PharmacyPrescription prescription)
            {
                // A tablet that gives out a medicine prescribed on the computer sends only what it gave.
                sent = fromTablet ? sent : [];
                if (prescription.ConsultationId is { } consultation)
                {
                    sent = sent.Concat(tablet[consultation]);
                }
            }

            // Never sent and already deleted: the cloud has no need of it.
            return sent.Any(x => x.QueuedAtUtc >= changed) || (record.Archived && visit is null && !fromTablet);
        }

        async Task QueueAsync(AuditEntity record, Guid id, Guid patientId)
        {
            if (!patients.TryGetValue(patientId, out var owner))
            {
                if (await db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId, cancellationToken) is not { } patient)
                {
                    return;
                }

                await AddPatientAsync(db, patient, ComputerDeviceId, cancellationToken);
                patients[patientId] = owner = (patient.Id, patient.ClientNumber);
            }

            var needs = new List<Guid>();
            Guid CloudName(Guid localId)
            {
                if (tablet[localId].FirstOrDefault() is not { } sent)
                {
                    return localId;
                }

                needs.Add(sent.ClientRecordId);
                return sent.ClientRecordId;
            }

            if (record is PharmacyPrescription prescription)
            {
                prescription.ConsultationId = prescription.ConsultationId is { } c ? CloudName(c) : null;
                prescription.AncillaryId = prescription.AncillaryId is { } a ? CloudName(a) : null;
            }

            var row = await db.FieldForwardOutboxes.FindAsync([id], cancellationToken);
            if (row is null)
            {
                row = new FieldForwardOutbox { ClientRecordId = id, LanServerId = id, RecordType = VisitRecordType, DeviceId = ComputerDeviceId, DeviceLabel = ComputerLabel };
                db.FieldForwardOutboxes.Add(row);
            }

            row.PayloadJson = JsonSerializer.Serialize(new FieldPendingVisitDto
            {
                ClientRecordId = id,
                Kind = record.GetType().Name,
                RecordId = CloudName(id),
                TabletRecordIds = needs,
                ClientPatientRecordId = owner.Id,
                CapturedBy = record.CreatedBy?.Split('|')[0],
                CapturedAtUtc = record.CreatedDate ?? DateTime.UtcNow,
                Record = JsonSerializer.SerializeToElement(record, record.GetType(), Json)
            }, Json);
            row.ClientNumber = owner.Number;
            row.CapturedAtUtc = record.UpdatedDate ?? record.CreatedDate ?? DateTime.UtcNow;
            row.QueuedAtUtc = DateTime.UtcNow;
            row.Status = FieldForwardStatuses.Pending;
            row.LastError = null;
            row.AttemptCount = 0;
        }

        // Children dewormed or given a net at a side activity, who are not patients.
        async Task AddSideRegistrationsAsync()
        {
            var registrations = await db.SecondaryOutreachRegistrations.AsNoTracking()
                .Where(r => !r.Archived && (r.CreatedBy == null || !SampleAuthors.Contains(r.CreatedBy)))
                .ToListAsync(cancellationToken);
            foreach (var r in registrations.Where(r => !tablet.Contains(r.Id)))
            {
                var capturedAt = r.CreatedDate ?? DateTime.UtcNow;
                db.FieldForwardOutboxes.Add(new FieldForwardOutbox
                {
                    ClientRecordId = r.Id,
                    LanServerId = r.Id,
                    RecordType = "Secondary",
                    DeviceId = ComputerDeviceId,
                    DeviceLabel = ComputerLabel,
                    ClientNumber = r.RegistrationCode,
                    CapturedAtUtc = capturedAt,
                    QueuedAtUtc = DateTime.UtcNow,
                    PayloadJson = JsonSerializer.Serialize(new FieldPendingSecondaryDto
                    {
                        ClientRecordId = r.Id,
                        CapturedBy = r.CreatedBy?.Split('|')[0],
                        CapturedAtUtc = capturedAt,
                        CareProgramId = r.CareProgramId,
                        RegistrationCode = r.RegistrationCode,
                        FullName = r.FullName,
                        Age = r.Age,
                        Sex = r.Sex,
                        Status = r.Status
                    }, Json)
                });
            }
        }
    }
}

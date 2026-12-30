using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class FieldSyncService : IFieldSyncService
{
    /// <summary>Tablet clocks drift; captured times further ahead than this are treated as wrong.</summary>
    private static readonly TimeSpan MaxClockAhead = TimeSpan.FromMinutes(10);

    /// <summary>Captured times older than this are treated as a wrong tablet clock, not a real capture.</summary>
    private static readonly TimeSpan MaxCaptureAge = TimeSpan.FromDays(365);

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly DeploymentOptions _deployment;
    private readonly IOutreachModeService _outreach;
    private readonly ICareProgramService _carePrograms;
    private readonly ITriageService _triage;
    private readonly ILaboratoryService _laboratory;
    private readonly IConsultationService _consultation;
    private readonly IPharmacyService _pharmacy;
    private readonly IDentalConsultationService _dental;
    private readonly IOptometristService _optometrist;
    private readonly ISecondaryOutreachService _secondary;
    private readonly IOutreachStockService _stock;
    private readonly IAncillaryService _ancillary;
    private readonly IServiceRecordService _services;
    private readonly IDrugListService _drugs;
    private readonly IReferralService _referrals;

    public FieldSyncService(
        IApplicationDbContext db,
        ITenantContext tenant,
        IOptions<DeploymentOptions> deployment,
        IOutreachModeService outreach,
        ICareProgramService carePrograms,
        ITriageService triage,
        ILaboratoryService laboratory,
        IConsultationService consultation,
        IPharmacyService pharmacy,
        IDentalConsultationService dental,
        IOptometristService optometrist,
        ISecondaryOutreachService secondary,
        IOutreachStockService stock,
        IAncillaryService ancillary,
        IServiceRecordService services,
        IDrugListService drugs,
        IReferralService referrals)
    {
        _referrals = referrals;
        _stock = stock;
        _ancillary = ancillary;
        _services = services;
        _drugs = drugs;
        _db = db;
        _tenant = tenant;
        _deployment = deployment.Value;
        _outreach = outreach;
        _carePrograms = carePrograms;
        _triage = triage;
        _laboratory = laboratory;
        _consultation = consultation;
        _pharmacy = pharmacy;
        _dental = dental;
        _optometrist = optometrist;
        _secondary = secondary;
    }

    public async Task<FieldSyncPullDto> PullAsync(
        string? deviceId = null,
        string? deviceLabel = null,
        string? actor = null,
        CancellationToken cancellationToken = default)
    {
        var status = await _outreach.GetStatusAsync(cancellationToken);
        var tenantId = _tenant.TenantId ?? Tenant.DefaultTenantId;
        var facility = await _db.HospitalSettings.AsNoTracking()
            .Where(s => s.TenantId == tenantId)
            .Select(s => s.FacilityName)
            .FirstOrDefaultAsync(cancellationToken);

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            await TouchDeviceAsync(deviceId.Trim(), deviceLabel, actor, pull: true, push: false, requireAuthorized: true, cancellationToken);
        }

        foreach (var programme in status.Programmes)
        {
            programme.StockLevels = await _stock.GetLevelsAsync(programId: programme.Program.Id, cancellationToken: cancellationToken);
            programme.Drugs = await _drugs.GetActiveAsync(programme.Program.Id, cancellationToken);
        }

        return new FieldSyncPullDto
        {
            ServerTimeUtc = DateTime.UtcNow,
            OutreachModuleEnabled = status.OutreachModuleEnabled,
            IsOutreachMode = status.IsOutreachMode,
            ActivePrimaryProgram = status.ActiveProgram,
            StockLevels = await _stock.GetLevelsAsync(cancellationToken: cancellationToken),
            ActiveSecondaryPrograms = status.ActiveSecondaryPrograms,
            ChoosesProgramme = status.ChoosesProgramme,
            Programmes = status.Programmes,
            FacilityName = facility ?? "MedReach",
            Catalog = FieldCatalogBuilder.Build(_drugs.Applies)
        };
    }

    public async Task<FieldSyncPushResultDto> PushAsync(
        FieldSyncPushRequest request,
        string actor,
        Guid userId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeviceId))
        {
            throw new InvalidOperationException("DeviceId is required.");
        }

        var deviceId = request.DeviceId.Trim();
        var deviceLabel = request.DeviceLabel;
        await TouchDeviceAsync(deviceId, deviceLabel, actor, pull: false, push: true, requireAuthorized: true, cancellationToken);

        // These items were already handed out in the field, so they are recorded even if stock has since run out.
        _db.AllowStockShortfall = true;

        var result = new FieldSyncPushResultDto { ServerTimeUtc = DateTime.UtcNow };
        var patientMap = new Dictionary<Guid, Guid>();

        foreach (var pending in request.Patients)
        {
            var item = await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Clients)
                ?? await UpsertPatientAsync(pending, deviceId, deviceLabel, actor,
                    request.Triages.Any(t => t.ClientPatientRecordId == pending.ClientRecordId), cancellationToken);
            result.Patients.Add(item);
            if (item.Success && item.ServerId.HasValue)
            {
                patientMap[pending.ClientRecordId] = item.ServerId.Value;
            }
        }

        foreach (var pending in request.Triages)
        {
            result.Triages.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Triage)
                ?? await UpsertTriageAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Laboratories)
        {
            result.Laboratories.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Laboratory)
                ?? await UpsertLaboratoryAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Consultations)
        {
            result.Consultations.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Consultations)
                ?? await UpsertConsultationAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Pharmacies)
        {
            result.Pharmacies.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Pharmacy)
                ?? await UpsertPharmacyAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Dentals)
        {
            result.Dentals.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Dental)
                ?? await UpsertDentalAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Eyes)
        {
            result.Eyes.Add(await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, AppModule.Optometrists, AppModule.Ophthalmologists)
                ?? await UpsertEyeAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Services)
        {
            var known = Enum.TryParse<AppModule>(pending.Module, out var station)
                && (station == AppModule.Ancillary || ServiceForms.Find(pending.Module) is not null) && _drugs.Applies;
            result.Services.Add(!known
                ? Fail(pending.ClientRecordId, "This service point is not known here.")
                : await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, station)
                    ?? await UpsertServiceAsync(pending, station, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Secondaries)
        {
            result.Secondaries.Add(await UpsertSecondaryAsync(pending, deviceId, deviceLabel, actor, userId, isSystemAdmin, cancellationToken));
        }

        foreach (var pending in request.Visits)
        {
            result.Visits.Add(await UpsertVisitAsync(pending, actor, userId, patientMap, cancellationToken));
        }

        var all = result.Patients
            .Concat(result.Triages)
            .Concat(result.Laboratories)
            .Concat(result.Consultations)
            .Concat(result.Pharmacies)
            .Concat(result.Dentals)
            .Concat(result.Eyes)
            .Concat(result.Services)
            .Concat(result.Secondaries)
            .Concat(result.Visits)
            .ToList();

        result.AcceptedCount = all.Count(x => x.Success);
        result.FailedCount = all.Count(x => !x.Success);
        return result;
    }

    public async Task<List<FieldDeviceDto>> ListDevicesAsync(CancellationToken cancellationToken = default)
    {
        var devices = await _db.FieldDevices.AsNoTracking()
            .OrderByDescending(x => x.LastSeenUtc)
            .ToListAsync(cancellationToken);

        var counts = await _db.FieldSyncReceipts.AsNoTracking()
            .GroupBy(x => x.DeviceId)
            .Select(g => new { DeviceId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.DeviceId, x => x.Count, cancellationToken);

        return devices.Select(d => ToDeviceDto(d, counts.GetValueOrDefault(d.DeviceId))).ToList();
    }

    public async Task<List<FieldWaitingPatientDto>> GetWaitingAsync(
        string deviceId,
        string actor,
        IReadOnlyList<AppModule> modules,
        CancellationToken cancellationToken = default)
    {
        await TouchDeviceAsync(deviceId.Trim(), null, actor, pull: false, push: false, requireAuthorized: true, cancellationToken);

        var waiting = new List<ReferralQueueItemDto>();
        foreach (var module in modules)
        {
            waiting.AddRange(await _referrals.GetQueueAsync(module, cancellationToken));
        }

        var patientIds = waiting.Select(w => w.PatientId).Distinct().ToList();
        var tabletIds = (await _db.FieldSyncReceipts.AsNoTracking()
                .Where(r => r.RecordType == "Patient" && patientIds.Contains(r.ServerId))
                .OrderBy(r => r.SyncedAtUtc)
                .Select(r => new { r.ServerId, r.ClientRecordId })
                .ToListAsync(cancellationToken))
            .GroupBy(r => r.ServerId)
            .ToDictionary(g => g.Key, g => g.First().ClientRecordId);

        return waiting
            .OrderBy(w => w.Priority)
            .ThenBy(w => w.CreatedDate)
            .Select(w => new FieldWaitingPatientDto
            {
                PatientId = w.PatientId,
                TabletRecordId = tabletIds.TryGetValue(w.PatientId, out var id) ? id : null,
                FullName = w.PatientFullName,
                ClientNumber = w.ClientNumber,
                Age = w.PatientAge ?? 0,
                AgeUnit = w.PatientAgeUnit ?? "Years",
                Sex = w.PatientSex ?? string.Empty,
                Module = w.TargetModule,
                FromModule = w.SourceModule,
                Urgent = w.Priority != ReferralPriority.Routine,
                AttendedBy = w.Status == ReferralStatus.InProgress ? w.AttendedBy : null,
                WaitingSinceUtc = DateTime.SpecifyKind(w.CreatedDate ?? DateTime.UtcNow, DateTimeKind.Utc)
            })
            .ToList();
    }

    public async Task<FieldDeviceDto> RegisterDeviceAsync(
        FieldDeviceRegisterRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.DeviceId))
        {
            throw new InvalidOperationException("DeviceId is required.");
        }

        var device = await TouchDeviceAsync(
            request.DeviceId.Trim(),
            request.DeviceLabel,
            actor,
            pull: false,
            push: false,
            requireAuthorized: false,
            cancellationToken);

        return ToDeviceDto(device);
    }

    public async Task<FieldDeviceDto> AuthorizeDeviceAsync(
        string deviceId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var device = await GetDeviceOrThrowAsync(deviceId, cancellationToken);
        device.Status = FieldDeviceStatus.Authorized;
        device.AuthorizedAtUtc = DateTime.UtcNow;
        device.AuthorizedBy = actor;
        device.BlockedAtUtc = null;
        device.BlockedBy = null;
        device.LastSeenUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return ToDeviceDto(device);
    }

    public async Task<FieldDeviceDto> BlockDeviceAsync(
        string deviceId,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var device = await GetDeviceOrThrowAsync(deviceId, cancellationToken);
        device.Status = FieldDeviceStatus.Blocked;
        device.BlockedAtUtc = DateTime.UtcNow;
        device.BlockedBy = actor;
        device.LastSeenUtc = DateTime.UtcNow;
        await _db.SaveChangesAsync(cancellationToken);
        return ToDeviceDto(device);
    }

    private async Task<FieldDevice> GetDeviceOrThrowAsync(string deviceId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(deviceId))
        {
            throw new InvalidOperationException("DeviceId is required.");
        }

        var device = await _db.FieldDevices.FirstOrDefaultAsync(x => x.DeviceId == deviceId.Trim(), cancellationToken);
        if (device is null)
        {
            throw new InvalidOperationException("Device not found.");
        }

        return device;
    }

    private async Task<FieldDevice> TouchDeviceAsync(
        string deviceId,
        string? deviceLabel,
        string? actor,
        bool pull,
        bool push,
        bool requireAuthorized,
        CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow;
        var device = await _db.FieldDevices.FirstOrDefaultAsync(x => x.DeviceId == deviceId, cancellationToken);
        if (device is null)
        {
            device = new FieldDevice
            {
                TenantId = _tenant.TenantId ?? Tenant.DefaultTenantId,
                DeviceId = deviceId,
                Status = FieldDeviceStatus.Pending,
                FirstSeenUtc = now,
                LastSeenUtc = now
            };
            _db.FieldDevices.Add(device);
        }

        device.LastSeenUtc = now;
        if (!string.IsNullOrWhiteSpace(deviceLabel))
        {
            device.DeviceLabel = deviceLabel.Trim();
        }

        if (!string.IsNullOrWhiteSpace(actor))
        {
            device.LastActor = actor;
        }

        if (pull)
        {
            device.LastPullUtc = now;
        }

        if (push)
        {
            device.LastPushUtc = now;
        }

        await _db.SaveChangesAsync(cancellationToken);

        if (requireAuthorized)
        {
            EnsureDeviceAuthorized(device);
        }

        return device;
    }

    private static void EnsureDeviceAuthorized(FieldDevice device)
    {
        if (device.Status == FieldDeviceStatus.Blocked)
        {
            throw new InvalidOperationException(
                "This tablet was kicked out by an administrator. Ask the hospital admin to authorize it again.");
        }

        if (device.Status != FieldDeviceStatus.Authorized)
        {
            throw new InvalidOperationException(
                "This tablet is waiting for administrator approval. Open Administration → Field devices on the hospital laptop and tap Authorize.");
        }
    }

    private static FieldDeviceDto ToDeviceDto(FieldDevice d, int receiptCount = 0)
        => new()
        {
            DeviceId = d.DeviceId,
            DeviceLabel = d.DeviceLabel,
            Status = d.Status.ToString(),
            FirstSeenUtc = d.FirstSeenUtc,
            LastSeenUtc = d.LastSeenUtc,
            LastPullUtc = d.LastPullUtc,
            LastPushUtc = d.LastPushUtc,
            LastActor = d.LastActor,
            ReceiptCount = receiptCount,
            AuthorizedAtUtc = d.AuthorizedAtUtc,
            AuthorizedBy = d.AuthorizedBy,
            BlockedAtUtc = d.BlockedAtUtc,
            BlockedBy = d.BlockedBy
        };

    private async Task<FieldSyncItemResultDto> UpsertPatientAsync(FieldPendingPatientDto pending, string deviceId, string? deviceLabel, string actor,
        bool alreadyTriaged, CancellationToken cancellationToken)
    {
        if (pending.ClientRecordId == Guid.Empty)
        {
            return Fail(pending.ClientRecordId, "ClientRecordId is required.");
        }

        var existing = await FindReceiptAsync(pending.ClientRecordId, cancellationToken);
        if (existing is not null)
        {
            return Ok(pending.ClientRecordId, existing.ServerId, existing.ClientNumber);
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Patient", pending, pending.CapturedAtUtc, async ct =>
        {
            if (await FindSamePatientAsync(pending, ct) is { } same)
            {
                // No second patient: the receipt makes this tablet's triage, results and so on land on the first one.
                return (same.Id, same.ClientNumber);
            }

            var patient = await _carePrograms.RegisterPatientAsync(new RegisterOutreachPatientRequest
            {
                CareProgramId = pending.CareProgramId,
                ProgramPatientIdCode = pending.ProgramPatientIdCode,
                ClientNumber = pending.ClientNumber,
                FullName = pending.FullName,
                Age = pending.Age,
                AgeUnit = pending.AgeUnit,
                Sex = pending.Sex,
                MaritalStatus = pending.MaritalStatus,
                Tribe = pending.Tribe,
                Religion = pending.Religion,
                Occupation = pending.Occupation,
                Education = pending.Education,
                MonthlyIncome = pending.MonthlyIncome,
                Address = pending.Address,
                PhoneNumber = pending.PhoneNumber,
                NotSameAs = await ServerIdsAsync(pending.NotSameAs, ct),
                FromTablet = true,
                AlreadyTriaged = alreadyTriaged
            }, createdBy, ct);

            StampCapture(patient, createdBy, pending.CapturedAtUtc);
            return (patient.Id, patient.ClientNumber);
        }, cancellationToken);
    }

    /// <summary>The registered patient that staff said this record belongs to, or null to register a new one.</summary>
    private async Task<Patient?> FindSamePatientAsync(FieldPendingPatientDto pending, CancellationToken cancellationToken)
    {
        var number = pending.SamePatientNumber?.Trim();
        if (string.IsNullOrEmpty(number))
        {
            return null;
        }

        var same = await _db.Patients.AsNoTracking()
            .FirstOrDefaultAsync(p => p.ClientNumber == number && !p.Archived, cancellationToken);
        // A patient registered on a laptop's own pages may not be in the cloud yet. The laptop sends the number
        // with the full details, so the patient is registered here under that same number.
        return same is null && string.IsNullOrWhiteSpace(pending.ClientNumber)
            ? throw new InvalidOperationException($"Patient {number} was not found. Send this registration again.")
            : same;
    }

    /// <summary>Turns tablet record ids into the patients they became on the server; server ids stay as they are.</summary>
    private async Task<List<Guid>> ServerIdsAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return ids;
        }

        var receipts = await _db.FieldSyncReceipts.AsNoTracking()
            .Where(r => ids.Contains(r.ClientRecordId))
            .Select(r => r.ServerId)
            .ToListAsync(cancellationToken);
        return [.. ids, .. receipts];
    }

    private async Task<FieldSyncItemResultDto> UpsertTriageAsync(FieldPendingTriageDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "triage", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Triage", pending, pending.CapturedAtUtc, async ct =>
        {
            var triage = await _triage.CreateAsync(new Triage
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                Diabetes = pending.Diabetes,
                Asthma = pending.Asthma,
                SickleCell = pending.SickleCell,
                Smoking = pending.Smoking,
                Weight = pending.Weight.HasValue ? (double?)pending.Weight.Value : null,
                Height = pending.Height.HasValue ? (double?)pending.Height.Value : null,
                Temperature = pending.Temperature.HasValue ? (double?)pending.Temperature.Value : null,
                SystolicBp = pending.SystolicBp,
                DiastolicBp = pending.DiastolicBp,
                PulseRate = pending.PulseRate,
                RespiratoryRate = pending.RespiratoryRate,
                CreatedBy = createdBy
            }, ct);

            StampCapture(triage, createdBy, pending.CapturedAtUtc);
            return (triage.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertLaboratoryAsync(FieldPendingLaboratoryDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "laboratory", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        if (string.IsNullOrWhiteSpace(pending.TestName))
        {
            return Fail(pending.ClientRecordId, "TestName is required.");
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Laboratory", pending, pending.CapturedAtUtc, async ct =>
        {
            var lab = await _laboratory.CreateAsync(new Laboratory
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                TestName = pending.TestName.Trim(),
                Result = pending.Result,
                Note = pending.Note,
                CreatedBy = createdBy
            }, ct);

            StampCapture(lab, createdBy, pending.CapturedAtUtc);
            return (lab.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertConsultationAsync(FieldPendingConsultationDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "consultation", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Consultation", pending, pending.CapturedAtUtc, async ct =>
        {
            var consult = await _consultation.CreateAsync(new Consultation
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                Diagnoses = pending.Diagnoses ?? [],
                Treatments = pending.Treatments ?? [],
                ServicesReferred = pending.ServicesReferred ?? [],
                Referred = pending.Referred,
                Prescriptions = pending.Prescriptions?.Select(p => new PharmacyPrescription
                {
                    Id = p.Id,
                    DrugCategory = p.DrugCategory,
                    DrugName = p.DrugName,
                    Dosage = p.Dosage,
                    Frequency = p.Frequency,
                    Duration = p.Duration,
                    QuantityPrescribed = p.Quantity
                }).ToList(),
                CreatedBy = createdBy
            }, ct);

            StampCapture(consult, createdBy, pending.CapturedAtUtc);
            foreach (var prescription in (consult.Prescriptions ?? []).Where(p => p.Status == DispensationStatus.PENDING))
            {
                StampCapture(prescription, createdBy, pending.CapturedAtUtc);
            }

            return (consult.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertPharmacyAsync(FieldPendingPharmacyDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "pharmacy", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        if (string.IsNullOrWhiteSpace(pending.DrugName))
        {
            return Fail(pending.ClientRecordId, "DrugName is required.");
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Pharmacy", pending, pending.CapturedAtUtc, async ct =>
        {
            var known = pending.PrescriptionId is { } id && pending.MarkDispensed
                ? await _db.PharmacyPrescriptions.FirstOrDefaultAsync(p => p.Id == id, ct)
                : null;
            if (known is { Archived: false, Status: DispensationStatus.PENDING } && known.PatientId == patientId)
            {
                await _pharmacy.DispenseBulkAsync(
                [
                    new PharmacyDispenseUpdateDto
                    {
                        Id = known.Id,
                        Status = DispensationStatus.DISPENSED,
                        Dispensed = true,
                        QuantityDispensed = pending.QuantityDispensed,
                        DaysSupplied = pending.DaysSupplied,
                        Substituted = pending.Substituted,
                        SubstituteDrug = pending.SubstituteDrug,
                        SubstituteDose = pending.SubstituteDose,
                        SubstituteReason = pending.SubstituteReason
                    }
                ], ct);
                known.DispensedBy = createdBy.Split('|')[0];
                known.DispensedDate = CaptureTime(pending.CapturedAtUtc) ?? known.DispensedDate;
                return (known.Id, (string?)null);
            }

            // Not here yet: the consultation is still on another tablet and will join this record by its id.
            // Already handled or withdrawn: the medicine was still handed out, so it is recorded on its own.
            var rx = await _pharmacy.CreateAsync(new PharmacyPrescription
            {
                Id = known is null && pending.PrescriptionId is { } newId && newId != Guid.Empty ? newId : Guid.NewGuid(),
                DispensationNote = known is null ? null : "Given on a tablet after this prescription had already been handled or withdrawn.",
                QuantityPrescribed = pending.QuantityPrescribed,
                Substituted = pending.Substituted,
                SubstituteDrug = pending.SubstituteDrug,
                SubstituteDose = pending.SubstituteDose,
                SubstituteReason = pending.SubstituteReason,
                PatientId = patientId,
                DrugCategory = pending.DrugCategory,
                DrugName = pending.DrugName.Trim(),
                Dosage = pending.Dosage,
                Frequency = pending.Frequency,
                Duration = pending.Duration,
                Dispensed = pending.MarkDispensed,
                Status = pending.MarkDispensed ? DispensationStatus.DISPENSED : DispensationStatus.PENDING,
                QuantityDispensed = pending.QuantityDispensed,
                DaysSupplied = pending.DaysSupplied,
                CreatedBy = createdBy
            }, ct);

            StampCapture(rx, createdBy, pending.CapturedAtUtc);
            if (rx.Status == DispensationStatus.DISPENSED)
            {
                rx.DispensedBy = createdBy.Split('|')[0];
                rx.DispensedDate = rx.CreatedDate;
            }

            return (rx.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertDentalAsync(FieldPendingDentalDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "dental", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Dental", pending, pending.CapturedAtUtc, async ct =>
        {
            var dental = await _dental.CreateAsync(new DentalConsultation
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                Diagnoses = pending.Diagnoses ?? [],
                Treatments = pending.Treatments ?? [],
                OthersDiagnosis = pending.OthersDiagnosis ?? [],
                OthersTreatment = pending.OthersTreatment ?? [],
                DispensedItems = pending.DispensedItems ?? [],
                ServicesReferred = pending.ServicesReferred ?? [],
                Referred = pending.Referred == true || (pending.ServicesReferred?.Count > 0),
                CreatedBy = createdBy
            }, ct);

            StampCapture(dental, createdBy, pending.CapturedAtUtc);
            return (dental.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertEyeAsync(FieldPendingEyeDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "eye clinic", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Eye", pending, pending.CapturedAtUtc, async ct =>
        {
            var eye = await _optometrist.CreateAsync(new Optometrist
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                VisualAcuityRight = pending.VisualAcuityRight,
                VisualAcuityLeft = pending.VisualAcuityLeft,
                Diagnoses = pending.Diagnoses ?? [],
                Treatments = pending.Treatments ?? [],
                Services = pending.Services ?? [],
                Medications = pending.Medications ?? [],
                GlassesDispensed = pending.GlassesDispensed,
                TonometryRight = pending.TonometryRight,
                TonometryLeft = pending.TonometryLeft,
                RecommendedSurgery = pending.RecommendedSurgery,
                SurgeryAccepted = pending.SurgeryAccepted,
                SurgeryRefusalReason = pending.SurgeryRefusalReason,
                Referred = pending.Referred,
                CreatedBy = createdBy
            }, ct);

            StampCapture(eye, createdBy, pending.CapturedAtUtc);
            return (eye.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertServiceAsync(FieldPendingServiceDto pending, AppModule station, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(deviceId, pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "this service", patientMap, cancellationToken);
        if (early is not null)
        {
            return early;
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Service", pending, pending.CapturedAtUtc, async ct =>
        {
            AuditEntity saved;
            Guid savedId;
            if (station == AppModule.Ancillary)
            {
                var given = ServiceForms.Clean(ServiceForms.Ancillary, pending.Answers, null, DateTime.UtcNow, out var problem);
                if (problem is not null)
                {
                    throw new InvalidOperationException(problem);
                }

                bool? Answer(string key) => given.TryGetValue(key, out var value) ? value == ServiceForms.Yes : null;
                var ancillary = await _ancillary.CreateAsync(new Ancillary
                {
                    PatientId = patientId,
                    CondomsDispensed = given.TryGetValue(ServiceForms.Condoms, out var condoms) ? int.Parse(condoms) : null,
                    DewormingGiven = Answer(ServiceForms.Dewormed),
                    NetDispensed = Answer(ServiceForms.NetGiven),
                    CreatedBy = createdBy
                }, ct);
                (saved, savedId) = (ancillary, ancillary.Id);

                // A net order this closed at the pharmacy carries the same name and time.
                if (await _db.PharmacyPrescriptions.FirstOrDefaultAsync(p => p.AncillaryId == ancillary.Id, ct) is { } order)
                {
                    order.DispensedBy = createdBy.Split('|')[0];
                    order.DispensedDate = CaptureTime(pending.CapturedAtUtc) ?? order.DispensedDate;
                }
            }
            else
            {
                var record = await _services.CreateAsync(new ServiceRecord
                {
                    PatientId = patientId,
                    Module = station,
                    Answers = pending.Answers,
                    CreatedBy = createdBy
                }, ct);
                (saved, savedId) = (record, record.Id);
            }

            StampCapture(saved, createdBy, pending.CapturedAtUtc);
            return (savedId, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertSecondaryAsync(FieldPendingSecondaryDto pending, string deviceId, string? deviceLabel, string actor,
        Guid userId,
        bool isSystemAdmin,
        CancellationToken cancellationToken)
    {
        if (pending.ClientRecordId == Guid.Empty)
        {
            return Fail(pending.ClientRecordId, "ClientRecordId is required.");
        }

        var existing = await FindReceiptAsync(pending.ClientRecordId, cancellationToken);
        if (existing is not null)
        {
            return Ok(pending.ClientRecordId, existing.ServerId, existing.ClientNumber);
        }

        if (pending.CareProgramId == Guid.Empty)
        {
            return Fail(pending.ClientRecordId, "CareProgramId is required.");
        }

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Secondary", pending, pending.CapturedAtUtc, async ct =>
        {
            var reg = await _secondary.RegisterAsync(new RegisterSecondaryOutreachRequest
            {
                CareProgramId = pending.CareProgramId,
                ProgramPatientIdCode = pending.ProgramPatientIdCode,
                RegistrationCode = pending.RegistrationCode,
                FullName = pending.FullName,
                Age = pending.Age,
                Sex = pending.Sex,
                Status = string.IsNullOrWhiteSpace(pending.Status) ? "Dewormed" : pending.Status
            }, userId, isSystemAdmin, createdBy, ct);

            var entity = await _db.SecondaryOutreachRegistrations.FindAsync([reg.Id], ct);
            if (entity is not null)
            {
                StampCapture(entity, createdBy, pending.CapturedAtUtc);
            }

            return (reg.Id, reg.RegistrationCode);
        }, cancellationToken);
    }

    /// <summary>
    /// Saves a visit from the outreach computer's own pages as it stands there: a new one keeps its id,
    /// and one the cloud already has is brought up to date. Sending it twice therefore changes nothing.
    /// </summary>
    private async Task<FieldSyncItemResultDto> UpsertVisitAsync(FieldPendingVisitDto pending, string actor, Guid userId,
        Dictionary<Guid, Guid> patientMap, CancellationToken cancellationToken)
    {
        if (pending.ClientRecordId == Guid.Empty || pending.RecordId == Guid.Empty)
        {
            return Fail(pending.ClientRecordId, "ClientRecordId is required.");
        }

        if (!_drugs.Applies)
        {
            return Fail(pending.ClientRecordId, "Visits typed on an outreach computer are not accepted here.");
        }

        if (await ResolvePatientIdAsync(null, pending.ClientPatientRecordId, patientMap, cancellationToken) is not { } patientId)
        {
            return Fail(pending.ClientRecordId, "The patient has to be uploaded before this visit.");
        }

        var cloudIds = new Dictionary<Guid, Guid>();
        foreach (var id in pending.TabletRecordIds.Distinct())
        {
            if (await FindReceiptAsync(id, cancellationToken) is not { } receipt)
            {
                return Fail(pending.ClientRecordId, "The tablet's part of this visit has to be uploaded first.");
            }

            cloudIds[id] = receipt.ServerId;
        }

        Guid CloudId(Guid id) => cloudIds.GetValueOrDefault(id, id);
        var recordId = CloudId(pending.RecordId);
        try
        {
            return pending.Kind switch
            {
                nameof(Triage) => await PutAsync(_db.Triages, [AppModule.Triage], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(Laboratory) => await PutAsync(_db.Laboratories, [AppModule.Laboratory], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(Consultation) => await PutAsync(_db.Consultations, [AppModule.Consultations], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(DentalConsultation) => await PutAsync(_db.DentalConsultations, [AppModule.Dental], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(Optometrist) => await PutAsync(_db.Optometrists, [AppModule.Optometrists, AppModule.Ophthalmologists], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(Ophthalmologist) => await PutAsync(_db.Ophthalmologists, [AppModule.Ophthalmologists, AppModule.Optometrists], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(Ancillary) => await PutAsync(_db.Ancillaries, [AppModule.Ancillary], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(ServiceRecord) => await PutAsync(_db.ServiceRecords, [Read<ServiceRecord>().Module], x => x.Id = recordId, x => x.PatientId = patientId),
                nameof(PharmacyPrescription) => await PutAsync(_db.PharmacyPrescriptions, [AppModule.Pharmacy, AppModule.Consultations], x => x.Id = recordId, x =>
                {
                    x.PatientId = patientId;
                    x.ConsultationId = x.ConsultationId is { } c ? CloudId(c) : null;
                    x.AncillaryId = x.AncillaryId is { } a ? CloudId(a) : null;
                }),
                _ => Fail(pending.ClientRecordId, "This kind of visit is not known here.")
            };
        }
        catch (Exception ex)
        {
            return Fail(pending.ClientRecordId, ex.Message);
        }

        T Read<T>() => pending.Record.Deserialize<T>(CloudQueue.Json) ?? throw new InvalidOperationException("The visit is empty.");

        async Task<FieldSyncItemResultDto> PutAsync<T>(DbSet<T> records, AppModule[] modules, Action<T> setId, Action<T> link)
            where T : AuditEntity
        {
            if (await RefusalAsync(pending.ClientRecordId, pending.CapturedBy, userId, cancellationToken, modules) is { } refused)
            {
                return refused;
            }

            var incoming = Read<T>();
            setId(incoming);
            link(incoming);
            var by = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), CloudQueue.ComputerDeviceId);
            incoming.CreatedBy = incoming.CreatedBy?.Split('|') is [_, var device] ? $"{by.Split('|')[0]}|{device}" : by;
            incoming.CreatedDate = CaptureTime(incoming.CreatedDate ?? default) ?? DateTime.UtcNow;
            incoming.UpdatedBy = await CapturedByAsync(incoming.UpdatedBy?.Split('|')[0], actor, cancellationToken);
            incoming.UpdatedDate = CaptureTime(incoming.UpdatedDate ?? default) ?? DateTime.UtcNow;

            var given = incoming as PharmacyPrescription;
            var giver = given is { Status: DispensationStatus.DISPENSED }
                ? await CapturedByAsync(given.DispensedBy?.Split('|')[0], actor, cancellationToken)
                : null;
            var givenAt = giver is null ? null : CaptureTime(given!.DispensedDate ?? default) ?? incoming.UpdatedDate;
            _db.StockUsedAtUtc = givenAt ?? incoming.CreatedDate;

            await _db.ExecuteAtomicAsync(async ct =>
            {
                var saved = await records.FindAsync([recordId], ct);
                if (saved is null && incoming.Archived)
                {
                    return true;
                }

                if (saved is null)
                {
                    records.Add(saved = incoming);
                }
                else
                {
                    CopyRecord(incoming, saved);
                }

                await _db.SaveChangesAsync(ct);
                if (saved is PharmacyPrescription prescription && giver is not null)
                {
                    // Saving puts the signed-in uploader's name on it; the pharmacist's belongs there.
                    prescription.DispensedBy = giver;
                    prescription.DispensedDate = givenAt;
                    await _db.SaveChangesAsync(ct);
                }

                // The patient no longer waits here, unless there is still medicine to collect.
                if (!saved.Archived && (given is null || (giver is not null && !await _pharmacy.HasPendingAsync(patientId, ct))))
                {
                    await _referrals.CompleteActiveForPatientModuleAsync(patientId, modules[0], incoming.UpdatedBy!, ct);
                }

                return true;
            }, cancellationToken);
            return Ok(pending.ClientRecordId, recordId);
        }
    }

    private static void CopyRecord<T>(T from, T to)
    {
        foreach (var property in typeof(T).GetProperties().Where(p => p.CanWrite && p.Name != nameof(Triage.Patient)))
        {
            property.SetValue(to, property.GetValue(from));
        }
    }

    /// <summary>
    /// Shared checks for encounters: required id, already-synced receipt, and resolving the patient.
    /// Returns a result to send back immediately, or the server patient id to continue with.
    /// </summary>
    private async Task<(FieldSyncItemResultDto? Early, Guid PatientId)> PrepareEncounterAsync(
        string deviceId,
        Guid clientRecordId,
        Guid? serverPatientId,
        Guid? clientPatientRecordId,
        string stationLabel,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        if (clientRecordId == Guid.Empty)
        {
            return (Fail(clientRecordId, "ClientRecordId is required."), Guid.Empty);
        }

        var existing = await FindReceiptAsync(clientRecordId, cancellationToken);
        if (existing is not null)
        {
            return (Ok(clientRecordId, existing.ServerId), Guid.Empty);
        }

        var patientId = await ResolvePatientIdAsync(serverPatientId, clientPatientRecordId, patientMap, cancellationToken);
        if (patientId is null)
        {
            return (Fail(clientRecordId, $"Patient must be synced before {stationLabel}."), Guid.Empty);
        }

        // A tablet sends the server's own id as the patient record when no tablet registered this patient.
        if (_deployment.EnableCloudUpload && clientPatientRecordId == patientId)
        {
            await QueuePatientForCloudAsync(patientId.Value, deviceId, cancellationToken);
        }

        return (null, patientId.Value);
    }

    /// <summary>
    /// A patient registered on the laptop's own pages may not be queued for the cloud. Once a tablet records a visit for one,
    /// the patient has to go up first or that visit could never be uploaded. Saved together with the visit.
    /// </summary>
    private async Task QueuePatientForCloudAsync(Guid patientId, string deviceId, CancellationToken cancellationToken)
    {
        if (await _db.Patients.AsNoTracking().FirstOrDefaultAsync(p => p.Id == patientId, cancellationToken) is { } patient)
        {
            await CloudQueue.AddPatientAsync(_db, patient, deviceId, cancellationToken);
        }
    }

    /// <summary>
    /// Creates the record and its sync receipt in one transaction, so a retry after a failure
    /// can never create a second copy of the same tablet record. On a LAN server, also queues
    /// the raw tablet payload for later upload to the cloud.
    /// </summary>
    private async Task<FieldSyncItemResultDto> SaveWithReceiptAsync(
        Guid clientRecordId,
        string deviceId,
        string? deviceLabel,
        string recordType,
        object payload,
        DateTime capturedAtUtc,
        Func<CancellationToken, Task<(Guid ServerId, string? ClientNumber)>> create,
        CancellationToken cancellationToken)
    {
        try
        {
            _db.StockUsedAtUtc = CaptureTime(capturedAtUtc);
            var (serverId, clientNumber) = await _db.ExecuteAtomicAsync(async ct =>
            {
                var created = await create(ct);
                _db.FieldSyncReceipts.Add(new FieldSyncReceipt
                {
                    ClientRecordId = clientRecordId,
                    DeviceId = deviceId,
                    RecordType = recordType,
                    ServerId = created.ServerId,
                    ClientNumber = created.ClientNumber,
                    SyncedAtUtc = DateTime.UtcNow
                });

                if (_deployment.EnableCloudUpload)
                {
                    _db.FieldForwardOutboxes.Add(new FieldForwardOutbox
                    {
                        ClientRecordId = clientRecordId,
                        RecordType = recordType,
                        DeviceId = deviceId,
                        DeviceLabel = string.IsNullOrWhiteSpace(deviceLabel) ? null : deviceLabel.Trim(),
                        PayloadJson = JsonSerializer.Serialize(payload, CloudQueue.Json),
                        ClientNumber = created.ClientNumber,
                        LanServerId = created.ServerId,
                        Status = FieldForwardStatuses.Pending,
                        CapturedAtUtc = capturedAtUtc == default ? DateTime.UtcNow : capturedAtUtc,
                        QueuedAtUtc = DateTime.UtcNow
                    });
                }

                await _db.SaveChangesAsync(ct);
                return created;
            }, cancellationToken);

            return Ok(clientRecordId, serverId, clientNumber);
        }
        catch (PossibleDuplicateException ex)
        {
            var held = Fail(clientRecordId, ex.Message);
            held.PossibleMatches = ex.Matches;
            return held;
        }
        catch (Exception ex)
        {
            return Fail(clientRecordId, ex.Message);
        }
    }

    private static string CreatedBy(string actor, string deviceId) => $"{actor}|field:{deviceId}";

    private Dictionary<string, HashSet<AppModule>>? _staffModules;

    /// <summary>
    /// Checks that the record belongs to someone's job: the person signed in on the tablet or, on a shared tablet,
    /// the colleague who captured it. Returns null when it may be saved. A refused record stays on the tablet.
    /// </summary>
    private async Task<FieldSyncItemResultDto?> RefusalAsync(
        Guid clientRecordId, string? capturedBy, Guid userId, CancellationToken cancellationToken, params AppModule[] anyOf)
    {
        if (_staffModules is null)
        {
            var tenantId = _tenant.TenantId;
            var staff = await _db.Users.AsNoTracking()
                .Include(u => u.Role).ThenInclude(r => r!.ModuleAccess)
                .Include(u => u.ModuleAccess)
                .Where(u => u.TenantId == tenantId && !u.Archived)
                .ToListAsync(cancellationToken);
            _staffModules = new(StringComparer.OrdinalIgnoreCase);
            foreach (var user in staff)
            {
                _staffModules[user.UserName] = UserModuleResolver.Resolve(user).ToHashSet();
                _staffModules[user.Id.ToString()] = _staffModules[user.UserName];
            }
        }

        bool Holds(string? who) => !string.IsNullOrWhiteSpace(who)
            && _staffModules.TryGetValue(who.Trim(), out var held) && anyOf.Any(held.Contains);

        if (Holds(userId.ToString()) || Holds(capturedBy)
            || await FindReceiptAsync(clientRecordId, cancellationToken) is not null)
        {
            return null;
        }

        var station = AppModuleCatalog.DisplayName(anyOf[0]);
        return Fail(clientRecordId, $"This account is not allowed to save {station} records. "
            + $"Sign in with an account that has {station}, then send it again.");
    }

    /// <summary>
    /// A shared tablet may sync one person's work while someone else is signed in,
    /// so credit goes to whoever captured it, provided they belong to this organization.
    /// </summary>
    private async Task<string> CapturedByAsync(string? capturedBy, string syncedBy, CancellationToken cancellationToken)
    {
        var name = capturedBy?.Trim();
        var tenantId = _tenant.TenantId;
        return !string.IsNullOrEmpty(name)
               && await _db.Users.AnyAsync(u => u.TenantId == tenantId && u.UserName == name, cancellationToken)
            ? name
            : syncedBy;
    }

    /// <summary>Records who captured the item on which tablet, and when it was captured rather than when it synced.</summary>
    private static void StampCapture(AuditEntity entity, string createdBy, DateTime capturedAtUtc)
    {
        entity.CreatedBy = createdBy;
        entity.CreatedDate = CaptureTime(capturedAtUtc) ?? entity.CreatedDate;
    }

    /// <summary>The tablet's own time for a record, or null when its clock was clearly wrong.</summary>
    private static DateTime? CaptureTime(DateTime capturedAtUtc)
    {
        if (capturedAtUtc == default)
        {
            return null;
        }

        var captured = capturedAtUtc.Kind == DateTimeKind.Local
            ? capturedAtUtc.ToUniversalTime()
            : DateTime.SpecifyKind(capturedAtUtc, DateTimeKind.Utc);
        var now = DateTime.UtcNow;
        return captured <= now + MaxClockAhead && captured >= now - MaxCaptureAge ? captured : null;
    }

    private async Task<Guid?> ResolvePatientIdAsync(
        Guid? serverPatientId,
        Guid? clientPatientRecordId,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        if (serverPatientId.HasValue)
        {
            return serverPatientId;
        }

        if (clientPatientRecordId.HasValue)
        {
            if (patientMap.TryGetValue(clientPatientRecordId.Value, out var mapped))
            {
                return mapped;
            }

            var receipt = await FindReceiptAsync(clientPatientRecordId.Value, cancellationToken);
            return receipt?.ServerId;
        }

        return null;
    }

    private Task<FieldSyncReceipt?> FindReceiptAsync(Guid clientRecordId, CancellationToken cancellationToken)
        => _db.FieldSyncReceipts.AsNoTracking()
            .FirstOrDefaultAsync(x => x.ClientRecordId == clientRecordId, cancellationToken);

    private static FieldSyncItemResultDto Ok(Guid clientRecordId, Guid serverId, string? clientNumber = null)
        => new()
        {
            ClientRecordId = clientRecordId,
            Success = true,
            ServerId = serverId,
            ClientNumber = clientNumber
        };

    private static FieldSyncItemResultDto Fail(Guid clientRecordId, string error)
        => new()
        {
            ClientRecordId = clientRecordId,
            Success = false,
            Error = error
        };
}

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

    private static readonly JsonSerializerOptions OutboxJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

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
        IOutreachStockService stock)
    {
        _stock = stock;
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

        return new FieldSyncPullDto
        {
            ServerTimeUtc = DateTime.UtcNow,
            OutreachModuleEnabled = status.OutreachModuleEnabled,
            IsOutreachMode = status.IsOutreachMode,
            ActivePrimaryProgram = status.ActiveProgram,
            StockLevels = await _stock.GetLevelsAsync(cancellationToken: cancellationToken),
            ActiveSecondaryPrograms = status.ActiveSecondaryPrograms,
            FacilityName = facility ?? "MedReach",
            Catalog = FieldCatalogBuilder.Build()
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
            var item = await UpsertPatientAsync(pending, deviceId, deviceLabel, actor, cancellationToken);
            result.Patients.Add(item);
            if (item.Success && item.ServerId.HasValue)
            {
                patientMap[pending.ClientRecordId] = item.ServerId.Value;
            }
        }

        foreach (var pending in request.Triages)
        {
            result.Triages.Add(await UpsertTriageAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Laboratories)
        {
            result.Laboratories.Add(await UpsertLaboratoryAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Consultations)
        {
            result.Consultations.Add(await UpsertConsultationAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Pharmacies)
        {
            result.Pharmacies.Add(await UpsertPharmacyAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Dentals)
        {
            result.Dentals.Add(await UpsertDentalAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Eyes)
        {
            result.Eyes.Add(await UpsertEyeAsync(pending, deviceId, deviceLabel, actor, patientMap, cancellationToken));
        }

        foreach (var pending in request.Secondaries)
        {
            result.Secondaries.Add(await UpsertSecondaryAsync(pending, deviceId, deviceLabel, actor, userId, isSystemAdmin, cancellationToken));
        }

        var all = result.Patients
            .Concat(result.Triages)
            .Concat(result.Laboratories)
            .Concat(result.Consultations)
            .Concat(result.Pharmacies)
            .Concat(result.Dentals)
            .Concat(result.Eyes)
            .Concat(result.Secondaries)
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

        var createdBy = CreatedBy(await CapturedByAsync(pending.CapturedBy, actor, cancellationToken), deviceId);
        return await SaveWithReceiptAsync(pending.ClientRecordId, deviceId, deviceLabel, "Patient", pending, pending.CapturedAtUtc, async ct =>
        {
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
                Address = pending.Address,
                PhoneNumber = pending.PhoneNumber
            }, createdBy, ct);

            StampCapture(patient, createdBy, pending.CapturedAtUtc);
            return (patient.Id, patient.ClientNumber);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertTriageAsync(FieldPendingTriageDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "triage", patientMap, cancellationToken);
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
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "laboratory", patientMap, cancellationToken);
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
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "consultation", patientMap, cancellationToken);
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
                CreatedBy = createdBy
            }, ct);

            StampCapture(consult, createdBy, pending.CapturedAtUtc);
            return (consult.Id, (string?)null);
        }, cancellationToken);
    }

    private async Task<FieldSyncItemResultDto> UpsertPharmacyAsync(FieldPendingPharmacyDto pending, string deviceId, string? deviceLabel, string actor,
        Dictionary<Guid, Guid> patientMap,
        CancellationToken cancellationToken)
    {
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "pharmacy", patientMap, cancellationToken);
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
            var rx = await _pharmacy.CreateAsync(new PharmacyPrescription
            {
                Id = Guid.NewGuid(),
                PatientId = patientId,
                DrugCategory = pending.DrugCategory,
                DrugName = pending.DrugName.Trim(),
                Dosage = pending.Dosage,
                Frequency = pending.Frequency,
                Duration = pending.Duration,
                Dispensed = pending.MarkDispensed,
                Status = pending.MarkDispensed ? DispensationStatus.DISPENSED : DispensationStatus.PENDING,
                QuantityDispensed = pending.QuantityDispensed,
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
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "dental", patientMap, cancellationToken);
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
        var (early, patientId) = await PrepareEncounterAsync(pending.ClientRecordId, pending.ServerPatientId, pending.ClientPatientRecordId, "eye clinic", patientMap, cancellationToken);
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
                Referred = pending.Referred,
                CreatedBy = createdBy
            }, ct);

            StampCapture(eye, createdBy, pending.CapturedAtUtc);
            return (eye.Id, (string?)null);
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
    /// Shared checks for encounters: required id, already-synced receipt, and resolving the patient.
    /// Returns a result to send back immediately, or the server patient id to continue with.
    /// </summary>
    private async Task<(FieldSyncItemResultDto? Early, Guid PatientId)> PrepareEncounterAsync(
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
        return patientId.HasValue
            ? (null, patientId.Value)
            : (Fail(clientRecordId, $"Patient must be synced before {stationLabel}."), Guid.Empty);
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
                        PayloadJson = JsonSerializer.Serialize(payload, OutboxJson),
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
        catch (Exception ex)
        {
            return Fail(clientRecordId, ex.Message);
        }
    }

    private static string CreatedBy(string actor, string deviceId) => $"{actor}|field:{deviceId}";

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

        if (capturedAtUtc == default)
        {
            return;
        }

        var captured = capturedAtUtc.Kind == DateTimeKind.Local
            ? capturedAtUtc.ToUniversalTime()
            : DateTime.SpecifyKind(capturedAtUtc, DateTimeKind.Utc);
        var now = DateTime.UtcNow;
        if (captured <= now + MaxClockAhead && captured >= now - MaxCaptureAge)
        {
            entity.CreatedDate = captured;
        }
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

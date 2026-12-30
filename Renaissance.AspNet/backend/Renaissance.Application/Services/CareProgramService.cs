using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public partial class CareProgramService : ICareProgramService
{
    /// <summary>Maximum printable queue tags per care program.</summary>
    public const int MaxQueueTags = 500;

    /// <summary>MedReach: the most cards one outreach can have. They are made a sheet at a time, when they are printed.</summary>
    public const int MaxMedReachCards = 500_000;

    private int CardLimit => RunsManyProgrammes ? MaxMedReachCards : MaxQueueTags;

    private readonly IApplicationDbContext _db;
    private readonly IOutreachModeService _outreach;
    private readonly ITenantContext _tenant;
    private readonly IClientNumberGenerator _numbers;
    private readonly IReferralService _referrals;
    private readonly DeploymentOptions _deployment;

    public CareProgramService(
        IApplicationDbContext db,
        IOutreachModeService outreach,
        ITenantContext tenant,
        IClientNumberGenerator numbers,
        IReferralService referrals,
        IOptions<DeploymentOptions> deployment)
    {
        _deployment = deployment.Value;
        _referrals = referrals;
        _db = db;
        _outreach = outreach;
        _tenant = tenant;
        _numbers = numbers;
    }

    /// <summary>
    /// The signed-in organization's programs. There is no global query filter, so program lookups must start here.
    /// </summary>
    private IQueryable<CareProgram> TenantPrograms()
    {
        var tenantId = _tenant.RequireTenantId();
        return _db.CarePrograms.Where(p => !p.Archived && p.TenantId == tenantId);
    }

    public async Task<List<CareProgramDto>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        var tenantId = _tenant.RequireTenantId();
        var programs = await _db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived && p.TenantId == tenantId)
            .OrderByDescending(p => p.CreatedDate)
            .ToListAsync(cancellationToken);

        var result = new List<CareProgramDto>();
        foreach (var program in programs)
        {
            result.Add(await ToDtoAsync(program, cancellationToken));
        }

        return result;
    }

    public async Task<CareProgramDto?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var program = await TenantPrograms().AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

        return program is null ? null : await ToDtoAsync(program, cancellationToken);
    }

    public async Task<CareProgramDto> CreateAsync(SaveCareProgramRequest request, string actor, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        EnsureTypeAllowed(request.ProgramType);
        if (!(request.Draft && request.Guided))
        {
            EnsureLocation(request.ProgramType, request.TargetCommunity);
        }

        await EnsureCodeFreeAsync(request.ProgramType, request.OutreachCode, null, cancellationToken);

        var program = new CareProgram
        {
            Id = Guid.NewGuid(),
            TenantId = _tenant.RequireTenantId(),
            Name = request.Name.Trim(),
            StartDate = request.StartDate.Date,
            EndDate = request.EndDate.Date,
            TargetAudience = TrimOrNull(request.TargetAudience),
            TargetAgeGroup = TrimOrNull(request.TargetAgeGroup),
            TargetCommunity = TrimOrNull(request.TargetCommunity),
            TargetedTreatment = TrimOrNull(request.TargetedTreatment),
            Status = CareProgramStatus.Draft,
            ProgramType = request.ProgramType,
            LinkedClinicalModule = request.ProgramType == CareProgramType.Secondary
                ? request.LinkedClinicalModule
                : null,
            PatientIdMode = request.PatientIdMode,
            OutreachCode = NormalizeOutreachCode(request.OutreachCode),
            SerialPadding = request.SerialPadding is >= 1 and <= 8 ? request.SerialPadding : 4,
            SerialStartNumber = request.SerialStartNumber > 0 ? request.SerialStartNumber : 1,
            BatchSize = request.PatientIdMode == PatientIdMode.PreGenerated ? request.BatchSize : null,
            NextSerialNumber = request.SerialStartNumber > 0 ? request.SerialStartNumber : 1,
            SetupStep = request.Guided && RunsManyProgrammes && request.ProgramType != CareProgramType.Secondary ? 1 : 0
        };

        AuditHelper.SetCreated(program, actor);
        _db.CarePrograms.Add(program);
        await _db.SaveChangesAsync(cancellationToken);

        if (program.PatientIdMode == PatientIdMode.PreGenerated && program.BatchSize is > 0)
        {
            await GenerateIdsInternalAsync(program, Math.Min(program.BatchSize.Value, MaxQueueTags), actor, cancellationToken);
        }

        return await ToDtoAsync(program, cancellationToken);
    }

    public async Task<CareProgramDto?> UpdateAsync(Guid id, SaveCareProgramRequest request, string actor, CancellationToken cancellationToken = default)
    {
        ValidateRequest(request);
        EnsureTypeAllowed(request.ProgramType);
        await EnsureCodeFreeAsync(request.ProgramType, request.OutreachCode, id, cancellationToken);

        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return null;
        }

        if (program.Status == CareProgramStatus.Active)
        {
            throw new InvalidOperationException("End the active program before editing its configuration.");
        }

        if (!request.Draft || program.SetupStep == 0)
        {
            EnsureLocation(request.ProgramType, request.TargetCommunity);
        }

        if (program.StartDate.Date != request.StartDate.Date || program.EndDate.Date != request.EndDate.Date)
        {
            await MoveStockPlansAsync(program, request.StartDate.Date, request.EndDate.Date, cancellationToken);
        }

        program.Name = request.Name.Trim();
        program.StartDate = request.StartDate.Date;
        program.EndDate = request.EndDate.Date;
        program.TargetAudience = TrimOrNull(request.TargetAudience);
        program.TargetAgeGroup = TrimOrNull(request.TargetAgeGroup);
        program.TargetCommunity = TrimOrNull(request.TargetCommunity);
        program.TargetedTreatment = TrimOrNull(request.TargetedTreatment);
        program.ProgramType = request.ProgramType;
        program.LinkedClinicalModule = request.ProgramType == CareProgramType.Secondary
            ? request.LinkedClinicalModule
            : null;
        program.PatientIdMode = request.PatientIdMode;
        program.OutreachCode = NormalizeOutreachCode(request.OutreachCode);
        program.SerialPadding = request.SerialPadding is >= 1 and <= 8 ? request.SerialPadding : 4;
        program.SerialStartNumber = request.SerialStartNumber > 0 ? request.SerialStartNumber : 1;
        program.BatchSize = request.PatientIdMode == PatientIdMode.PreGenerated ? request.BatchSize : null;
        AuditHelper.SetUpdated(program, actor);

        await _db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(program, cancellationToken);
    }

    /// <summary>Items planned by day follow the outreach to its new dates.</summary>
    private async Task MoveStockPlansAsync(CareProgram program, DateTime start, DateTime end, CancellationToken cancellationToken)
    {
        var items = await _db.OutreachStockItems.Include(i => i.Days)
            .Where(i => i.CareProgramId == program.Id && !i.Archived && i.Days.Any())
            .ToListAsync(cancellationToken);
        var before = DaySplit.Dates(program.StartDate, program.EndDate);
        var after = DaySplit.Dates(start, end);
        var open = DaySplit.OpenDates(start, end, NigeriaTime.Today);
        foreach (var item in items)
        {
            if (before.Count == after.Count)
            {
                StockPlan.Set(item, after, before.Select(d => item.Days.FirstOrDefault(x => x.Date.Date == d)?.Quantity ?? 0).ToList());
            }
            else if (open.Count > 0)
            {
                StockPlan.Share(item, after, NigeriaTime.Today, DaySplit.Even(item.QuantityOnHand, open.Count));
            }
        }
    }

    public async Task<bool> DeleteAsync(Guid id, string actor, CancellationToken cancellationToken = default)
    {
        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return false;
        }

        if (program.Status == CareProgramStatus.Active)
        {
            throw new InvalidOperationException("End the active program before deleting it.");
        }

        AuditHelper.SoftDelete(program, actor);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<CareProgramDto?> ActivateAsync(Guid id, string actor, CancellationToken cancellationToken = default)
    {
        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return null;
        }

        if (!await _outreach.IsOutreachModuleEnabledAsync(cancellationToken))
        {
            throw new InvalidOperationException("Outreach module is disabled by Super Admin.");
        }

        if (program.SetupStep is > 0 and < CareProgram.SetupComplete)
        {
            throw new InvalidOperationException("Finish setting up this outreach before you start it.");
        }

        if (program.EndDate.Date < DateTime.UtcNow.Date)
        {
            throw new InvalidOperationException("Cannot activate a program that has already ended.");
        }

        var activePrograms = await TenantPrograms()
            .Where(p => p.Status == CareProgramStatus.Active
                && p.Id != id
                && p.ProgramType == program.ProgramType)
            .ToListAsync(cancellationToken);

        // Any number of HIM and VF+ outreaches run together, and so do secondary programs.
        // Everywhere else, starting a primary program ends the one that was running.
        if (RunsManyProgrammes)
        {
            EnsureLocation(program.ProgramType, program.TargetCommunity);
            await EnsureCodeFreeAsync(program.ProgramType, program.OutreachCode, id, cancellationToken);
        }
        else if (program.ProgramType != CareProgramType.Secondary)
        {
            foreach (var active in activePrograms)
            {
                active.Status = CareProgramStatus.Ended;
                AuditHelper.SetUpdated(active, actor);
            }
        }

        program.Status = CareProgramStatus.Active;
        AuditHelper.SetUpdated(program, actor);
        await _db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(program, cancellationToken);
    }

    public async Task<CareProgramDto?> EndAsync(Guid id, string actor, CancellationToken cancellationToken = default)
    {
        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return null;
        }

        program.Status = CareProgramStatus.Ended;
        AuditHelper.SetUpdated(program, actor);
        await _db.SaveChangesAsync(cancellationToken);
        return await ToDtoAsync(program, cancellationToken);
    }

    public async Task<GenerateProgramIdsResult> GeneratePatientIdsAsync(
        Guid id,
        GenerateProgramIdsRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        if (request.Count is <= 0 or > MaxQueueTags)
        {
            throw new InvalidOperationException($"Count must be between 1 and {MaxQueueTags}.");
        }

        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken)
            ?? throw new InvalidOperationException("Care program not found.");

        if (program.PatientIdMode != PatientIdMode.PreGenerated)
        {
            throw new InvalidOperationException("Patient IDs can only be pre-generated for pre-generated ID mode.");
        }

        var existingTags = await _db.ProgramPatientIds.AsNoTracking()
            .CountAsync(x => x.CareProgramId == id && !x.Archived, cancellationToken);
        var limit = RunsManyProgrammes ? program.BatchSize ?? CardLimit : MaxQueueTags;
        var remaining = limit - existingTags;
        if (remaining <= 0)
        {
            throw new InvalidOperationException($"This program already has the maximum of {limit:N0} printable queue tags. Extra patients register without a card (auto ID continues from the last serial).");
        }

        var toGenerate = Math.Min(request.Count, remaining);
        var generated = await GenerateIdsInternalAsync(program, toGenerate, actor, cancellationToken);
        var available = await _db.ProgramPatientIds.AsNoTracking()
            .CountAsync(x => x.CareProgramId == id && !x.Archived && x.Status == ProgramPatientIdStatus.Available, cancellationToken);
        var totalTags = existingTags + generated;

        return new GenerateProgramIdsResult
        {
            Generated = generated,
            TotalAvailable = available,
            TotalPrintedTags = totalTags,
            MaxPrintedTags = limit
        };
    }

    public async Task<CareProgramDto?> SetupQueueTagsAsync(
        Guid id,
        SetupQueueTagsRequest request,
        string actor,
        CancellationToken cancellationToken = default)
    {
        var count = request.Count <= 0 ? MaxQueueTags : request.Count;
        if (count > MaxQueueTags)
        {
            throw new InvalidOperationException($"Queue tags are capped at {MaxQueueTags}.");
        }

        var program = await TenantPrograms().FirstOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (program is null)
        {
            return null;
        }

        if (program.ProgramType == CareProgramType.Secondary && program.LinkedClinicalModule.HasValue)
        {
            throw new InvalidOperationException("Queue tags are for registration programs, not clinic-linked secondary programs.");
        }

        program.PatientIdMode = PatientIdMode.PreGenerated;
        program.BatchSize = count;
        AuditHelper.SetUpdated(program, actor);
        await _db.SaveChangesAsync(cancellationToken);

        var existingTags = await _db.ProgramPatientIds.AsNoTracking()
            .CountAsync(x => x.CareProgramId == id && !x.Archived, cancellationToken);
        var remaining = Math.Min(count, MaxQueueTags) - existingTags;
        if (remaining > 0)
        {
            await GenerateIdsInternalAsync(program, remaining, actor, cancellationToken);
        }

        return await ToDtoAsync(program, cancellationToken);
    }

    public async Task<List<ProgramPatientIdDto>> GetPatientIdsAsync(
        Guid id,
        ProgramPatientIdStatus? status,
        int? sheet = null,
        CancellationToken cancellationToken = default)
    {
        if (!await TenantPrograms().AnyAsync(p => p.Id == id, cancellationToken))
        {
            return [];
        }

        var query = _db.ProgramPatientIds.AsNoTracking()
            .Where(x => x.CareProgramId == id && !x.Archived);

        if (status.HasValue)
        {
            query = query.Where(x => x.Status == status.Value);
        }

        query = query.OrderBy(x => x.SerialNumber);
        if (sheet is >= 1 and <= MaxMedReachCards)
        {
            query = query.Skip((sheet.Value - 1) * MaxQueueTags).Take(MaxQueueTags);
        }

        return await query
            .Select(x => new ProgramPatientIdDto
            {
                Id = x.Id,
                CareProgramId = x.CareProgramId,
                Code = x.Code,
                SerialNumber = x.SerialNumber,
                Status = x.Status,
                PatientId = x.PatientId,
                RegisteredAtUtc = x.RegisteredAtUtc
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<ValidateProgramIdResult> ValidatePatientIdAsync(
        ValidateProgramIdRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(request.Code);
        if (string.IsNullOrWhiteSpace(code))
        {
            return Invalid("Patient ID code is required.");
        }

        var tenantId = _tenant.RequireTenantId();
        var programIdRow = await _db.ProgramPatientIds.AsNoTracking()
            .Include(x => x.CareProgram)
            .FirstOrDefaultAsync(x => !x.Archived && x.Code == code && x.CareProgram!.TenantId == tenantId, cancellationToken);

        if (programIdRow is null)
        {
            return Invalid("ID not found. Check the card number.");
        }

        var program = programIdRow.CareProgram;
        if (program is null || program.Archived || program.Status != CareProgramStatus.Active)
        {
            return Invalid("This ID belongs to a program that is not currently active.");
        }

        if (program.PatientIdMode != PatientIdMode.PreGenerated)
        {
            return Invalid("This program uses auto serial IDs.");
        }

        return programIdRow.Status switch
        {
            ProgramPatientIdStatus.Registered => Invalid("This ID has already been registered."),
            ProgramPatientIdStatus.Voided => Invalid("This ID is no longer valid."),
            _ => new ValidateProgramIdResult
            {
                IsValid = true,
                ProgramPatientIdId = programIdRow.Id,
                CareProgramId = programIdRow.CareProgramId,
                ProgramName = program.Name,
                PatientIdCode = programIdRow.Code
            }
        };
    }

    public async Task<ResolveProgramIdResult> ResolvePatientIdAsync(
        ValidateProgramIdRequest request,
        CancellationToken cancellationToken = default)
    {
        var code = NormalizeCode(request.Code);
        if (string.IsNullOrWhiteSpace(code))
        {
            return new ResolveProgramIdResult { Found = false, Message = "Enter the card / patient ID number." };
        }

        var tenantId = _tenant.RequireTenantId();
        var programIdRow = await _db.ProgramPatientIds.AsNoTracking()
            .Include(x => x.CareProgram)
            .Include(x => x.Patient)
            .FirstOrDefaultAsync(x => !x.Archived && x.Code == code && x.CareProgram!.TenantId == tenantId, cancellationToken);

        if (programIdRow is not null)
        {
            var program = programIdRow.CareProgram;
            return new ResolveProgramIdResult
            {
                Found = true,
                CardCode = programIdRow.Code,
                PatientIdCode = programIdRow.Code,
                PatientId = programIdRow.PatientId,
                PatientName = programIdRow.Patient?.FullName,
                TagStatus = programIdRow.Status,
                CareProgramId = programIdRow.CareProgramId,
                ProgramName = program?.Name,
                Message = programIdRow.Status switch
                {
                    ProgramPatientIdStatus.Available => $"Card {programIdRow.Code} is unused — patient ID will be {programIdRow.Code} at registration.",
                    ProgramPatientIdStatus.Registered => $"Card {programIdRow.Code} → patient ID {programIdRow.Code}"
                        + (programIdRow.Patient is null ? string.Empty : $" ({programIdRow.Patient.FullName})"),
                    ProgramPatientIdStatus.Voided => $"Card {programIdRow.Code} is voided.",
                    _ => $"Card {programIdRow.Code}"
                }
            };
        }

        // Overflow / auto-serial patients: card number is the ClientNumber itself.
        var patient = await _db.Patients.AsNoTracking()
            .FirstOrDefaultAsync(p => !p.Archived && p.TenantId == tenantId && p.ClientNumber == code, cancellationToken);

        if (patient is not null)
        {
            return new ResolveProgramIdResult
            {
                Found = true,
                CardCode = code,
                PatientIdCode = patient.ClientNumber,
                PatientId = patient.Id,
                PatientName = patient.FullName,
                CareProgramId = patient.CareProgramId,
                Message = $"Patient ID {patient.ClientNumber} ({patient.FullName})"
            };
        }

        return new ResolveProgramIdResult
        {
            Found = false,
            Message = "No card or patient found for that number."
        };
    }

    public async Task<Patient> RegisterPatientAsync(RegisterOutreachPatientRequest request, string actor, CancellationToken cancellationToken = default)
    {
        // One registration at a time per organization, so simultaneous users never receive the same number or card.
        var patient = await _numbers.WithNumberLockAsync(ct => RegisterLockedAsync(request, actor, ct), cancellationToken);
        if (!request.AlreadyTriaged)
        {
            await _referrals.QueueForTriageAsync(patient, actor, cancellationToken);
        }

        return patient;
    }

    private async Task<Patient> RegisterLockedAsync(RegisterOutreachPatientRequest request, string actor, CancellationToken cancellationToken)
    {
        if (!await _outreach.IsOutreachModeAsync(cancellationToken))
        {
            throw new InvalidOperationException("Outreach mode is not active.");
        }

        var tenantId = _tenant.TenantId ?? Tenant.DefaultTenantId;
        var forwardedNumber = NormalizeCode(request.ClientNumber);
        var activeProgram = await FindRegistrationProgramAsync(request, forwardedNumber, tenantId, cancellationToken);

        if (_tenant.OutreachRestricted && !_tenant.AssignedProgramIds.Contains(activeProgram.Id))
        {
            throw new InvalidOperationException(
                $"You are not part of the outreach '{activeProgram.Name}'. Ask your administrator to add you to it.");
        }

        // Typed in here, the patient would never reach the outreach computer. What a tablet or that computer sends is kept.
        if (activeProgram.WorksOffline && !_deployment.EnableCloudUpload && !request.FromTablet)
        {
            throw new InvalidOperationException(
                $"{activeProgram.Name} is an offline outreach, so its patients are registered on the outreach computer. To register here, set it to Online under Care programs.");
        }

        if (PatientRegistrationCheck.AppliesTo(tenantId) && string.IsNullOrWhiteSpace(forwardedNumber))
        {
            if (!request.FromTablet)
            {
                PatientRegistrationCheck.RequireDetails(request.FullName, request.Sex, request.Age, request.AgeUnit);
            }

            await PatientRegistrationCheck.ThrowIfRegisteredAsync(_db, new Patient
            {
                TenantId = tenantId,
                CareProgramId = activeProgram.Id,
                FullName = request.FullName,
                Sex = request.Sex?.Trim() ?? string.Empty,
                Age = request.Age,
                AgeUnit = request.AgeUnit,
                PhoneNumber = request.PhoneNumber
            }, request.NotSameAs, cancellationToken);
        }

        string clientNumber;
        ProgramPatientId? reservedId = null;

        if (!string.IsNullOrWhiteSpace(forwardedNumber))
        {
            // LAN→cloud forward: keep the number the laptop already printed on the patient card.
            clientNumber = forwardedNumber;
            reservedId = await _db.ProgramPatientIds
                .FirstOrDefaultAsync(x => !x.Archived
                    && x.CareProgramId == activeProgram.Id
                    && x.Code == clientNumber, cancellationToken);

            if (reservedId is not null)
            {
                if (reservedId.Status == ProgramPatientIdStatus.Available)
                {
                    // mark registered below
                }
                else if (reservedId.PatientId.HasValue)
                {
                    throw new InvalidOperationException("Patient ID is already registered in the cloud.");
                }
                else
                {
                    throw new InvalidOperationException("Patient ID is not available for registration.");
                }
            }

            AdvanceSerialIfNeeded(activeProgram, clientNumber, actor);
        }
        else if (activeProgram.PatientIdMode == PatientIdMode.PreGenerated)
        {
            var code = NormalizeCode(request.ProgramPatientIdCode);
            if (!string.IsNullOrWhiteSpace(code))
            {
                reservedId = await _db.ProgramPatientIds
                    .FirstOrDefaultAsync(x => !x.Archived
                        && x.CareProgramId == activeProgram.Id
                        && x.Code == code, cancellationToken)
                    ?? throw new InvalidOperationException("Patient ID not found on a printed queue tag.");

                if (reservedId.Status != ProgramPatientIdStatus.Available)
                {
                    throw new InvalidOperationException("Patient ID is not available for registration.");
                }

                clientNumber = reservedId.Code;
            }
            else
            {
                // Overflow: no printed card — continue from last assigned serial (past the tag batch).
                clientNumber = await _numbers.NextForProgramAsync(activeProgram, cancellationToken);
                AuditHelper.SetUpdated(activeProgram, actor);
            }
        }
        else
        {
            clientNumber = await _numbers.NextForProgramAsync(activeProgram, cancellationToken);
            AuditHelper.SetUpdated(activeProgram, actor);
        }

        if (await _numbers.IsTakenAsync(clientNumber, reservedId?.Id, cancellationToken))
        {
            throw new InvalidOperationException("Patient ID already exists in the system.");
        }

        var patient = new Patient
        {
            Id = Guid.NewGuid(),
            TenantId = tenantId,
            ClientNumber = clientNumber,
            FullName = PatientRules.IsRealName(request.FullName) ? request.FullName.Trim() : $"Patient {clientNumber}",
            Age = request.Age,
            AgeUnit = request.AgeUnit?.Trim() ?? "Years",
            Sex = request.Sex?.Trim() ?? string.Empty,
            MaritalStatus = TrimOrNull(request.MaritalStatus),
            Tribe = TrimOrNull(request.Tribe),
            Religion = TrimOrNull(request.Religion),
            Occupation = TrimOrNull(request.Occupation),
            Education = TrimOrNull(request.Education),
            MonthlyIncome = PatientRules.Income(request.MonthlyIncome, request.Age, request.AgeUnit),
            Address = TrimOrNull(request.Address),
            PhoneNumber = TrimOrNull(request.PhoneNumber),
            CareProgramId = activeProgram.Id
        };

        AuditHelper.SetCreated(patient, actor);
        _db.Patients.Add(patient);

        if (reservedId is not null)
        {
            reservedId.Status = ProgramPatientIdStatus.Registered;
            reservedId.PatientId = patient.Id;
            reservedId.RegisteredAtUtc = DateTime.UtcNow;
            AuditHelper.SetUpdated(reservedId, actor);
        }

        if (_deployment.EnableCloudUpload && RunsManyProgrammes && !request.FromTablet)
        {
            await CloudQueue.AddPatientAsync(_db, patient, CloudQueue.ComputerDeviceId, cancellationToken);
        }

        await _db.SaveChangesAsync(cancellationToken);
        return patient;
    }

    /// <summary>The running programme a new patient goes into. HIM and VF+ may both be running.</summary>
    private async Task<CareProgram> FindRegistrationProgramAsync(
        RegisterOutreachPatientRequest request,
        string forwardedNumber,
        Guid tenantId,
        CancellationToken cancellationToken)
    {
        var running = await _db.CarePrograms
            .Where(p => !p.Archived
                && p.TenantId == tenantId
                && p.Status == CareProgramStatus.Active
                && p.ProgramType != CareProgramType.Secondary)
            .OrderByDescending(p => p.StartDate)
            .ToListAsync(cancellationToken);

        if (running.Count == 0)
        {
            throw new InvalidOperationException("No active primary care program.");
        }

        if (request.CareProgramId is { } wanted && running.FirstOrDefault(p => p.Id == wanted) is { } chosen)
        {
            return chosen;
        }

        // A field laptop holds its own copy of the outreach under a different id; its number carries the outreach code.
        // The longest code is tried first, because one code can begin with another.
        if (running.OrderByDescending(p => p.OutreachCode.Length)
                .FirstOrDefault(p => forwardedNumber.StartsWith($"{p.OutreachCode}-", StringComparison.OrdinalIgnoreCase)) is { } byCode)
        {
            return byCode;
        }

        if (request.CareProgramId.HasValue)
        {
            throw new InvalidOperationException("Registration must use the active care program.");
        }

        var card = NormalizeCode(request.ProgramPatientIdCode);
        if (running.Count > 1 && card.Length > 0)
        {
            var ids = running.Select(p => p.Id).ToList();
            var cardProgramId = await _db.ProgramPatientIds.AsNoTracking()
                .Where(x => !x.Archived && x.Code == card && ids.Contains(x.CareProgramId))
                .Select(x => (Guid?)x.CareProgramId)
                .FirstOrDefaultAsync(cancellationToken);
            if (running.FirstOrDefault(p => p.Id == cardProgramId) is { } byCard)
            {
                return byCard;
            }
        }

        return running.Count == 1
            ? running[0]
            : throw new InvalidOperationException("More than one programme is running. Choose the programme before registering a patient.");
    }

    private Task<int> GenerateIdsInternalAsync(CareProgram program, int count, string actor, CancellationToken cancellationToken)
        => _numbers.WithNumberLockAsync(ct => GenerateIdsLockedAsync(program, count, actor, ct), cancellationToken);

    private async Task<int> GenerateIdsLockedAsync(CareProgram program, int count, string actor, CancellationToken cancellationToken)
    {
        var maxSerial = await _db.ProgramPatientIds.AsNoTracking()
            .Where(x => x.CareProgramId == program.Id && !x.Archived)
            .Select(x => (int?)x.SerialNumber)
            .MaxAsync(cancellationToken) ?? (program.SerialStartNumber - 1);

        var storedNext = await _db.CarePrograms.AsNoTracking()
            .Where(p => p.Id == program.Id)
            .Select(p => p.NextSerialNumber)
            .FirstAsync(cancellationToken);
        var serial = Math.Max(maxSerial + 1, storedNext);
        var generated = new List<ProgramPatientId>(count);

        while (generated.Count < count)
        {
            var code = _numbers.FormatProgramNumber(program, serial);
            if (!await _numbers.IsTakenAsync(code, null, cancellationToken))
            {
                generated.Add(new ProgramPatientId
                {
                    Id = Guid.NewGuid(),
                    CareProgramId = program.Id,
                    SerialNumber = serial,
                    Code = code,
                    Status = ProgramPatientIdStatus.Available
                });
            }

            serial++;
        }

        foreach (var item in generated)
        {
            AuditHelper.SetCreated(item, actor);
        }

        program.NextSerialNumber = serial;
        AuditHelper.SetUpdated(program, actor);
        _db.ProgramPatientIds.AddRange(generated);
        await _db.SaveChangesAsync(cancellationToken);
        return generated.Count;
    }

    private bool? _adminsHidden;

    private async Task<CareProgramDto> ToDtoAsync(CareProgram program, CancellationToken cancellationToken)
    {
        var registeredCount = program.LinkedClinicalModule.HasValue
            ? await _db.Referrals.AsNoTracking().ForClinicOutreach(program).CountAsync(cancellationToken)
            : program.ProgramType == CareProgramType.Secondary
                ? await _db.SecondaryOutreachRegistrations.AsNoTracking()
                    .CountAsync(r => !r.Archived && r.CareProgramId == program.Id, cancellationToken)
                : await _db.Patients.AsNoTracking()
                    .CountAsync(p => !p.Archived && p.CareProgramId == program.Id, cancellationToken);

        var availableIdCount = program.PatientIdMode == PatientIdMode.PreGenerated
            ? await _db.ProgramPatientIds.AsNoTracking()
                .CountAsync(x => x.CareProgramId == program.Id && !x.Archived && x.Status == ProgramPatientIdStatus.Available, cancellationToken)
            : 0;

        var cardCount = program.PatientIdMode == PatientIdMode.PreGenerated
            ? await _db.ProgramPatientIds.AsNoTracking()
                .CountAsync(x => x.CareProgramId == program.Id && !x.Archived, cancellationToken)
            : 0;

        _adminsHidden ??= await AdminAccounts.AreHiddenAsync(_db, _tenant, cancellationToken);
        var people = _db.Users.AsNoTracking().Where(u => !u.Archived);
        var staff = await _db.CareProgramStaff.AsNoTracking()
                .Where(s => s.CareProgramId == program.Id)
                .Join(_adminsHidden.Value ? people.Where(AdminAccounts.IsStaff) : people,
                    s => s.UserId,
                    u => u.Id,
                    (s, u) => new { s, u })
                .Join(_db.Roles.AsNoTracking(),
                    x => x.u.RoleId,
                    r => r.Id,
                    (x, r) => new CareProgramStaffMemberDto
                    {
                        UserId = x.u.Id,
                        UserName = x.u.UserName,
                        FullName = x.u.FullName,
                        RoleName = r.Name
                    })
                .OrderBy(x => x.FullName)
                .ToListAsync(cancellationToken);

        return new CareProgramDto
        {
            Id = program.Id,
            Name = program.Name,
            ProgramType = program.ProgramType,
            SetupStep = program.SetupStep,
            WorksOffline = program.WorksOffline,
            FlowModules = ProgrammeFlow.For(program),
            LinkedClinicalModule = program.LinkedClinicalModule,
            StartDate = program.StartDate,
            EndDate = program.EndDate,
            TargetAudience = program.TargetAudience,
            TargetAgeGroup = program.TargetAgeGroup,
            TargetCommunity = program.TargetCommunity,
            TargetedTreatment = program.TargetedTreatment,
            Status = program.Status,
            PatientIdMode = program.PatientIdMode,
            OutreachCode = program.OutreachCode,
            SerialPadding = program.SerialPadding,
            SerialStartNumber = program.SerialStartNumber,
            BatchSize = program.BatchSize,
            NextSerialNumber = program.NextSerialNumber,
            RegisteredCount = registeredCount,
            AvailableIdCount = availableIdCount,
            CardCount = cardCount,
            CreatedDate = program.CreatedDate,
            Staff = staff
        };
    }

    /// <summary>MedReach runs several HIM and VF+ outreaches side by side, for example in different communities.</summary>
    private bool RunsManyProgrammes => _tenant.TenantId == Tenant.DefaultTenantId;

    /// <summary>
    /// Patient numbers start with the outreach code, which is how a number or card is matched to its outreach,
    /// so two outreaches that can run together never share one.
    /// </summary>
    private async Task EnsureCodeFreeAsync(CareProgramType type, string outreachCode, Guid? ownId, CancellationToken cancellationToken)
    {
        if (!RunsManyProgrammes || type == CareProgramType.Secondary)
        {
            return;
        }

        var code = NormalizeOutreachCode(outreachCode);
        var holder = await TenantPrograms().AsNoTracking()
            .Where(p => p.Id != ownId
                && p.Status != CareProgramStatus.Ended
                && p.ProgramType != CareProgramType.Secondary
                && p.OutreachCode == code)
            .Select(p => p.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (holder is not null)
        {
            throw new InvalidOperationException($"The outreach code {code} is already used by '{holder}'. Choose a different code.");
        }
    }

    /// <summary>Reports compare locations, so every HIM and VF+ outreach says where it was held.</summary>
    private void EnsureLocation(CareProgramType type, string? location)
    {
        if (RunsManyProgrammes && type != CareProgramType.Secondary && string.IsNullOrWhiteSpace(location))
        {
            throw new InvalidOperationException("Enter the location of this outreach.");
        }
    }

    private void EnsureTypeAllowed(CareProgramType type)
    {
        if (!Enum.IsDefined(type)
            || (type == CareProgramType.VisionFirstPlus && _tenant.RequireTenantId() != Tenant.DefaultTenantId))
        {
            throw new InvalidOperationException("This program type is not available for your organization.");
        }
    }

    private void ValidateRequest(SaveCareProgramRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.Name))
        {
            throw new InvalidOperationException("Program name is required.");
        }

        if (request.EndDate.Date < request.StartDate.Date)
        {
            throw new InvalidOperationException("End date must be on or after start date.");
        }

        NormalizeOutreachCode(request.OutreachCode);

        if (request.PatientIdMode == PatientIdMode.PreGenerated
            && (request.BatchSize is null or <= 0 || request.BatchSize > CardLimit))
        {
            throw new InvalidOperationException(RunsManyProgrammes
                ? $"Expected Number of Delivery must be between 1 and {CardLimit:N0}."
                : $"Batch size must be between 1 and {CardLimit:N0} printable queue tags.");
        }
    }

    private static string NormalizeOutreachCode(string value)
    {
        var code = (value ?? string.Empty).Trim().ToUpperInvariant();
        if (code.Length is < 2 or > 12)
        {
            throw new InvalidOperationException("Outreach code must be 2–12 characters.");
        }

        if (!OutreachCodeRegex().IsMatch(code))
        {
            throw new InvalidOperationException("Outreach code may only contain letters, numbers, and hyphens.");
        }

        return code;
    }

    /// <summary>
    /// After accepting a forwarded number, move the program counter past it so the cloud never reuses it.
    /// </summary>
    private static void AdvanceSerialIfNeeded(CareProgram program, string clientNumber, string actor)
    {
        var prefix = $"{program.OutreachCode}-";
        if (!clientNumber.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        var serialPart = clientNumber[prefix.Length..];
        if (!int.TryParse(serialPart, out var serial) || serial < 1)
        {
            return;
        }

        if (program.NextSerialNumber <= serial)
        {
            program.NextSerialNumber = serial + 1;
            AuditHelper.SetUpdated(program, actor);
        }
    }

    private static string NormalizeCode(string? value)
        => (value ?? string.Empty).Trim().ToUpperInvariant();

    private static string? TrimOrNull(string? value)
    {
        var trimmed = value?.Trim();
        return string.IsNullOrWhiteSpace(trimmed) ? null : trimmed;
    }

    private static ValidateProgramIdResult Invalid(string message)
        => new() { IsValid = false, Message = message };

    [GeneratedRegex("^[A-Z0-9-]+$")]
    private static partial Regex OutreachCodeRegex();
}

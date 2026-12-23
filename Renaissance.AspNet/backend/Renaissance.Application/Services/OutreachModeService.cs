using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public class OutreachModeService : IOutreachModeService
{
    private static readonly AppModule[] PrimaryFlow =
    [
        AppModule.Clients,
        AppModule.Triage,
        AppModule.Laboratory,
        AppModule.Consultations,
        AppModule.Pharmacy
    ];

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public OutreachModeService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public IReadOnlyList<AppModule> GetFlowModules() => PrimaryFlow;

    private Guid CurrentTenantId() => _tenant.TenantId ?? Tenant.DefaultTenantId;

    public async Task<bool> IsOutreachModuleEnabledAsync(CancellationToken cancellationToken = default)
    {
        var tenantId = CurrentTenantId();
        var settings = await _db.HospitalSettings
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.TenantId == tenantId, cancellationToken);

        return settings?.OutreachModuleEnabled ?? true;
    }

    public async Task<bool> IsOutreachModeAsync(CancellationToken cancellationToken = default)
    {
        if (!await IsOutreachModuleEnabledAsync(cancellationToken))
        {
            return false;
        }

        var tenantId = CurrentTenantId();
        return await _db.CarePrograms.AsNoTracking()
            .AnyAsync(p => !p.Archived
                && p.TenantId == tenantId
                && p.Status == CareProgramStatus.Active
                && p.ProgramType == CareProgramType.Primary, cancellationToken);
    }

    public async Task<CareProgramSummaryDto?> GetActiveProgramAsync(CancellationToken cancellationToken = default)
    {
        if (!await IsOutreachModuleEnabledAsync(cancellationToken))
        {
            return null;
        }

        var tenantId = CurrentTenantId();
        var program = await _db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived
                && p.TenantId == tenantId
                && p.Status == CareProgramStatus.Active
                && p.ProgramType == CareProgramType.Primary)
            .OrderByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        return program is null ? null : await ToSummaryAsync(program, cancellationToken);
    }

    public async Task<OutreachStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await IsOutreachModuleEnabledAsync(cancellationToken);
        var active = enabled ? await GetActiveProgramAsync(cancellationToken) : null;
        var secondary = enabled ? await GetActiveSecondaryProgramsAsync(cancellationToken) : [];

        var flow = PrimaryFlow.ToList();
        var outreachMode = active is not null;
        if (active is not null)
        {
            foreach (var clinicModule in secondary
                         .Where(p => p.LinkedClinicalModule.HasValue)
                         .Select(p => p.LinkedClinicalModule!.Value)
                         .Distinct())
            {
                if (!flow.Contains(clinicModule))
                {
                    flow.Add(clinicModule);
                }
            }
        }

        // Front-line staff are only offered the outreaches they belong to.
        if (_tenant.OutreachRestricted)
        {
            var mine = _tenant.AssignedProgramIds;
            active = active is not null && mine.Contains(active.Id) ? active : null;
            secondary = secondary.Where(p => mine.Contains(p.Id)).ToList();
        }

        return new OutreachStatusDto
        {
            OutreachModuleEnabled = enabled,
            IsOutreachMode = outreachMode,
            ActiveProgram = active,
            ActiveSecondaryPrograms = secondary,
            FlowModules = flow
        };
    }

    public async Task<AppModule?> GetNextModuleAfterAsync(AppModule sourceModule, CancellationToken cancellationToken = default)
    {
        if (!await IsOutreachModeAsync(cancellationToken))
        {
            return null;
        }

        var index = Array.IndexOf(PrimaryFlow, sourceModule);
        if (index < 0 || index >= PrimaryFlow.Length - 1)
        {
            return null;
        }

        return PrimaryFlow[index + 1];
    }

    private async Task<List<CareProgramSummaryDto>> GetActiveSecondaryProgramsAsync(CancellationToken cancellationToken)
    {
        var tenantId = CurrentTenantId();
        var programs = await _db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived
                && p.TenantId == tenantId
                && p.Status == CareProgramStatus.Active
                && p.ProgramType == CareProgramType.Secondary)
            .OrderBy(p => p.Name)
            .ToListAsync(cancellationToken);

        var result = new List<CareProgramSummaryDto>();
        foreach (var program in programs)
        {
            result.Add(await ToSummaryAsync(program, cancellationToken));
        }

        return result;
    }

    private async Task<CareProgramSummaryDto> ToSummaryAsync(CareProgram program, CancellationToken cancellationToken)
    {
        var tenantId = CurrentTenantId();
        var registeredCount = program.ProgramType == CareProgramType.Secondary && program.LinkedClinicalModule is null
            ? await _db.SecondaryOutreachRegistrations.AsNoTracking()
                .CountAsync(r => !r.Archived && r.CareProgramId == program.Id, cancellationToken)
            : program.LinkedClinicalModule.HasValue
                ? await CountClinicReferralsAsync(program.LinkedClinicalModule.Value, cancellationToken)
                : await _db.Patients.AsNoTracking()
                    .CountAsync(p => !p.Archived && p.TenantId == tenantId && p.CareProgramId == program.Id, cancellationToken);

        var availableIdCount = program.PatientIdMode == PatientIdMode.PreGenerated
            ? await _db.ProgramPatientIds.AsNoTracking()
                .CountAsync(x => x.CareProgramId == program.Id && !x.Archived && x.Status == ProgramPatientIdStatus.Available, cancellationToken)
            : 0;

        return new CareProgramSummaryDto
        {
            Id = program.Id,
            Name = program.Name,
            ProgramType = program.ProgramType,
            LinkedClinicalModule = program.LinkedClinicalModule,
            StartDate = program.StartDate,
            EndDate = program.EndDate,
            TargetCommunity = program.TargetCommunity,
            OutreachCode = program.OutreachCode,
            PatientIdMode = program.PatientIdMode,
            RegisteredCount = registeredCount,
            BatchSize = program.BatchSize,
            AvailableIdCount = availableIdCount
        };
    }

    private async Task<int> CountClinicReferralsAsync(AppModule module, CancellationToken cancellationToken)
    {
        return await _db.Referrals.AsNoTracking()
            .CountAsync(r => !r.Archived
                && r.TargetModule == module
                && (r.Status == ReferralStatus.Pending
                    || r.Status == ReferralStatus.InProgress
                    || r.Status == ReferralStatus.Completed), cancellationToken);
    }
}

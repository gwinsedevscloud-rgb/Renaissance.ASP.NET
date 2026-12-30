using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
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
    private readonly DeploymentOptions _deployment;

    public OutreachModeService(IApplicationDbContext db, ITenantContext tenant, IOptions<DeploymentOptions> deployment)
    {
        _deployment = deployment.Value;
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
                && p.ProgramType != CareProgramType.Secondary, cancellationToken);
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
                && p.ProgramType != CareProgramType.Secondary)
            .OrderBy(p => p.ProgramType == CareProgramType.Primary ? 0 : 1)
            .ThenByDescending(p => p.StartDate)
            .FirstOrDefaultAsync(cancellationToken);

        return program is null ? null : await ToSummaryAsync(program, cancellationToken);
    }

    public async Task<OutreachStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        var enabled = await IsOutreachModuleEnabledAsync(cancellationToken);
        var active = enabled ? await GetActiveProgramAsync(cancellationToken) : null;
        var secondary = enabled ? await GetActiveSecondaryProgramsAsync(cancellationToken) : [];

        var choosesProgramme = _tenant.TenantId == Tenant.DefaultTenantId;
        var programmes = enabled && choosesProgramme ? await GetProgrammesAsync(cancellationToken) : [];

        var flow = choosesProgramme && active is not null
            ? ProgrammeFlow.For(await _db.CarePrograms.AsNoTracking().FirstAsync(p => p.Id == active.Id, cancellationToken)).ToList()
            : PrimaryFlow.ToList();
        var outreachMode = active is not null;
        if (active is not null && !choosesProgramme)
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
            if (active is not null && !mine.Contains(active.Id))
            {
                active = programmes.FirstOrDefault(p => p.CanRegister)?.Program;
            }

            secondary = secondary.Where(p => mine.Contains(p.Id)).ToList();
        }

        return new OutreachStatusDto
        {
            OutreachModuleEnabled = enabled,
            IsOutreachMode = outreachMode,
            ActiveProgram = active,
            ActiveSecondaryPrograms = secondary,
            FlowModules = flow,
            ChoosesProgramme = choosesProgramme,
            Programmes = programmes
        };
    }

    /// <summary>The running HIM and VF+ programmes whose patients this user may see.</summary>
    private async Task<List<ProgrammeOptionDto>> GetProgrammesAsync(CancellationToken cancellationToken)
    {
        var tenantId = CurrentTenantId();
        var programs = await _db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived
                && p.TenantId == tenantId
                && p.Status == CareProgramStatus.Active
                && p.ProgramType != CareProgramType.Secondary)
            .ToListAsync(cancellationToken);

        var guided = programs.Where(p => p.SetupStep > 0).Select(p => p.Id).ToList();
        var tests = await _db.OutreachStockItems.AsNoTracking()
            .Where(i => !i.Archived && i.Category == StockCategory.LabItem && guided.Contains(i.CareProgramId))
            .Select(i => new { i.CareProgramId, i.Name })
            .ToListAsync(cancellationToken);
        var labTests = guided.ToDictionary(id => id, id => tests.Where(t => t.CareProgramId == id).Select(t => t.Name).Order().ToList());

        var result = new List<ProgrammeOptionDto>();
        foreach (var program in programs
                     .Where(p => !_tenant.OutreachRestricted || _tenant.VisibleProgramIds.Contains(p.Id))
                     .OrderBy(p => p.ProgramType)
                     .ThenByDescending(p => p.StartDate))
        {
            result.Add(new ProgrammeOptionDto
            {
                Program = await ToSummaryAsync(program, cancellationToken),
                FlowModules = ProgrammeFlow.For(program),
                LabTests = labTests.GetValueOrDefault(program.Id),
                CanRegister = !_tenant.OutreachRestricted || _tenant.AssignedProgramIds.Contains(program.Id)
            });
        }

        return result;
    }

    public async Task<PeopleSeenDto> GetPeopleSeenAsync(Guid programId, CancellationToken cancellationToken = default)
    {
        var people = _db.Patients.AsNoTracking().Where(p => !p.Archived && p.CareProgramId == programId);

        // The same rules as the HIM report: a net handed out at Ancillary is not the pharmacy's work.
        var services = new (AppModule Module, IQueryable<Patient> People)[]
        {
            (AppModule.Triage, people.Where(p => _db.Triages.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.Laboratory, people.Where(p => _db.Laboratories.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.Consultations, people.Where(p => _db.Consultations.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.Dental, people.Where(p => _db.DentalConsultations.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.Optometrists, people.Where(p => _db.Optometrists.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.Ancillary, people.Where(p => _db.Ancillaries.Any(x => x.PatientId == p.Id && !x.Archived))),
            (AppModule.CancerCare, people.Where(p => _db.ServiceRecords.Any(x => x.PatientId == p.Id && !x.Archived && x.Module == AppModule.CancerCare))),
            (AppModule.PostEyeSurgery, people.Where(p => _db.ServiceRecords.Any(x => x.PatientId == p.Id && !x.Archived && x.Module == AppModule.PostEyeSurgery))),
            (AppModule.Ecg, people.Where(p => _db.ServiceRecords.Any(x => x.PatientId == p.Id && !x.Archived && x.Module == AppModule.Ecg))),
            (AppModule.Pharmacy, people.Where(p => _db.PharmacyPrescriptions.Any(x => x.PatientId == p.Id && !x.Archived
                && x.Status == DispensationStatus.DISPENSED && x.AncillaryId == null)))
        };

        var result = new PeopleSeenDto();
        var seen = new HashSet<Guid>();
        foreach (var (module, query) in services)
        {
            var ids = await query.Select(p => p.Id).ToListAsync(cancellationToken);
            result.Services[module] = ids.Count;
            seen.UnionWith(ids);
        }

        result.Total = seen.Count;
        return result;
    }

    public async Task<AppModule?> GetNextModuleAfterAsync(AppModule sourceModule, Guid patientId, CancellationToken cancellationToken = default)
    {
        if (!await IsOutreachModeAsync(cancellationToken))
        {
            return null;
        }

        var index = Array.IndexOf(PrimaryFlow, sourceModule);
        if (index < 0)
        {
            return null;
        }

        // A stage the patient's outreach does not have is passed over.
        var flow = await ProgrammeFlow.ForPatientAsync(_db, patientId, cancellationToken);
        return PrimaryFlow.Skip(index + 1)
            .Where(m => ProgrammeFlow.Has(flow, m))
            .Select(m => (AppModule?)m)
            .FirstOrDefault();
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
                ? await _db.Referrals.AsNoTracking().ForClinicOutreach(program).CountAsync(cancellationToken)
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
            Status = program.Status,
            LinkedClinicalModule = program.LinkedClinicalModule,
            StartDate = program.StartDate,
            EndDate = program.EndDate,
            TargetCommunity = program.TargetCommunity,
            OutreachCode = program.OutreachCode,
            PatientIdMode = program.PatientIdMode,
            RegisteredCount = registeredCount,
            BatchSize = program.BatchSize,
            AvailableIdCount = availableIdCount,
            WorksOffline = program.WorksOffline,
            RegistersElsewhere = program.WorksOffline && !_deployment.EnableCloudUpload
        };
    }
}

using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IProgrammeSetupService
{
    Task<ProgrammeSetupDto> GetAsync(Guid programId, CancellationToken cancellationToken = default);
    // A draft keeps a step that is not finished yet, so that it can be continued later.
    Task<ProgrammeSetupDto> SaveServicePointsAsync(Guid programId, List<AppModule> points, bool draft, string actor, CancellationToken cancellationToken = default);
    Task<ProgrammeSetupDto> SaveItemsAsync(Guid programId, List<SetupItemDto> items, bool draft, string actor, CancellationToken cancellationToken = default);
    Task<ProgrammeSetupDto> SaveLabTestsAsync(Guid programId, List<SetupItemDto> tests, bool draft, string actor, CancellationToken cancellationToken = default);
    /// <summary>Marks a step that is saved elsewhere, such as staff, as done.</summary>
    Task ReachAsync(Guid programId, int step, string actor, CancellationToken cancellationToken = default);
    /// <summary>Chooses whether tablets work with the online server or with the outreach computer.</summary>
    Task<ProgrammeSetupDto> SetConnectionAsync(Guid programId, bool worksOffline, string actor, CancellationToken cancellationToken = default);
    Task<ProgrammeSetupDto> FinishAsync(Guid programId, bool start, string actor, CancellationToken cancellationToken = default);
    /// <summary>What a new outreach would take over from this one.</summary>
    Task<ProgrammeSetupDto> GetCopyAsync(Guid programId, CancellationToken cancellationToken = default);
    /// <summary>Creates a new draft outreach like this one. Patients, records and stock left over stay with the old one.</summary>
    Task<ProgrammeSetupDto> CopyAsync(Guid programId, CopyProgrammeRequest request, string actor, CancellationToken cancellationToken = default);
}

/// <summary>The guided setup of a MedReach HIM or VF+ outreach: service points, staff, medicines, lab tests, then start.</summary>
public class ProgrammeSetupService(IApplicationDbContext db, ITenantContext tenant, ICareProgramService programs, IDrugListService drugLists) : IProgrammeSetupService
{
    private const int MaxQuantity = 1_000_000;
    private const int MaxItems = 500;

    // Steps in the order they are shown.
    private const int PointsStep = 2, StaffStep = 3, ItemsStep = 4, LabStep = 5;

    public async Task<ProgrammeSetupDto> GetAsync(Guid programId, CancellationToken cancellationToken = default)
    {
        var program = await RequireAsync(programId, cancellationToken);
        var stock = await db.OutreachStockItems.AsNoTracking().Include(i => i.Days)
            .Where(i => i.CareProgramId == programId && !i.Archived)
            .OrderBy(i => i.Name)
            .ToListAsync(cancellationToken);
        var drugs = await db.ProgramDrugs.AsNoTracking()
            .Where(d => d.CareProgramId == programId && d.IsActive)
            .OrderBy(d => d.Category).ThenBy(d => d.Name)
            .ToListAsync(cancellationToken);
        var dates = DaySplit.Dates(program.StartDate, program.EndDate);

        SetupItemDto ToItem(OutreachStockItem? held, StockCategory kind, string name) => new()
        {
            Kind = kind,
            Name = name,
            Unit = held?.Unit,
            KitName = held?.KitName,
            Quantity = held?.QuantityReceived ?? 0,
            LowStockLevel = held?.LowStockLevel ?? 5,
            Days = PlanOf(held, dates)
        };

        var items = new List<SetupItemDto>();
        foreach (var drug in drugs)
        {
            var kind = drug.Category == Medicines.Net ? StockCategory.Net : StockCategory.Medicine;
            var item = ToItem(stock.FirstOrDefault(i => i.Category == kind && Medicines.Same(i.Name, drug.Name)), kind, drug.Name);
            item.Category = drug.Category;
            item.Dosage = drug.Dosage ?? string.Empty;
            item.Frequency = drug.Frequency ?? string.Empty;
            item.Duration = drug.Duration ?? string.Empty;
            items.Add(item);
        }

        items.AddRange(stock
            .Where(i => i.Category != StockCategory.LabItem && !items.Any(x => Medicines.Same(x.Name, i.Name)))
            .Select(i => ToItem(i, i.Category, i.Name)));

        // The newest outreach's wording of a prescription comes first, then the standard one.
        var earlier = await db.ProgramDrugs.AsNoTracking()
            .Where(d => d.IsActive && d.CareProgramId != programId)
            .OrderByDescending(d => d.CareProgram!.StartDate)
            .Select(d => new ListedDrug
            {
                Category = d.Category,
                Name = d.Name,
                Dosage = d.Dosage ?? string.Empty,
                Frequency = d.Frequency ?? string.Empty,
                Duration = d.Duration ?? string.Empty
            })
            .ToListAsync(cancellationToken);
        var earlierTests = await db.OutreachStockItems.AsNoTracking()
            .Where(i => !i.Archived && i.Category == StockCategory.LabItem)
            .Select(i => i.Name)
            .Distinct()
            .ToListAsync(cancellationToken);

        return new ProgrammeSetupDto
        {
            Program = (await programs.GetByIdAsync(programId, cancellationToken))!,
            AvailablePoints = ProgrammeFlow.All,
            UsualPoints = ProgrammeFlow.Usual(program.ProgramType),
            Items = items,
            LabTests = stock.Where(i => i.Category == StockCategory.LabItem).Select(i => ToItem(i, i.Category, i.Name)).ToList(),
            DrugOptions = earlier
                .OrderByDescending(d => d.Dosage.Length > 0 && d.Frequency.Length > 0)
                .Concat(StandardDrugs.All)
                .DistinctBy(d => d.Name.Trim().ToUpperInvariant())
                .OrderBy(d => d.Category).ThenBy(d => d.Name)
                .ToList(),
            LabOptions = FieldCatalogBuilder.Build(medReach: true).LabTests.Select(t => t.Name)
                .Concat(earlierTests)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList()
        };
    }

    public async Task<ProgrammeSetupDto> SaveServicePointsAsync(Guid programId, List<AppModule> points, bool draft, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireAsync(programId, cancellationToken);
        if (program.Status == CareProgramStatus.Ended)
        {
            throw new InvalidOperationException("This outreach has ended, so its service points can no longer be changed.");
        }

        var chosen = ProgrammeFlow.All.Where(m => m != AppModule.Clients && points.Contains(m)).Select(m => m.ToString()).ToList();
        if (chosen.Count == 0)
        {
            throw new InvalidOperationException("Choose at least one service point besides registration.");
        }

        program.ServicePoints = chosen;
        if (!draft)
        {
            Reach(program, PointsStep);
        }

        AuditHelper.SetUpdated(program, actor);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(programId, cancellationToken);
    }

    public async Task<ProgrammeSetupDto> SetConnectionAsync(Guid programId, bool worksOffline, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireAsync(programId, cancellationToken);
        if (program.Status == CareProgramStatus.Ended)
        {
            throw new InvalidOperationException("This outreach has ended, so this can no longer be changed.");
        }

        program.WorksOffline = worksOffline;
        AuditHelper.SetUpdated(program, actor);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(programId, cancellationToken);
    }

    public async Task<ProgrammeSetupDto> SaveItemsAsync(Guid programId, List<SetupItemDto> items, bool draft, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireDraftAsync(programId, cancellationToken);
        Check(program, items, lab: false, draft);

        await WriteItemsAsync(program, items, actor, cancellationToken);
        Mark(program, ItemsStep, items, draft);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(programId, cancellationToken);
    }

    private async Task WriteItemsAsync(CareProgram program, List<SetupItemDto> items, string actor, CancellationToken cancellationToken)
    {
        var wanted = items.Where(i => i.Kind != StockCategory.Other).ToList();
        var listed = await db.ProgramDrugs.Where(d => d.CareProgramId == program.Id).ToListAsync(cancellationToken);
        db.ProgramDrugs.RemoveRange(listed.Where(d => !wanted.Any(w => Medicines.Same(w.Name, d.Name))));
        foreach (var item in wanted)
        {
            var drug = listed.FirstOrDefault(d => Medicines.Same(d.Name, item.Name));
            if (drug is null)
            {
                drug = new ProgramDrug { Id = Guid.NewGuid(), CareProgramId = program.Id };
                AuditHelper.SetCreated(drug, actor);
                db.ProgramDrugs.Add(drug);
            }
            else
            {
                AuditHelper.SetUpdated(drug, actor);
            }

            drug.Name = item.Name;
            drug.Category = item.Category;
            drug.Dosage = item.Dosage;
            drug.Frequency = item.Frequency;
            drug.Duration = item.Duration;
            drug.IsActive = true;
        }

        await SaveStockAsync(program, items, lab: false, actor, cancellationToken);
    }

    public async Task<ProgrammeSetupDto> SaveLabTestsAsync(Guid programId, List<SetupItemDto> tests, bool draft, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireDraftAsync(programId, cancellationToken);
        foreach (var test in tests)
        {
            test.Kind = StockCategory.LabItem;
        }

        Check(program, tests, lab: true, draft);
        await SaveStockAsync(program, tests, lab: true, actor, cancellationToken);
        Mark(program, LabStep, tests, draft);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(programId, cancellationToken);
    }

    public async Task ReachAsync(Guid programId, int step, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireAsync(programId, cancellationToken);
        if (step is < 1 or >= CareProgram.SetupComplete)
        {
            throw new InvalidOperationException("Unknown step.");
        }

        Reach(program, step);
        AuditHelper.SetUpdated(program, actor);
        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task<ProgrammeSetupDto> FinishAsync(Guid programId, bool start, string actor, CancellationToken cancellationToken = default)
    {
        var program = await RequireDraftAsync(programId, cancellationToken);
        var points = ProgrammeFlow.For(program);
        var held = await db.OutreachStockItems.Include(i => i.Days)
            .Where(i => i.CareProgramId == programId && !i.Archived)
            .ToListAsync(cancellationToken);
        if (points.Contains(AppModule.Pharmacy) && !await db.ProgramDrugs.AnyAsync(d => d.CareProgramId == programId && d.IsActive, cancellationToken))
        {
            throw new InvalidOperationException("Pharmacy is one of the service points, but no medicine was added. Add medicines, or take Pharmacy off.");
        }

        if (points.Contains(AppModule.Laboratory) && !held.Any(i => i.Category == StockCategory.LabItem))
        {
            throw new InvalidOperationException("Laboratory is one of the service points, but no test was added. Add tests, or take Laboratory off.");
        }

        if (string.IsNullOrWhiteSpace(program.TargetCommunity))
        {
            throw new InvalidOperationException("Enter the location of this outreach on the first page.");
        }

        // Nothing saved as a draft may slip through unfinished.
        var drugs = await db.ProgramDrugs.AsNoTracking().Where(d => d.CareProgramId == programId && d.IsActive).ToListAsync(cancellationToken);
        foreach (var item in held)
        {
            var drug = drugs.FirstOrDefault(d => Medicines.Same(d.Name, item.Name));
            if (Missing(item.Category, item.Name, drug?.Dosage, drug?.Frequency, item.QuantityReceived) is { } missing)
            {
                throw new InvalidOperationException(missing);
            }
        }

        // The dates may have moved after the quantities were entered.
        var dates = DaySplit.Dates(program.StartDate, program.EndDate);
        foreach (var item in held)
        {
            StockPlan.Set(item, dates, PlanOf(item, dates));
        }

        program.SetupStep = CareProgram.SetupComplete;
        AuditHelper.SetUpdated(program, actor);
        await db.SaveChangesAsync(cancellationToken);
        if (start)
        {
            await programs.ActivateAsync(programId, actor, cancellationToken);
        }

        return await GetAsync(programId, cancellationToken);
    }

    public async Task<ProgrammeSetupDto> GetCopyAsync(Guid programId, CancellationToken cancellationToken = default)
    {
        var from = await GetAsync(programId, cancellationToken);
        var drugs = await db.ProgramDrugs.AsNoTracking().Where(d => d.CareProgramId == programId).ToListAsync(cancellationToken);

        // Medicines that were switched off are not wanted again.
        from.Items.RemoveAll(i => drugs.Any(d => !d.IsActive && Medicines.Same(d.Name, i.Name)));
        if (drugs.Count == 0)
        {
            // An outreach without a list of its own uses a shared one, so its prescriptions are there.
            var shared = await drugLists.GetActiveAsync(programId, cancellationToken);
            foreach (var item in from.Items)
            {
                if (shared.FirstOrDefault(d => Medicines.Same(d.Name, item.Name)) is { } drug)
                {
                    (item.Category, item.Dosage, item.Frequency, item.Duration) = (drug.Category, drug.Dosage, drug.Frequency, drug.Duration);
                }
            }
        }

        // A medicine that was only on the list, never carried, would just be one more line to fill in.
        if (from.Program.Status != CareProgramStatus.Draft)
        {
            from.Items.RemoveAll(i => i.Quantity < 1);
            from.LabTests.RemoveAll(i => i.Quantity < 1);
        }

        from.LabTests.RemoveAll(t => from.Items.Any(i => Medicines.Same(i.Name, t.Name)));

        // People who can no longer sign in are not taken along.
        var staff = from.Program.Staff.Select(s => s.UserId).ToList();
        var active = await db.Users.AsNoTracking().Where(u => staff.Contains(u.Id) && u.IsActive && !u.Archived).Select(u => u.Id).ToListAsync(cancellationToken);
        from.Program.Staff = from.Program.Staff.Where(s => active.Contains(s.UserId)).ToList();
        return from;
    }

    public async Task<ProgrammeSetupDto> CopyAsync(Guid programId, CopyProgrammeRequest request, string actor, CancellationToken cancellationToken = default)
    {
        var from = await GetCopyAsync(programId, cancellationToken);
        var details = request.Program;
        details.Guided = true;
        details.Draft = false;
        details.ProgramType = from.Program.ProgramType;
        details.LinkedClinicalModule = null;

        var points = request.ServicePoints ? from.Program.FlowModules : ProgrammeFlow.Usual(details.ProgramType);
        var items = request.Items && points.Contains(AppModule.Pharmacy) ? from.Items : [];
        var tests = request.LabTests && points.Contains(AppModule.Laboratory) ? from.LabTests : [];
        var sameLength = (details.EndDate.Date - details.StartDate.Date) == (from.Program.EndDate.Date - from.Program.StartDate.Date);
        foreach (var item in items.Concat(tests))
        {
            item.Quantity = request.Quantities ? item.Quantity : 0;
            if (!sameLength || !request.Quantities)
            {
                item.Days = [];
            }
        }

        // Everything is checked before the outreach is made, so a refusal leaves nothing half done.
        if (details.EndDate.Date >= details.StartDate.Date)
        {
            var days = new CareProgram { StartDate = details.StartDate.Date, EndDate = details.EndDate.Date };
            Check(days, items, lab: false, draft: true);
            Check(days, tests, lab: true, draft: true);
        }

        var created = await programs.CreateAsync(details, actor, cancellationToken);
        var program = await RequireDraftAsync(created.Id, cancellationToken);
        program.WorksOffline = from.Program.WorksOffline;
        if (request.ServicePoints)
        {
            program.ServicePoints = points.Where(m => m != AppModule.Clients).Select(m => m.ToString()).ToList();
        }

        if (request.Staff)
        {
            db.CareProgramStaff.AddRange(from.Program.Staff.Select(s => new CareProgramStaff { CareProgramId = program.Id, UserId = s.UserId }));
        }

        await WriteItemsAsync(program, items, actor, cancellationToken);
        await SaveStockAsync(program, tests, lab: true, actor, cancellationToken);

        // What is given to everyone who registers stays that way.
        var forEveryone = await db.OutreachStockItems.AsNoTracking()
            .Where(i => i.CareProgramId == programId && !i.Archived && i.GivePerRegistration)
            .Select(i => i.Name)
            .ToListAsync(cancellationToken);
        foreach (var row in db.OutreachStockItems.Local.Where(i => i.CareProgramId == program.Id))
        {
            row.GivePerRegistration = forEveryone.Any(name => Medicines.Same(name, row.Name));
        }

        // The setup opens at the first step that still needs something.
        static bool Ready(List<SetupItemDto> list) => list.Count > 0 && list.All(i => Missing(i.Kind, i.Name, i.Dosage, i.Frequency, i.Quantity) is null);
        (int Step, bool Done)[] steps =
        [
            (PointsStep, request.ServicePoints),
            (StaffStep, request.Staff && from.Program.Staff.Count > 0),
            (ItemsStep, !points.Contains(AppModule.Pharmacy) || Ready(items)),
            (LabStep, !points.Contains(AppModule.Laboratory) || Ready(tests))
        ];
        foreach (var (step, _) in steps.TakeWhile(s => s.Done))
        {
            Reach(program, step);
        }

        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(program.Id, cancellationToken);
    }

    private static void Reach(CareProgram program, int step) => program.SetupStep = Math.Max(program.SetupStep, step);

    /// <summary>A finished step counts as done. One left unfinished is opened again when the setup is continued.</summary>
    private static void Mark(CareProgram program, int step, List<SetupItemDto> items, bool draft)
    {
        if (!draft)
        {
            Reach(program, step);
        }
        else if (items.Count == 0 || items.Any(i => Missing(i.Kind, i.Name, i.Dosage, i.Frequency, i.Quantity) is not null))
        {
            program.SetupStep = Math.Min(program.SetupStep, step - 1);
        }
    }

    /// <summary>What an item still needs before the outreach can carry it, or null.</summary>
    private static string? Missing(StockCategory kind, string name, string? dosage, string? frequency, int quantity)
        => kind == StockCategory.Medicine && (string.IsNullOrWhiteSpace(dosage) || string.IsNullOrWhiteSpace(frequency))
                ? $"Enter the prescription for {name}: the dose and how often it is taken."
            : quantity < 1 ? $"Enter how many of {name} the outreach has."
            : null;

    private async Task SaveStockAsync(CareProgram program, List<SetupItemDto> items, bool lab, string actor, CancellationToken cancellationToken)
    {
        var held = await db.OutreachStockItems.Include(i => i.Days)
            .Where(i => i.CareProgramId == program.Id && !i.Archived)
            .ToListAsync(cancellationToken);
        var ours = held.Where(i => i.Category == StockCategory.LabItem == lab).ToList();
        if (items.FirstOrDefault(i => held.Except(ours).Any(h => Medicines.Same(h.Name, i.Name))) is { } clash)
        {
            throw new InvalidOperationException($"{clash.Name} is already entered as {(lab ? "a medicine or item" : "a lab test")} for this outreach.");
        }

        // Nothing has been given out while an outreach is being set up, so what was dropped leaves no history.
        db.OutreachStockItems.RemoveRange(ours.Where(h => !items.Any(i => Medicines.Same(i.Name, h.Name))));
        var dates = DaySplit.Dates(program.StartDate, program.EndDate);
        foreach (var item in items)
        {
            var row = ours.FirstOrDefault(h => Medicines.Same(h.Name, item.Name));
            var before = row?.QuantityReceived ?? 0;
            if (row is null)
            {
                row = new OutreachStockItem { Id = Guid.NewGuid(), CareProgramId = program.Id };
                AuditHelper.SetCreated(row, actor);
                db.OutreachStockItems.Add(row);
            }
            else
            {
                AuditHelper.SetUpdated(row, actor);
            }

            row.Name = item.Name;
            row.Category = item.Kind;
            row.Unit = item.Unit;
            row.KitName = item.KitName;
            row.LowStockLevel = item.LowStockLevel;
            row.QuantityReceived = row.QuantityOnHand = item.Quantity;
            StockPlan.Set(row, dates, item.Days);
            if (item.Quantity != before)
            {
                db.OutreachStockMovements.Add(new OutreachStockMovement
                {
                    Id = Guid.NewGuid(),
                    StockItemId = row.Id,
                    Change = item.Quantity - before,
                    Reason = before == 0 ? "Received" : "Corrected",
                    CreatedBy = actor,
                    CreatedAtUtc = DateTime.UtcNow
                });
            }
        }

        db.MarkStockChanged();
    }

    private static List<int> PlanOf(OutreachStockItem? item, List<DateTime> dates)
    {
        if (item is null)
        {
            return DaySplit.Even(0, dates.Count);
        }

        var plan = dates.Select(d => item.Days.FirstOrDefault(x => x.Date.Date == d)?.Quantity ?? 0).ToList();
        return plan.Sum() == item.QuantityReceived && item.Days.Count == dates.Count ? plan : DaySplit.Even(item.QuantityReceived, dates.Count);
    }

    /// <summary>Tidies what was typed and refuses what cannot be used. Empty day plans are shared evenly.</summary>
    private static void Check(CareProgram program, List<SetupItemDto> items, bool lab, bool draft)
    {
        if (items.Count > MaxItems)
        {
            throw new InvalidOperationException($"An outreach can carry at most {MaxItems} items.");
        }

        static string Tidy(string? value, string what, int max)
        {
            var text = value?.Trim() ?? string.Empty;
            return text.Length <= max ? text : throw new InvalidOperationException($"The {what} is too long.");
        }

        var days = DaySplit.Dates(program.StartDate, program.EndDate).Count;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var item in items)
        {
            item.Name = Tidy(item.Name, "name", 200);
            item.Category = Tidy(item.Category, "group", 100);
            item.Dosage = Tidy(item.Dosage, "dose", 100);
            item.Frequency = Tidy(item.Frequency, "frequency", 100);
            item.Duration = Tidy(item.Duration, "duration", 100);
            item.Unit = Tidy(item.Unit, "unit", 40) is { Length: > 0 } unit ? unit : null;
            item.KitName = Tidy(item.KitName, "kit name", 200) is { Length: > 0 } kit ? kit : null;
            if (item.Name.Length == 0)
            {
                throw new InvalidOperationException("Every item needs a name.");
            }

            if (!names.Add(item.Name))
            {
                throw new InvalidOperationException($"{item.Name} is on the list twice.");
            }

            if (!Enum.IsDefined(item.Kind) || (item.Kind == StockCategory.LabItem) != lab)
            {
                throw new InvalidOperationException($"{item.Name} has the wrong type.");
            }

            if (item.Kind == StockCategory.Net)
            {
                item.Category = Medicines.Net;
            }

            if (item.Kind == StockCategory.Medicine)
            {
                item.Category = item.Category.Length == 0 ? "Other" : item.Category;
            }

            if (!draft && Missing(item.Kind, item.Name, item.Dosage, item.Frequency, item.Quantity) is { } missing)
            {
                throw new InvalidOperationException(missing);
            }

            if (item.Quantity is < 0 or > MaxQuantity)
            {
                throw new InvalidOperationException($"The quantity of {item.Name} is not right.");
            }

            if (item.LowStockLevel is < 0 or > MaxQuantity || item.Days.Any(d => d < 0))
            {
                throw new InvalidOperationException($"Quantities of {item.Name} cannot be negative.");
            }

            if (item.Days.Count == 0)
            {
                item.Days = DaySplit.Even(item.Quantity, days);
            }
            else if (item.Days.Count != days || item.Days.Sum(d => (long)d) != item.Quantity)
            {
                throw new InvalidOperationException($"The daily numbers of {item.Name} do not add up to {item.Quantity}.");
            }
        }
    }

    private async Task<CareProgram> RequireDraftAsync(Guid programId, CancellationToken cancellationToken)
    {
        var program = await RequireAsync(programId, cancellationToken);
        return program.Status == CareProgramStatus.Draft
            ? program
            : throw new InvalidOperationException("This outreach has already started. Change its medicines under Drug list, and quantities under Outreach stock.");
    }

    private async Task<CareProgram> RequireAsync(Guid programId, CancellationToken cancellationToken)
    {
        var tenantId = tenant.RequireTenantId();
        return tenantId == Tenant.DefaultTenantId
            ? await db.CarePrograms.FirstOrDefaultAsync(
                  p => p.Id == programId && !p.Archived && p.TenantId == tenantId && p.ProgramType != CareProgramType.Secondary, cancellationToken)
              ?? throw new InvalidOperationException("Care program not found.")
            : throw new InvalidOperationException("Care program not found.");
    }
}

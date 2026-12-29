using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IOutreachStockService
{
    Task<List<StockItemDto>> GetProgramStockAsync(Guid programId, CancellationToken cancellationToken = default);
    Task<StockItemDto> AddAsync(Guid programId, SaveStockItemRequest request, string actor, CancellationToken cancellationToken = default);
    Task<StockItemDto> UpdateAsync(Guid itemId, SaveStockItemRequest request, string actor, CancellationToken cancellationToken = default);
    Task<StockItemDto> ReceiveAsync(Guid itemId, int quantity, List<int>? days, string actor, CancellationToken cancellationToken = default);
    Task RemoveAsync(Guid itemId, string actor, CancellationToken cancellationToken = default);

    /// <summary>What was planned and given out on each day of an outreach.</summary>
    Task<DailyStockDto> GetDailyAsync(Guid programId, CancellationToken cancellationToken = default);

    /// <summary>What can be given out now: one entry per item, taking the patient's own outreach first.</summary>
    Task<List<StockItemDto>> GetLevelsAsync(Guid? patientId = null, Guid? programId = null, CancellationToken cancellationToken = default);

    /// <summary>Items of running outreaches that are low or finished.</summary>
    Task<List<StockItemDto>> GetAlertsAsync(CancellationToken cancellationToken = default);
}

public class OutreachStockService : IOutreachStockService
{
    private const int MaxQuantity = 1_000_000;

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public OutreachStockService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public async Task<List<StockItemDto>> GetProgramStockAsync(Guid programId, CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        return await ProjectAsync(
            _db.OutreachStockItems.AsNoTracking().Where(i => !i.Archived && i.CareProgramId == programId),
            cancellationToken);
    }

    public async Task<List<StockItemDto>> GetLevelsAsync(Guid? patientId = null, Guid? programId = null, CancellationToken cancellationToken = default)
    {
        var ownProgram = patientId is null
            ? programId
            : await _db.Patients.AsNoTracking().Where(p => p.Id == patientId)
                .Select(p => p.CareProgramId)
                .FirstOrDefaultAsync(cancellationToken);

        // Another HIM or VF+ outreach keeps its own stock; only side activities share theirs.
        var ownIsRunning = await _db.CarePrograms.AsNoTracking().AnyAsync(p => p.Id == ownProgram
            && p.Status == CareProgramStatus.Active
            && p.ProgramType != CareProgramType.Secondary, cancellationToken);

        var items = await ProjectAsync(
            _db.OutreachStockItems.AsNoTracking().Where(i => !i.Archived
                && (i.CareProgramId == ownProgram
                    || (i.CareProgram!.Status == CareProgramStatus.Active
                        && (!ownIsRunning || i.CareProgram.ProgramType == CareProgramType.Secondary)))),
            cancellationToken);

        return items
            .GroupBy(i => i.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .Select(g => g.OrderByDescending(i => i.CareProgramId == ownProgram).ThenByDescending(i => i.QuantityOnHand).First())
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Name)
            .ToList();
    }

    public async Task<List<StockItemDto>> GetAlertsAsync(CancellationToken cancellationToken = default)
    {
        var items = await ProjectAsync(
            _db.OutreachStockItems.AsNoTracking().Where(i => !i.Archived
                && i.CareProgram!.Status == CareProgramStatus.Active
                && i.QuantityOnHand <= i.LowStockLevel),
            cancellationToken);

        return items.OrderBy(i => i.QuantityOnHand).ThenBy(i => i.Name).ToList();
    }

    public async Task<StockItemDto> AddAsync(Guid programId, SaveStockItemRequest request, string actor,
        CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        var name = await ValidateAsync(programId, null, request, cancellationToken);
        var quantity = request.Quantity ?? 0;

        var item = new OutreachStockItem
        {
            Id = Guid.NewGuid(),
            CareProgramId = programId,
            Category = request.Category,
            Name = name,
            Unit = request.Unit?.Trim(),
            QuantityReceived = quantity,
            QuantityOnHand = quantity,
            LowStockLevel = request.LowStockLevel,
            GivePerRegistration = request.GivePerRegistration
        };
        AuditHelper.SetCreated(item, actor);
        _db.OutreachStockItems.Add(item);
        AddMovement(item.Id, quantity, "Received", actor);
        await ListMedicineAsync(item, actor, cancellationToken);
        await PlanAsync(item, request.Days, quantity, 0, isNew: true, cancellationToken);
        await _db.SaveChangesAsync(cancellationToken);
        return await GetAsync(item.Id, cancellationToken);
    }

    /// <summary>A medicine taken into stock can be given, so it joins the outreach's drug list if that list was already edited.</summary>
    private async Task ListMedicineAsync(OutreachStockItem item, string actor, CancellationToken cancellationToken)
    {
        if (_tenant.TenantId != Tenant.DefaultTenantId || item.Category != StockCategory.Medicine
            || (!await _db.ProgramDrugs.AnyAsync(d => d.CareProgramId == item.CareProgramId, cancellationToken)
                && !await _db.CarePrograms.AnyAsync(p => p.Id == item.CareProgramId && p.SetupStep > 0, cancellationToken))
            || await _db.ProgramDrugs.AnyAsync(d => d.CareProgramId == item.CareProgramId && d.Name == item.Name, cancellationToken))
        {
            return;
        }

        var drug = new ProgramDrug { Id = Guid.NewGuid(), CareProgramId = item.CareProgramId, Category = "Other", Name = item.Name };
        AuditHelper.SetCreated(drug, actor);
        _db.ProgramDrugs.Add(drug);
    }

    public async Task<StockItemDto> UpdateAsync(Guid itemId, SaveStockItemRequest request, string actor,
        CancellationToken cancellationToken = default)
    {
        var item = await RequireItemAsync(itemId, cancellationToken);
        item.Name = await ValidateAsync(item.CareProgramId, item.Id, request, cancellationToken);
        item.Category = request.Category;
        item.Unit = request.Unit?.Trim();
        item.LowStockLevel = request.LowStockLevel;
        item.GivePerRegistration = request.GivePerRegistration;

        var heldBefore = item.QuantityOnHand;
        if (request.Quantity is int counted && counted != item.QuantityOnHand)
        {
            var difference = counted - item.QuantityOnHand;
            item.QuantityOnHand = counted;
            item.QuantityReceived = Math.Max(0, item.QuantityReceived + difference);
            AddMovement(item.Id, difference, "Corrected", actor);
        }

        await PlanAsync(item, request.Days, request.Quantity, heldBefore, isNew: false, cancellationToken);

        AuditHelper.SetUpdated(item, actor);
        _db.MarkStockChanged();
        await _db.SaveChangesAsync(cancellationToken);
        return await GetAsync(item.Id, cancellationToken);
    }

    public async Task<StockItemDto> ReceiveAsync(Guid itemId, int quantity, List<int>? days, string actor, CancellationToken cancellationToken = default)
    {
        if (quantity is <= 0 or > MaxQuantity)
        {
            throw new InvalidOperationException("Enter how many were received.");
        }

        if (!await _db.OutreachStockItems.AnyAsync(i => i.Id == itemId && !i.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Stock item not found.");
        }

        // Added in the database, so units dispensed at the same moment are not lost.
        await _db.ExecuteAtomicAsync(async ct =>
        {
            await _db.OutreachStockItems.Where(i => i.Id == itemId)
                .ExecuteUpdateAsync(set => set
                    .SetProperty(i => i.QuantityOnHand, i => i.QuantityOnHand + quantity)
                    .SetProperty(i => i.QuantityReceived, i => i.QuantityReceived + quantity)
                    .SetProperty(i => i.UpdatedBy, actor)
                    .SetProperty(i => i.UpdatedDate, DateTime.UtcNow), ct);
            AddMovement(itemId, quantity, "Received", actor);
            var item = await RequireItemAsync(itemId, ct);
            await PlanAsync(item, days, null, item.QuantityOnHand - quantity, isNew: false, ct);
            await _db.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);

        _db.MarkStockChanged();
        return await GetAsync(itemId, cancellationToken);
    }

    public async Task RemoveAsync(Guid itemId, string actor, CancellationToken cancellationToken = default)
    {
        var item = await RequireItemAsync(itemId, cancellationToken);
        AuditHelper.SoftDelete(item, actor);
        _db.MarkStockChanged();
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task<DailyStockDto> GetDailyAsync(Guid programId, CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        var program = await _db.CarePrograms.AsNoTracking().FirstAsync(p => p.Id == programId, cancellationToken);
        // Removed items stay in the report when some were given out.
        var items = await _db.OutreachStockItems.AsNoTracking().Include(i => i.Days)
            .Where(i => i.CareProgramId == programId)
            .OrderBy(i => i.Category).ThenBy(i => i.Name)
            .ToListAsync(cancellationToken);
        var used = (await _db.OutreachStockMovements.AsNoTracking()
                .Where(m => m.StockItem!.CareProgramId == programId && m.SourceRecordId != null)
                .Select(m => new { m.StockItemId, m.CreatedAtUtc, Given = m.Shortfall - m.Change })
                .ToListAsync(cancellationToken))
            .Select(m => new { m.StockItemId, Date = NigeriaTime.From(m.CreatedAtUtc).Date, m.Given })
            .ToList();

        // Work done before or after the planned dates still shows.
        var dates = DaySplit.Dates(program.StartDate, program.EndDate).Union(used.Select(u => u.Date)).Order().ToList();
        return new DailyStockDto
        {
            Dates = dates,
            Items = items
                .Where(i => !i.Archived || used.Any(u => u.StockItemId == i.Id))
                .Select(i => new DailyStockItemDto
                {
                    LeftToday = i.Archived || i.Days.Count == 0 ? null : DaySplit.LeftToday(i.QuantityOnHand, StockPlan.Of(i), NigeriaTime.Today),
                    Name = i.Name,
                    Category = i.Category,
                    Unit = i.Unit,
                    QuantityOnHand = i.QuantityOnHand,
                    Planned = dates.Select(d => i.Days.Where(x => x.Date.Date == d).Sum(x => x.Quantity)).ToList(),
                    Given = dates.Select(d => used.Where(u => u.StockItemId == i.Id && u.Date == d).Sum(u => u.Given)).ToList()
                })
                .Select(CarryOver)
                .ToList()
        };

        // Days still to come have no leftovers yet.
        DailyStockItemDto CarryOver(DailyStockItemDto item)
        {
            var left = 0;
            for (var n = 0; n < dates.Count; n++)
            {
                item.CarriedOver.Add(dates[n] <= NigeriaTime.Today ? Math.Max(0, left) : 0);
                left += item.Planned[n] - item.Given[n];
            }

            return item;
        }
    }

    /// <summary>Shares what is on hand over today and the days left. Only MedReach plans by day.</summary>
    private async Task PlanAsync(OutreachStockItem item, List<int>? days, int? counted, int heldBefore, bool isNew, CancellationToken cancellationToken)
    {
        if (_tenant.TenantId != Tenant.DefaultTenantId || (days is null && !isNew && item.Days.Count == 0))
        {
            return;
        }

        var program = await _db.CarePrograms.AsNoTracking().FirstAsync(p => p.Id == item.CareProgramId, cancellationToken);
        var dates = DaySplit.Dates(program.StartDate, program.EndDate);
        var open = DaySplit.OpenDates(program.StartDate, program.EndDate, NigeriaTime.Today);
        if (open.Count == 0)
        {
            return;
        }

        if (days is null)
        {
            days = isNew ? DaySplit.Even(item.QuantityOnHand, open.Count) : DaySplit.Fit(DaySplit.Shares(heldBefore, StockPlan.Of(item), open), item.QuantityOnHand);
        }
        else if (days.Count != open.Count)
        {
            throw new InvalidOperationException("The days of this outreach have changed. Open the item again and share it once more.");
        }
        else if (days.Any(d => d is < 0 or > MaxQuantity))
        {
            throw new InvalidOperationException("Quantities cannot be negative.");
        }
        else if (counted is { } total ? days.Sum(d => (long)d) != total : days.Skip(1).Sum(d => (long)d) > item.QuantityOnHand)
        {
            // Without a new count, today simply takes what is not kept for later, so items given meanwhile do no harm.
            throw new InvalidOperationException($"The days of {item.Name} do not add up to {counted ?? item.QuantityOnHand:N0}.");
        }

        // Planned for the first time when some was already given: the days that are over take what was really given.
        Func<DateTime, int>? given = null;
        if (item.Days.Count == 0 && open.Count < dates.Count)
        {
            var used = (await _db.OutreachStockMovements.AsNoTracking()
                    .Where(m => m.StockItemId == item.Id && m.SourceRecordId != null)
                    .Select(m => new { m.CreatedAtUtc, m.Change })
                    .ToListAsync(cancellationToken))
                .GroupBy(m => NigeriaTime.From(m.CreatedAtUtc).Date)
                .ToDictionary(g => g.Key, g => Math.Max(0, -g.Sum(m => m.Change)));
            given = day => used.GetValueOrDefault(day);
        }

        StockPlan.Share(item, dates, NigeriaTime.Today, days, given);
    }

    private void AddMovement(Guid itemId, int change, string reason, string actor)
        => _db.OutreachStockMovements.Add(new OutreachStockMovement
        {
            Id = Guid.NewGuid(),
            StockItemId = itemId,
            Change = change,
            Reason = reason,
            CreatedBy = actor,
            CreatedAtUtc = DateTime.UtcNow
        });

    private async Task RequireProgramAsync(Guid programId, CancellationToken cancellationToken)
    {
        var tenantId = _tenant.RequireTenantId();
        if (!await _db.CarePrograms.AnyAsync(p => p.Id == programId && !p.Archived && p.TenantId == tenantId, cancellationToken))
        {
            throw new InvalidOperationException("Care program not found.");
        }
    }

    private async Task<OutreachStockItem> RequireItemAsync(Guid itemId, CancellationToken cancellationToken)
        => await _db.OutreachStockItems.Include(i => i.Days).FirstOrDefaultAsync(i => i.Id == itemId && !i.Archived, cancellationToken)
           ?? throw new InvalidOperationException("Stock item not found.");

    private async Task<string> ValidateAsync(Guid programId, Guid? itemId, SaveStockItemRequest request,
        CancellationToken cancellationToken)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        if (name.Length is 0 or > 200)
        {
            throw new InvalidOperationException("Enter the item name.");
        }

        if (request.Quantity is < 0 or > MaxQuantity || request.LowStockLevel is < 0 or > MaxQuantity)
        {
            throw new InvalidOperationException("Quantities cannot be negative.");
        }

        if (!Enum.IsDefined(request.Category))
        {
            throw new InvalidOperationException("Choose a category.");
        }

        if (await _db.OutreachStockItems.AnyAsync(
                i => i.CareProgramId == programId && !i.Archived && i.Id != itemId && i.Name == name, cancellationToken))
        {
            throw new InvalidOperationException($"'{name}' is already on this outreach's list. Edit that item instead.");
        }

        return name;
    }

    private async Task<StockItemDto> GetAsync(Guid itemId, CancellationToken cancellationToken)
        => (await ProjectAsync(_db.OutreachStockItems.AsNoTracking().Where(i => i.Id == itemId), cancellationToken))[0];

    private async Task<List<StockItemDto>> ProjectAsync(IQueryable<OutreachStockItem> query, CancellationToken cancellationToken)
    {
        var items = await query
            .OrderBy(i => i.Category)
            .ThenBy(i => i.Name)
            .Select(i => new StockItemDto
            {
                Id = i.Id,
                CareProgramId = i.CareProgramId,
                ProgramName = i.CareProgram!.Name,
                Category = i.Category,
                Name = i.Name,
                Unit = i.Unit,
                QuantityReceived = i.QuantityReceived,
                QuantityOnHand = i.QuantityOnHand,
                LowStockLevel = i.LowStockLevel,
                GivePerRegistration = i.GivePerRegistration
            })
            .ToListAsync(cancellationToken);

        var ids = items.Select(i => i.Id).ToList();
        var totals = await _db.OutreachStockMovements.AsNoTracking()
            .Where(m => ids.Contains(m.StockItemId) && m.SourceRecordId != null)
            .GroupBy(m => m.StockItemId)
            .Select(g => new { g.Key, Given = -g.Sum(m => m.Change), Shortfall = g.Sum(m => m.Shortfall) })
            .ToDictionaryAsync(x => x.Key, cancellationToken);

        var plans = _tenant.TenantId != Tenant.DefaultTenantId ? null : (await _db.OutreachStockDays.AsNoTracking()
                .Where(d => ids.Contains(d.StockItemId))
                .Select(d => new { d.StockItemId, d.Date, d.Quantity })
                .ToListAsync(cancellationToken))
            .ToLookup(d => d.StockItemId, d => new StockDay(d.Date.Date, d.Quantity));

        foreach (var item in items)
        {
            item.Days = plans is null ? [] : plans[item.Id].OrderBy(d => d.Date).ToList();
            if (totals.TryGetValue(item.Id, out var total))
            {
                item.QuantityGiven = total.Given;
                item.Shortfall = total.Shortfall;
            }
        }

        return items;
    }
}

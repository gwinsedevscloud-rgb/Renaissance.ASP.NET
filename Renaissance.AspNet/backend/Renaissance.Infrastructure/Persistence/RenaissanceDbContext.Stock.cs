using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Renaissance.Application.Common;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Persistence;

/// <summary>
/// Keeps outreach stock in step with what is given out. Every save of a dispensed prescription, lab test,
/// dental or eye record, or registration passes through here, so web and tablet entries are counted alike.
/// </summary>
public partial class RenaissanceDbContext
{
    public DbSet<OutreachStockItem> OutreachStockItems => Set<OutreachStockItem>();
    public DbSet<OutreachStockMovement> OutreachStockMovements => Set<OutreachStockMovement>();
    public DbSet<OutreachStockDay> OutreachStockDays => Set<OutreachStockDay>();

    /// <summary>
    /// For work already done offline: record it even when stock has run out, and note the shortfall.
    /// </summary>
    public bool AllowStockShortfall { get; set; }

    /// <summary>When the work being saved was really done, so items given out offline count on the right day.</summary>
    public DateTime? StockUsedAtUtc { get; set; }

    /// <summary>Set when quantities change, so open screens can be told to refresh their stock warnings.</summary>
    public bool StockChanged { get; private set; }

    public void MarkStockChanged() => StockChanged = true;

    /// <summary>Stands for "an insecticide-treated net", whatever the outreach calls its net item.</summary>
    private const string AnyNet = "\u0001net";
    private const string AnyCondom = "\u0001condom";
    private const string AnyDewormer = "\u0001dewormer";

    private sealed record StockUse(
        Guid SourceId,
        Guid? PatientId,
        Guid? ProgramId,
        string Reason,
        Dictionary<string, int> Now,
        Dictionary<string, int> Before,
        bool IsRegistration = false,
        string? Actor = null);

    private List<StockUse> CollectStockUse()
    {
        var uses = new List<StockUse>();
        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted))
            {
                continue;
            }

            StockUse? use = entry.Entity switch
            {
                PharmacyPrescription p => Use(entry, p.Id, p.PatientId, "Dispensed", PrescriptionItems),
                Laboratory l => Use(entry, l.Id, l.PatientId, "Lab test", values =>
                    Names([values.GetValue<string?>(nameof(Laboratory.TestName))])),
                DentalConsultation d => Use(entry, d.Id, d.PatientId, "Dental", values =>
                    Names(values.GetValue<List<string>?>(nameof(DentalConsultation.DispensedItems)))),
                Optometrist o => Use(entry, o.Id, o.PatientId, "Eye clinic", values =>
                {
                    var given = (values.GetValue<List<string>?>(nameof(Optometrist.Medications)) ?? []).ToList();
                    if (values.GetValue<bool?>(nameof(Optometrist.GlassesDispensed)) == true)
                    {
                        given.Add("Glasses");
                    }

                    return Names(given);
                }),
                Ancillary a => Use(entry, a.Id, a.PatientId, "Ancillary", AncillaryItems),
                Patient { CareProgramId: not null } p when entry.State == EntityState.Added
                    => new StockUse(p.Id, null, p.CareProgramId, "Registration", [], [], IsRegistration: true),
                SecondaryOutreachRegistration r when entry.State == EntityState.Added
                    => new StockUse(r.Id, null, r.CareProgramId, "Registration", [], [], IsRegistration: true),
                _ => null
            };

            if (use is not null && (use.IsRegistration || !SameItems(use.Now, use.Before)))
            {
                var record = (AuditEntity)entry.Entity;
                uses.Add(use with { Actor = record.UpdatedBy ?? record.CreatedBy });
            }
        }

        return uses;
    }

    private static StockUse Use(EntityEntry entry, Guid id, Guid patientId, string reason,
        Func<PropertyValues, Dictionary<string, int>> items)
    {
        // A deleted (archived) record gives its items back.
        var now = entry.State == EntityState.Deleted || Archived(entry.CurrentValues) ? [] : items(entry.CurrentValues);
        var before = entry.State == EntityState.Added || Archived(entry.OriginalValues) ? [] : items(entry.OriginalValues);
        return new StockUse(id, patientId, null, reason, now, before);
    }

    private static bool Archived(PropertyValues values) => values.GetValue<bool>(nameof(AuditEntity.Archived));

    private static Dictionary<string, int> PrescriptionItems(PropertyValues values)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (values.GetValue<DispensationStatus>(nameof(PharmacyPrescription.Status)) != DispensationStatus.DISPENSED
            || values.GetValue<Guid?>(nameof(PharmacyPrescription.AncillaryId)) is not null) // Ancillary already took this net from stock.
        {
            return result;
        }

        var quantity = values.GetValue<int?>(nameof(PharmacyPrescription.QuantityDispensed)) ?? 1;
        var given = values.GetValue<bool>(nameof(PharmacyPrescription.Substituted))
            ? values.GetValue<string?>(nameof(PharmacyPrescription.SubstituteDrug))
            : values.GetValue<string?>(nameof(PharmacyPrescription.DrugName));
        var isNet = string.Equals(values.GetValue<string?>(nameof(PharmacyPrescription.DrugCategory)),
            ConsultationService.ItnDrugCategory, StringComparison.OrdinalIgnoreCase);
        var isCondom = string.Equals(values.GetValue<string?>(nameof(PharmacyPrescription.DrugCategory)),
            Medicines.Condoms, StringComparison.OrdinalIgnoreCase);
        var name = isNet ? AnyNet : isCondom ? AnyCondom + given?.Trim() : given?.Trim();
        if (quantity > 0 && !string.IsNullOrEmpty(name))
        {
            result[name] = quantity;
        }

        return result;
    }

    private static Dictionary<string, int> AncillaryItems(PropertyValues values)
    {
        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (values.GetValue<int?>(nameof(Ancillary.CondomsDispensed)) is > 0 and var condoms)
        {
            result[AnyCondom] = condoms;
        }

        if (values.GetValue<bool?>(nameof(Ancillary.DewormingGiven)) == true)
        {
            result[AnyDewormer] = 1;
        }

        if (values.GetValue<bool?>(nameof(Ancillary.NetDispensed)) == true)
        {
            result[AnyNet] = 1;
        }

        return result;
    }

    private static Dictionary<string, int> Names(IEnumerable<string?>? names)
        => (names ?? [])
            .Select(n => n?.Trim())
            .Where(n => !string.IsNullOrEmpty(n))
            .GroupBy(n => n!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase);

    private static bool SameItems(Dictionary<string, int> a, Dictionary<string, int> b)
        => a.Count == b.Count && a.All(x => b.TryGetValue(x.Key, out var quantity) && quantity == x.Value);

    private async Task ApplyStockUseAsync(List<StockUse> uses, CancellationToken cancellationToken)
    {
        foreach (var use in uses)
        {
            var programId = use.ProgramId ?? await PatientProgramAsync(use.PatientId!.Value, cancellationToken);

            var movements = await OutreachStockMovements.AsNoTracking()
                .Where(m => m.SourceRecordId == use.SourceId)
                .ToListAsync(cancellationToken);
            var taken = movements.GroupBy(m => m.StockItemId)
                .ToDictionary(g => g.Key, g => g.Sum(m => m.Shortfall - m.Change));

            var now = new Dictionary<Guid, int>();
            var before = new Dictionary<Guid, int>();

            if (use.IsRegistration)
            {
                var gifts = await OutreachStockItems.AsNoTracking()
                    .Where(i => !i.Archived && i.GivePerRegistration && i.CareProgramId == programId)
                    .Select(i => i.Id)
                    .ToListAsync(cancellationToken);
                foreach (var id in gifts)
                {
                    now[id] = 1;
                }
            }
            else
            {
                var takenIds = taken.Keys.ToList();

                // Another HIM or VF+ outreach keeps its own stock; only side activities share theirs.
                var ownIsRunning = await CarePrograms.AsNoTracking().AnyAsync(p => p.Id == programId
                    && p.Status == CareProgramStatus.Active
                    && p.ProgramType != CareProgramType.Secondary, cancellationToken);
                var candidates = await OutreachStockItems.AsNoTracking()
                    .Where(i => takenIds.Contains(i.Id)
                        || (!i.Archived && (i.CareProgramId == programId
                            || (i.CareProgram!.Status == CareProgramStatus.Active
                                && (!ownIsRunning || i.CareProgram.ProgramType == CareProgramType.Secondary)))))
                    .ToListAsync(cancellationToken);

                // Prefer the item this record already used, then the patient's own outreach.
                var ordered = candidates
                    .OrderByDescending(i => taken.ContainsKey(i.Id))
                    .ThenByDescending(i => i.CareProgramId == programId)
                    .ThenBy(i => i.Name)
                    .ToList();

                foreach (var (name, quantity) in use.Now)
                {
                    if (Match(ordered, name) is { } item)
                    {
                        now[item.Id] = now.GetValueOrDefault(item.Id) + quantity;
                    }
                }

                foreach (var (name, quantity) in use.Before)
                {
                    if (Match(ordered, name) is { } item)
                    {
                        before[item.Id] = before.GetValueOrDefault(item.Id) + quantity;
                    }
                }
            }

            // Ordered by id so two people saving at once lock items in the same order.
            foreach (var itemId in now.Keys.Union(taken.Keys).Union(before.Keys).OrderBy(id => id))
            {
                var wanted = now.GetValueOrDefault(itemId);

                // Without a movement the item was never counted (not in stock at the time), so nothing is given back.
                var change = taken.TryGetValue(itemId, out var already)
                    ? wanted - already
                    : Math.Max(0, wanted - before.GetValueOrDefault(itemId));
                if (change != 0)
                {
                    await MoveStockAsync(itemId, change, use, cancellationToken);
                }
            }
        }
    }

    private static OutreachStockItem? Match(List<OutreachStockItem> items, string name)
        => name switch
        {
            AnyNet => items.FirstOrDefault(i => !i.Archived && i.Category == StockCategory.Net),
            // The kind that was prescribed, or whatever condoms the outreach has when that name is gone.
            _ when name.StartsWith(AnyCondom, StringComparison.Ordinal)
                => items.FirstOrDefault(i => string.Equals(i.Name.Trim(), name[AnyCondom.Length..], StringComparison.OrdinalIgnoreCase))
                   ?? items.FirstOrDefault(i => !i.Archived && ServiceForms.IsCondom(i.Name)),
            AnyDewormer => items.FirstOrDefault(i => !i.Archived && ServiceForms.IsDewormer(i.Name)),
            _ => items.FirstOrDefault(i => string.Equals(i.Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
        };

    private async Task<Guid?> PatientProgramAsync(Guid patientId, CancellationToken cancellationToken)
    {
        var added = ChangeTracker.Entries<Patient>().FirstOrDefault(e => e.Entity.Id == patientId);
        return added is not null
            ? added.Entity.CareProgramId
            : await Patients.AsNoTracking().Where(p => p.Id == patientId)
                .Select(p => p.CareProgramId)
                .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task MoveStockAsync(Guid itemId, int quantity, StockUse use, CancellationToken cancellationToken)
    {
        var movement = new OutreachStockMovement
        {
            Id = Guid.NewGuid(),
            StockItemId = itemId,
            SourceRecordId = use.SourceId,
            Reason = quantity > 0 ? use.Reason : "Returned",
            CreatedBy = use.Actor,
            CreatedAtUtc = StockUsedAtUtc ?? DateTime.UtcNow
        };

        if (quantity < 0)
        {
            var returned = -quantity;
            await Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE outreach_stock_item SET QuantityOnHand = QuantityOnHand + {returned} WHERE Id = {itemId}",
                cancellationToken);
            movement.Change = returned;
        }
        else
        {
            // A registration is never refused because a give-away ran out.
            var allowShort = AllowStockShortfall || use.IsRegistration;

            // What is planned for later days stays on the shelf until then.
            var plan = (await OutreachStockDays.AsNoTracking().Where(d => d.StockItemId == itemId).ToListAsync(cancellationToken))
                .Select(d => new StockDay(d.Date.Date, d.Quantity)).ToList();
            var today = NigeriaTime.From(movement.CreatedAtUtc).Date;
            var kept = allowShort ? 0 : DaySplit.KeptForLater(plan, today);

            // One statement, so two people dispensing the last units cannot both succeed.
            var held = await Database.SqlQuery<int>(
                    $@"UPDATE outreach_stock_item
                       SET QuantityOnHand = CASE WHEN QuantityOnHand >= {quantity} THEN QuantityOnHand - {quantity} ELSE 0 END
                       OUTPUT deleted.QuantityOnHand AS Value
                       WHERE Id = {itemId} AND (QuantityOnHand - {kept} >= {quantity} OR {allowShort} = 1)")
                .ToListAsync(cancellationToken);

            if (held.Count == 0)
            {
                var item = await OutreachStockItems.AsNoTracking().FirstAsync(i => i.Id == itemId, cancellationToken);
                var left = DaySplit.LeftToday(item.QuantityOnHand, plan, today);
                throw new InvalidOperationException(item.QuantityOnHand <= 0 ? $"{item.Name} is out of stock."
                    : left == item.QuantityOnHand ? $"Only {left} of {item.Name} left in stock."
                    : left == 0 ? $"{item.Name} is finished for today. The rest is kept for the coming days. An administrator can change the days under Outreach stock."
                    : $"Only {left} of {item.Name} left for today. The rest is kept for the coming days.");
            }

            var given = Math.Min(held[0], quantity);
            movement.Change = -given;
            movement.Shortfall = quantity - given;
        }

        OutreachStockMovements.Add(movement);
        MarkStockChanged();
    }
}

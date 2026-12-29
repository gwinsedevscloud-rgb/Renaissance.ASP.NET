using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IDrugListService
{
    /// <summary>True for MedReach, whose staff may only choose medicines from the programme's list.</summary>
    bool Applies { get; }

    /// <summary>Medicines staff may choose on an outreach, or on any running one when null.</summary>
    Task<List<ListedDrug>> GetActiveAsync(Guid? programId, CancellationToken cancellationToken = default);
    Task<List<ListedDrug>> GetForPatientAsync(Guid patientId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Refuses a medicine that is not on the list of the patient's outreach. Does nothing for other organizations.
    /// In Health-in-Motion only a consultation (<paramref name="inConsultation"/>) may start nets and condoms.
    /// </summary>
    Task RequireListedAsync(Guid patientId, IEnumerable<string?> names, CancellationToken cancellationToken = default, bool inConsultation = false);

    /// <summary>True for a MedReach patient of a Health-in-Motion outreach.</summary>
    Task<bool> IsHimPatientAsync(Guid patientId, CancellationToken cancellationToken = default);

    /// <summary>The whole list, switched-off medicines included, ready to be edited.</summary>
    Task<List<ProgramDrugDto>> GetForEditingAsync(Guid programId, string actor, CancellationToken cancellationToken = default);
    Task<ProgramDrugDto> AddAsync(Guid programId, SaveProgramDrugRequest request, string actor, CancellationToken cancellationToken = default);
    Task<ProgramDrugDto> UpdateAsync(Guid drugId, SaveProgramDrugRequest request, string actor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds the lines of a file and updates medicines already listed. Nothing is taken off the list.
    /// Without <paramref name="save"/> it only tells what would happen.
    /// </summary>
    Task<List<DrugImportLine>> ImportAsync(Guid programId, List<DrugFileRow> rows, bool save, string actor, CancellationToken cancellationToken = default);
}

public class DrugListService : IDrugListService
{
    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;

    public DrugListService(IApplicationDbContext db, ITenantContext tenant)
    {
        _db = db;
        _tenant = tenant;
    }

    public bool Applies => _tenant.TenantId == Tenant.DefaultTenantId;

    public async Task<List<ListedDrug>> GetActiveAsync(Guid? programId, CancellationToken cancellationToken = default)
        => (await LoadWithSuppliesAsync(programId, cancellationToken))
            .Where(d => d.IsActive)
            .Select(d => new ListedDrug
            {
                Category = d.Category,
                Name = d.Name,
                Dosage = d.Dosage ?? string.Empty,
                Frequency = d.Frequency ?? string.Empty,
                Duration = d.Duration ?? string.Empty
            })
            .ToList();

    public async Task<List<ListedDrug>> GetForPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
        => await GetActiveAsync(await PatientProgramAsync(patientId, cancellationToken), cancellationToken);

    public async Task RequireListedAsync(Guid patientId, IEnumerable<string?> names, CancellationToken cancellationToken = default, bool inConsultation = false)
    {
        var wanted = names.Where(n => !string.IsNullOrWhiteSpace(n)).ToList();
        if (!Applies || wanted.Count == 0)
        {
            return;
        }

        var programId = await PatientProgramAsync(patientId, cancellationToken);
        var list = await LoadWithSuppliesAsync(programId, cancellationToken);
        var him = await IsHimAsync(programId, cancellationToken);

        // Work already done on a tablet may use a medicine that was switched off or renamed since its last refresh.
        var done = _db.AllowStockShortfall;
        if (him && !inConsultation && !done
            && wanted.FirstOrDefault(name => Medicines.IsSupply(list.FirstOrDefault(d => Medicines.Same(d.Name, name))?.Category, name)) is { } supply)
        {
            throw new InvalidOperationException(
                $"{supply.Trim()}: in Health-in-Motion a clinician must prescribe this in Consultation first. Then the pharmacy gives it.");
        }

        var refused = wanted.FirstOrDefault(name => !(him && done && Medicines.IsSupply(null, name)) && !list.Any(d =>
            (d.IsActive && Medicines.Same(d.Name, name))
            || (done && (Medicines.Same(d.Name, name) || d.PreviousNames.Any(p => Medicines.Same(p, name))))));
        if (refused is not null)
        {
            throw new InvalidOperationException(
                $"{refused!.Trim()} is not on this programme's drug list. Choose one from the list, or ask an administrator to add it.");
        }
    }

    public async Task<bool> IsHimPatientAsync(Guid patientId, CancellationToken cancellationToken = default)
        => Applies && await IsHimAsync(await PatientProgramAsync(patientId, cancellationToken), cancellationToken);

    private async Task<bool> IsHimAsync(Guid? programId, CancellationToken cancellationToken)
        => Applies && programId is not null
            && await _db.CarePrograms.AnyAsync(p => p.Id == programId && p.ProgramType == CareProgramType.Primary, cancellationToken);

    /// <summary>The list in use. In Health-in-Motion clinicians can always prescribe a net and condoms from it too.</summary>
    private async Task<List<ProgramDrug>> LoadWithSuppliesAsync(Guid? programId, CancellationToken cancellationToken)
    {
        var list = await LoadAsync(programId, cancellationToken);
        if (!await IsHimAsync(programId, cancellationToken))
        {
            return list;
        }

        if (!list.Any(d => Medicines.SupplyGroup(d.Category, d.Name) == Medicines.Net))
        {
            var net = StandardDrugs.All.First(d => d.Category == Medicines.Net);
            list.Add(new ProgramDrug { Name = net.Name, Category = net.Category, Dosage = net.Dosage, Frequency = net.Frequency, Duration = net.Duration });
        }

        if (!list.Any(d => Medicines.SupplyGroup(d.Category, d.Name) == Medicines.Condoms))
        {
            // Condoms are stock, not medicines: each kind the outreach carries, by its own name.
            var kinds = (await _db.OutreachStockItems.AsNoTracking()
                    .Where(i => !i.Archived && i.CareProgramId == programId)
                    .OrderBy(i => i.Name).Select(i => i.Name).ToListAsync(cancellationToken))
                .Where(ServiceForms.IsCondom)
                .ToList();
            list.AddRange(kinds.DefaultIfEmpty(Medicines.Condoms)
                .Select(name => new ProgramDrug { Name = name.Trim(), Category = Medicines.Condoms }));
        }

        return list;
    }

    public async Task<List<ProgramDrugDto>> GetForEditingAsync(Guid programId, string actor, CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        await EnsureOwnListAsync(programId, actor, cancellationToken);
        return (await _db.ProgramDrugs.AsNoTracking().Where(d => d.CareProgramId == programId).ToListAsync(cancellationToken))
            .OrderBy(d => d.Category).ThenBy(d => d.Name)
            .Select(ToDto)
            .ToList();
    }

    public async Task<ProgramDrugDto> AddAsync(Guid programId, SaveProgramDrugRequest request, string actor, CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        await EnsureOwnListAsync(programId, actor, cancellationToken);
        var drug = new ProgramDrug { Id = Guid.NewGuid(), CareProgramId = programId };
        await ApplyAsync(drug, request, cancellationToken);
        AuditHelper.SetCreated(drug, actor);
        _db.ProgramDrugs.Add(drug);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(drug);
    }

    public async Task<ProgramDrugDto> UpdateAsync(Guid drugId, SaveProgramDrugRequest request, string actor, CancellationToken cancellationToken = default)
    {
        var drug = await _db.ProgramDrugs.FirstOrDefaultAsync(d => d.Id == drugId, cancellationToken)
            ?? throw new InvalidOperationException("Medicine not found.");
        await RequireProgramAsync(drug.CareProgramId, cancellationToken);
        var oldName = drug.Name;
        await ApplyAsync(drug, request, cancellationToken);
        if (!Medicines.Same(oldName, drug.Name) && !drug.PreviousNames.Contains(oldName))
        {
            drug.PreviousNames = [.. drug.PreviousNames, oldName];
        }

        AuditHelper.SetUpdated(drug, actor);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDto(drug);
    }

    public async Task<List<DrugImportLine>> ImportAsync(Guid programId, List<DrugFileRow> rows, bool save, string actor, CancellationToken cancellationToken = default)
    {
        await RequireProgramAsync(programId, cancellationToken);
        await EnsureOwnListAsync(programId, actor, cancellationToken);
        var listed = (await _db.ProgramDrugs.Where(d => d.CareProgramId == programId).ToListAsync(cancellationToken))
            .GroupBy(d => d.Name.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var groups = listed.Values.Select(d => d.Category).Concat(StandardDrugs.All.Select(d => d.Category))
            .GroupBy(name => name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var lines = new List<DrugImportLine>();

        foreach (var row in rows)
        {
            var name = row.Name.Trim();
            var line = new DrugImportLine
            {
                Row = row.Row, Name = name, Category = row.Category.Trim(), Dosage = row.Dosage.Trim(), Frequency = row.Frequency.Trim(), Action = DrugImportAction.Skip
            };
            lines.Add(line);

            if (name.Length == 0)
            {
                line.Note = "No medicine name on this row";
                continue;
            }

            if (name.Length > 200 || line.Category.Length > 100 || line.Dosage.Length > 100 || line.Frequency.Length > 100)
            {
                line.Note = "The text on this row is too long";
                continue;
            }

            if (!seen.Add(name))
            {
                line.Note = "Already higher up in the file. To keep both, put the strength in the name";
                continue;
            }

            // The same group typed in other capitals is still the same group.
            line.Category = groups.GetValueOrDefault(line.Category, line.Category);

            if (listed.TryGetValue(name, out var drug))
            {
                // An empty cell keeps what the list already has.
                line.Name = drug.Name;
                line.Category = line.Category.Length > 0 ? line.Category : drug.Category;
                line.Dosage = line.Dosage.Length > 0 ? line.Dosage : drug.Dosage ?? string.Empty;
                line.Frequency = line.Frequency.Length > 0 ? line.Frequency : drug.Frequency ?? string.Empty;

                var changes = new List<string>();
                void Compare(string what, string? before, string after)
                {
                    if ((before ?? string.Empty) != after)
                    {
                        changes.Add($"{what} was {(string.IsNullOrEmpty(before) ? "empty" : before)}");
                    }
                }

                Compare("group", drug.Category, line.Category);
                Compare("dose", drug.Dosage, line.Dosage);
                Compare("how often", drug.Frequency, line.Frequency);
                if (!drug.IsActive)
                {
                    changes.Add("it was switched off and will be switched on");
                }

                line.Action = changes.Count > 0 ? DrugImportAction.Change : DrugImportAction.Same;
                line.Note = changes.Count > 0 ? string.Join("; ", changes) : null;
                if (save && changes.Count > 0)
                {
                    drug.Category = line.Category;
                    drug.Dosage = line.Dosage;
                    drug.Frequency = line.Frequency;
                    drug.IsActive = true;
                    AuditHelper.SetUpdated(drug, actor);
                }

                continue;
            }

            line.Action = DrugImportAction.Add;
            if (line.Category.Length == 0)
            {
                line.Category = StandardDrugs.All.FirstOrDefault(d => Medicines.Same(d.Name, name))?.Category ?? "Other";
                line.Note = $"No group in the file, so it goes under {line.Category}";
            }

            if (save)
            {
                var added = new ProgramDrug
                {
                    Id = Guid.NewGuid(), CareProgramId = programId, Name = name, Category = line.Category,
                    Dosage = line.Dosage, Frequency = line.Frequency, Duration = string.Empty, IsActive = true
                };
                AuditHelper.SetCreated(added, actor);
                _db.ProgramDrugs.Add(added);
            }
        }

        if (save)
        {
            try
            {
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                throw new InvalidOperationException("Someone else changed this list at the same time, so nothing was imported. Please import the file again.");
            }
        }

        return lines;
    }

    private async Task ApplyAsync(ProgramDrug drug, SaveProgramDrugRequest request, CancellationToken cancellationToken)
    {
        string Tidy(string? value, string what, int max)
        {
            var text = value?.Trim() ?? string.Empty;
            return text.Length <= max ? text : throw new InvalidOperationException($"The {what} is too long.");
        }

        var name = Tidy(request.Name, "name", 200);
        var category = Tidy(request.Category, "group", 100);
        if (name.Length == 0 || category.Length == 0)
        {
            throw new InvalidOperationException(name.Length == 0 ? "Enter the medicine's name." : "Choose or type a group, such as Antibiotic.");
        }

        if (await _db.ProgramDrugs.AnyAsync(d => d.CareProgramId == drug.CareProgramId && d.Id != drug.Id && d.Name == name, cancellationToken))
        {
            throw new InvalidOperationException($"{name} is already on this list. If it is switched off, switch it on again.");
        }

        drug.Name = name;
        drug.Category = category;
        drug.Dosage = Tidy(request.Dosage, "dose", 100);
        drug.Frequency = Tidy(request.Frequency, "frequency", 100);
        drug.Duration = Tidy(request.Duration, "duration", 100);
        drug.IsActive = request.IsActive;
    }

    private Task<Guid?> PatientProgramAsync(Guid patientId, CancellationToken cancellationToken)
        => _db.Patients.AsNoTracking().Where(p => p.Id == patientId).Select(p => p.CareProgramId).FirstOrDefaultAsync(cancellationToken);

    private async Task RequireProgramAsync(Guid programId, CancellationToken cancellationToken)
    {
        if (!Applies || !await _db.CarePrograms.AnyAsync(p => p.Id == programId && !p.Archived, cancellationToken))
        {
            throw new InvalidOperationException("Care program not found.");
        }
    }

    /// <summary>
    /// The list in use. An outreach whose list was never edited follows the latest list of the same programme,
    /// or else the standard medicines; nothing is written just by looking.
    /// </summary>
    private async Task<List<ProgramDrug>> LoadAsync(Guid? programId, CancellationToken cancellationToken)
    {
        if (programId is null)
        {
            // Registered outside any outreach: whatever the running programmes carry.
            var running = await _db.CarePrograms.AsNoTracking()
                .Where(p => !p.Archived && p.Status == CareProgramStatus.Active && p.ProgramType != CareProgramType.Secondary)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
            var all = new List<ProgramDrug>();
            foreach (var id in running)
            {
                all.AddRange(await LoadAsync(id, cancellationToken));
            }

            return all.Count == 0
                ? Standard(Guid.Empty)
                : all.OrderByDescending(d => d.IsActive).DistinctBy(d => d.Name.ToUpperInvariant()).ToList();
        }

        var own = await _db.ProgramDrugs.AsNoTracking().Where(d => d.CareProgramId == programId).ToListAsync(cancellationToken);
        return own.Count > 0 ? own : await StartingListAsync(programId.Value, cancellationToken);
    }

    private async Task<List<ProgramDrug>> StartingListAsync(Guid programId, CancellationToken cancellationToken)
    {
        // With the guided setup only what was chosen may be used, even when that is nothing.
        if (await _db.CarePrograms.AnyAsync(p => p.Id == programId && p.SetupStep > 0, cancellationToken))
        {
            return [];
        }

        var type = await _db.CarePrograms.AsNoTracking().Where(p => p.Id == programId).Select(p => p.ProgramType).FirstOrDefaultAsync(cancellationToken);
        var previous = await _db.CarePrograms.AsNoTracking()
            .Where(p => p.ProgramType == type && p.Id != programId && _db.ProgramDrugs.Any(d => d.CareProgramId == p.Id))
            .OrderByDescending(p => p.StartDate)
            .Select(p => (Guid?)p.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var list = previous is null
            ? Standard(programId)
            : await _db.ProgramDrugs.AsNoTracking().Where(d => d.CareProgramId == previous).ToListAsync(cancellationToken);

        // Medicines this outreach already carries can be given, whatever they are called.
        var carried = await _db.OutreachStockItems.AsNoTracking()
            .Where(i => !i.Archived && i.CareProgramId == programId && i.Category == StockCategory.Medicine)
            .Select(i => i.Name)
            .ToListAsync(cancellationToken);
        list.AddRange(carried
            .Where(name => !list.Any(d => Medicines.Same(d.Name, name)))
            .Select(name => new ProgramDrug { Name = name.Trim(), Category = "Other" })
            .ToList());

        return list;
    }

    private async Task EnsureOwnListAsync(Guid programId, string actor, CancellationToken cancellationToken)
    {
        if (await _db.ProgramDrugs.AnyAsync(d => d.CareProgramId == programId, cancellationToken))
        {
            return;
        }

        var drugs = (await StartingListAsync(programId, cancellationToken)).Select(d => new ProgramDrug
        {
            Id = Guid.NewGuid(),
            CareProgramId = programId,
            Category = d.Category,
            Name = d.Name,
            Dosage = d.Dosage,
            Frequency = d.Frequency,
            Duration = d.Duration,
            IsActive = d.IsActive,
            PreviousNames = d.PreviousNames.ToList()
        }).ToList();
        foreach (var drug in drugs)
        {
            AuditHelper.SetCreated(drug, actor);
        }

        _db.ProgramDrugs.AddRange(drugs);
        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Someone else opened the same list at this moment and saved it first; theirs is the same.
            foreach (var drug in drugs)
            {
                _db.ProgramDrugs.Entry(drug).State = EntityState.Detached;
            }
        }
    }

    private static List<ProgramDrug> Standard(Guid programId)
        => StandardDrugs.All.Select(d => new ProgramDrug
        {
            CareProgramId = programId,
            Category = d.Category,
            Name = d.Name,
            Dosage = d.Dosage,
            Frequency = d.Frequency,
            Duration = d.Duration
        }).ToList();

    private static ProgramDrugDto ToDto(ProgramDrug d) => new()
    {
        Id = d.Id,
        Category = d.Category,
        Name = d.Name,
        Dosage = d.Dosage ?? string.Empty,
        Frequency = d.Frequency ?? string.Empty,
        Duration = d.Duration ?? string.Empty,
        IsActive = d.IsActive
    };
}

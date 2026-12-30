using Microsoft.AspNetCore.Components.Server.ProtectedBrowserStorage;
using Renaissance.Web.Models;

namespace Renaissance.Web.Services;

/// <summary>
/// The running outreach as the whole app sees it. Where users choose between programmes (HIM and VF+),
/// everything here follows their choice.
/// </summary>
public sealed class OutreachStateService
{
    private const string ChoiceKey = "renaissance.programme";

    private readonly ProtectedSessionStorage _session;
    private readonly ProtectedLocalStorage _local;
    private OutreachStatusDto _loaded = new();
    private OutreachStatusDto _status = new();
    private Guid? _chosenId;

    public OutreachStateService(ProtectedSessionStorage session, ProtectedLocalStorage local)
    {
        _session = session;
        _local = local;
    }

    public event Action? Changed;

    public bool IsLoaded { get; private set; }

    /// <summary>The outreach named in the username at sign-in, opened on first.</summary>
    public Guid? NamedAtSignIn { get; set; }

    public OutreachStatusDto Status => _status;

    public bool IsOutreachMode => _status.IsOutreachMode;

    public bool OutreachModuleEnabled => _status.OutreachModuleEnabled;

    public CareProgramSummaryDto? ActiveProgram => _status.ActiveProgram;

    public IReadOnlyList<CareProgramSummaryDto> ActiveSecondaryPrograms => _status.ActiveSecondaryPrograms;

    /// <summary>The most numbered cards an outreach can have, and what is suggested when cards are switched on.</summary>
    public int MaxCards => ChoosesProgramme ? 500_000 : 500;

    /// <summary>True for the company that works with HIM and VF+.</summary>
    public bool ChoosesProgramme => _loaded.ChoosesProgramme;

    /// <summary>The running programmes this person may work on.</summary>
    public IReadOnlyList<ProgrammeOptionDto> Programmes => _loaded.Programmes;

    /// <summary>True for a running Health-in-Motion outreach, where nets and condoms are prescribed and given at the Pharmacy.</summary>
    public bool IsHim(Guid? programId)
        => ChoosesProgramme && Programmes.Any(p => p.Program.Id == programId && p.Program.ProgramType == CareProgramType.Primary);

    /// <summary>The programme this person chose, while it is still running.</summary>
    public ProgrammeOptionDto? Chosen => _loaded.Programmes.FirstOrDefault(p => p.Program.Id == _chosenId);

    /// <summary>Short name of the chosen programme, or the outreach's own name when several of that programme are running.</summary>
    public string? ChosenLabel => Chosen is not { } chosen ? null
        : Programmes.Count(p => p.Program.ProgramType == chosen.Program.ProgramType) > 1
            ? chosen.Program.Name
            : ProgrammeNames.Short(chosen.Program.ProgramType);

    public bool NeedsChoice => Programmes.Count > 0 && Chosen is null;

    /// <summary>False for staff who treat the outreach's patients but were not added to it.</summary>
    public bool CanRegister => ActiveProgram is not null && Chosen?.CanRegister != false;

    /// <summary>Side activities (deworming, nets, clinics) belong to VF+, so they are left out while working on HIM.</summary>
    public bool ShowsSecondary => Programmes.Count == 0 || Chosen?.Program.ProgramType == CareProgramType.VisionFirstPlus;

    public async Task LoadAsync(RenaissanceApiClient api, CancellationToken ct = default)
        => Apply(await api.GetOutreachStatusAsync(ct));

    public void Apply(OutreachStatusDto status)
    {
        _loaded = status;
        IsLoaded = true;
        Update();
    }

    public async Task ChooseAsync(Guid programId, Guid userId, bool remember = true)
    {
        _chosenId = programId;
        Update();
        try
        {
            await _session.SetAsync(ChoiceKey, $"{userId}|{programId}");
            if (remember)
            {
                await _local.SetAsync(LastKey(userId), $"{userId}|{programId}");
            }
        }
        catch
        {
            // The choice still holds until the page is reloaded.
        }
    }

    /// <summary>
    /// Opens the app on a programme without asking: the one in use in this browser tab, else the one this person
    /// used last, else the first that is running. A programme that ended while in use is not replaced, so staff
    /// notice and choose. Returns a message to show when the app had to pick between several.
    /// </summary>
    public async Task<string?> StartAsync(RenaissanceApiClient api, Guid userId, CancellationToken ct = default)
    {
        var status = await api.GetOutreachStatusAsync(ct);
        bool IsRunning(Guid? id) => status.Programmes.Any(p => p.Program.Id == id);

        var picked = false;
        _chosenId = await ReadChoiceAsync(_session, ChoiceKey, userId);
        if (_chosenId is null && status.Programmes.Count > 0)
        {
            var last = IsRunning(NamedAtSignIn) ? NamedAtSignIn : await ReadChoiceAsync(_local, LastKey(userId), userId);
            picked = !IsRunning(last) && status.Programmes.Count > 1;
            await ChooseAsync(IsRunning(last) ? last!.Value : status.Programmes[0].Program.Id, userId, remember: false);
        }

        NamedAtSignIn = null;
        Apply(status);
        return picked && Chosen is { } chosen
            ? $"You are working on {ProgrammeNames.Short(chosen.Program.ProgramType)}: {chosen.Program.Name}. To change it, click your name at the bottom of the menu."
            : null;
    }

    private static string LastKey(Guid userId) => $"{ChoiceKey}.last.{userId}";

    private static async Task<Guid?> ReadChoiceAsync(ProtectedBrowserStorage storage, string key, Guid userId)
    {
        try
        {
            var stored = await storage.GetAsync<string>(key);
            var parts = stored.Success ? stored.Value?.Split('|') : null;
            return parts is [var user, var program] && user == userId.ToString() && Guid.TryParse(program, out var id) ? id : null;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Each sign-in starts afresh, because another person may be using this browser.</summary>
    public async Task ForgetChoiceAsync()
    {
        _chosenId = null;
        Update();
        try
        {
            await _session.DeleteAsync(ChoiceKey);
        }
        catch
        {
            // Nothing stored, or the page is closing.
        }
    }

    /// <summary>True when the outreach is a running programme other than the chosen one.</summary>
    public bool IsOtherProgramme(Guid? programId)
        => Chosen is { } chosen && programId != chosen.Program.Id && Programmes.Any(p => p.Program.Id == programId);

    /// <summary>The module's name where access is given to users and roles.</summary>
    public string AccessLabel(AppModule module)
        => ChoosesProgramme && module == AppModule.Stakeholders ? "Dashboard" : ModuleNav.DisplayName(module);

    /// <summary>The server's module list, with the names this organization uses.</summary>
    public List<ModuleDescriptorDto> Named(List<ModuleDescriptorDto> catalog)
    {
        foreach (var item in catalog.Where(m => m.Module == AppModule.Stakeholders && ChoosesProgramme))
        {
            item.Name = AccessLabel(item.Module);
        }

        return catalog;
    }

    public string ModuleLabel(AppModule module)
        => ChoosesProgramme ? ProgrammeNames.ServicePoint(module) : ModuleNav.DisplayName(module);

    /// <summary>The name of an outreach type, given as the server spells it.</summary>
    public string TypeName(string programType)
        => ChoosesProgramme && Enum.TryParse<CareProgramType>(programType, out var type) ? ProgrammeNames.Short(type) : programType;

    /// <summary>Clinics that triage can send a patient to during this outreach, with their names.</summary>
    public Dictionary<AppModule, string> ClinicTargets => Chosen is { } chosen
        ? chosen.FlowModules
            .Where(m => m is AppModule.Dental or AppModule.Optometrists)
            .ToDictionary(m => m, ProgrammeNames.ServicePoint)
        : ActiveSecondaryPrograms
            .Where(p => p.LinkedClinicalModule is AppModule.Dental or AppModule.Optometrists)
            .GroupBy(p => p.LinkedClinicalModule!.Value)
            .ToDictionary(g => g.Key, g => g.First().Name);

    public IEnumerable<ModuleNavItem> FilterModules(IEnumerable<ModuleNavItem> items)
    {
        if (!_status.IsOutreachMode)
        {
            return items;
        }

        var shown = items.Where(m => _status.FlowModules.Contains(m.Module));
        return Chosen is null
            ? shown
            : shown.OrderBy(m => _status.FlowModules.IndexOf(m.Module))
                .Select(m => m.Module == AppModule.Clients ? m : m with { Label = ProgrammeNames.ServicePoint(m.Module) });
    }

    private void Update()
    {
        _status = Programmes.Count == 0
            ? _loaded
            : new OutreachStatusDto
            {
                OutreachModuleEnabled = _loaded.OutreachModuleEnabled,
                IsOutreachMode = true,
                ActiveProgram = Chosen?.Program,
                ActiveSecondaryPrograms = ShowsSecondary ? _loaded.ActiveSecondaryPrograms : [],
                FlowModules = Chosen?.FlowModules ?? [],
                ChoosesProgramme = true,
                Programmes = _loaded.Programmes
            };
        Changed?.Invoke();
    }
}

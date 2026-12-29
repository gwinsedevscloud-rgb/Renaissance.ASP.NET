using System.Text.Json;
using MedReach.Field.Models;
using Microsoft.JSInterop;
using Renaissance.Application.Common;

namespace MedReach.Field.Services;

/// <summary>A service point this person works at.</summary>
public sealed record WaitingStation(FieldAppModule Module, string Label, string Icon, string Href);

/// <summary>One patient to attend to. <see cref="Key"/> selects them on the service point's form.</summary>
public sealed record WaitingRow(
    WaitingStation Station, Guid Key, string Name, string? Number, int Age, string AgeUnit, string Sex,
    string From, bool Urgent, string? AttendedBy, DateTime SinceUtc);

/// <summary>
/// The patients waiting for the signed-in person. The server's list is kept on the tablet so it can still be read
/// offline, and is corrected with what this tablet has recorded but not sent yet.
/// </summary>
public sealed class WaitingListService(
    IJSRuntime js,
    FieldApiClient api,
    AuthSessionService auth,
    OutreachCacheService cache,
    FieldQueueService queue,
    ConnectivityService connectivity)
{
    private const string StoreKey = "mr.field.waiting";

    private sealed class Snapshot
    {
        public Guid UserId { get; set; }
        public Guid ProgramId { get; set; }
        public DateTime FetchedAtUtc { get; set; }
        public List<WaitingPatientDto> Patients { get; set; } = [];
    }

    private Snapshot? _snapshot;

    /// <summary>When the list last came from the server, or null when it never has.</summary>
    public DateTime? UpdatedAtUtc => Current?.FetchedAtUtc;

    // A list belongs to one person on one programme.
    private Snapshot? Current
        => _snapshot is { } s && s.UserId == auth.User?.Id && s.ProgramId == cache.Chosen?.Program.Id ? s : null;

    /// <summary>The service points of the chosen programme that this person is assigned to, in patient-flow order.</summary>
    public List<WaitingStation> Stations => cache.Chosen is not { } chosen
        ? []
        : chosen.FlowModules.Where(CanAttend).Select(StationFor).OfType<WaitingStation>().ToList();

    private bool CanAttend(FieldAppModule module) => module == FieldAppModule.Optometrists
        ? auth.HasAnyModule("Optometrists", "Ophthalmologists")
        : auth.HasModule(module.ToString());

    private static WaitingStation? StationFor(FieldAppModule module)
    {
        var (icon, href) = module switch
        {
            FieldAppModule.Triage => ("bi-activity", "triage"),
            FieldAppModule.Laboratory => ("bi-eyedropper", "laboratory"),
            FieldAppModule.Consultations => ("bi-clipboard2-pulse", "consultation"),
            FieldAppModule.Pharmacy => ("bi-capsule", "pharmacy"),
            FieldAppModule.Dental => ("bi-emoji-smile", "dental"),
            FieldAppModule.Optometrists => ("bi-eye", "eye"),
            _ => ServiceForms.All.Prepend(ServiceForms.Ancillary).FirstOrDefault(f => f.Module == module.ToString()) is { } form
                ? (form.Icon, $"service/{form.Slug}")
                : (null, null)
        };
        return href is null ? null : new WaitingStation(module, ProgrammeNames.ServicePoint(module), icon!, href);
    }

    /// <summary>Reads the list kept on this tablet.</summary>
    public async Task LoadAsync()
    {
        if (_snapshot is not null)
        {
            return;
        }

        try
        {
            var json = await js.InvokeAsync<string?>("localStorage.getItem", StoreKey);
            _snapshot = string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<Snapshot>(json, JsonOptions.Default);
        }
        catch (JsonException)
        {
            // Unreadable: the next download replaces it.
        }
    }

    /// <summary>Downloads the list. Returns false when it could not, and the last one stays.</summary>
    public async Task<bool> RefreshAsync(CancellationToken ct = default)
    {
        if (!connectivity.IsOnline || auth.User?.Id is not { } userId || cache.Chosen?.Program.Id is not { } programId)
        {
            return false;
        }

        try
        {
            // Taken before asking, so anything saved meanwhile counts as newer than the list.
            var asked = DateTime.UtcNow;
            var patients = await api.GetWaitingAsync(programId, ct);
            _snapshot = new Snapshot { UserId = userId, ProgramId = programId, FetchedAtUtc = asked, Patients = patients };
            await js.InvokeVoidAsync("localStorage.setItem", StoreKey, JsonSerializer.Serialize(_snapshot, JsonOptions.Default));
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return false;
        }
    }

    public async Task ClearAsync()
    {
        _snapshot = null;
        await js.InvokeVoidAsync("localStorage.removeItem", StoreKey);
    }

    /// <summary>Everyone waiting for this person, urgent first, then by longest wait.</summary>
    public async Task<List<WaitingRow>> GetAsync()
    {
        await LoadAsync();
        var stations = Stations.ToDictionary(s => s.Module);
        if (stations.Count == 0)
        {
            return [];
        }

        var items = await queue.GetProgrammeItemsAsync();
        var here = items.Where(x => x.Type == "patient").ToList();
        var fetchedAt = UpdatedAtUtc;
        var rows = new List<WaitingRow>();

        foreach (var patient in Current?.Patients ?? [])
        {
            // Both eye queues are attended on the same form.
            var module = patient.Module == FieldAppModule.Ophthalmologists ? FieldAppModule.Optometrists : patient.Module;
            if (!stations.TryGetValue(module, out var station)
                || items.Any(x => ModuleOf(x) == module
                    && (!IsSynced(x) || x.CapturedAtUtc > fetchedAt)
                    && FieldQueueService.LinksToPatient(x, patient.RecordId, patient.PatientId)))
            {
                continue;
            }

            rows.Add(new WaitingRow(station, LocalOf(here, patient)?.ClientRecordId ?? patient.RecordId,
                patient.FullName, patient.ClientNumber, patient.Age, patient.AgeUnit, patient.Sex,
                ProgrammeNames.ServicePoint(patient.FromModule), patient.Urgent, patient.AttendedBy, patient.WaitingSinceUtc));
        }

        if (stations.TryGetValue(FieldAppModule.Triage, out var triage))
        {
            // Registered on this tablet and not sent yet, so the server cannot know they are waiting.
            rows.AddRange(here
                .Where(p => p.Patient is not null && !IsSynced(p)
                    && !items.Any(x => x.Type == "triage" && FieldQueueService.LinksToPatient(x, p.ClientRecordId, p.ServerId)))
                .Select(p => new WaitingRow(triage, p.ClientRecordId, p.DisplayName ?? p.Patient!.FullName,
                    p.ClientNumber ?? p.Patient!.ProgramPatientIdCode, p.Patient!.Age, p.Patient.AgeUnit, p.Patient.Sex,
                    ProgrammeNames.ServicePoint(FieldAppModule.Clients), false, null, p.CapturedAtUtc)));
        }

        // Someone sent to the same place twice, or to both eye queues, is still one person to attend to.
        return rows
            .OrderByDescending(r => r.Urgent)
            .ThenBy(r => r.SinceUtc)
            .GroupBy(r => (r.Station.Module, r.Key))
            .Select(g => g.First() with { AttendedBy = g.Select(r => r.AttendedBy).FirstOrDefault(by => by is not null) })
            .ToList();
    }

    /// <summary>Patients to choose from at a service point: those waiting, then those registered on this tablet.</summary>
    public async Task<List<LocalPatientOption>> GetPatientsAsync()
    {
        await LoadAsync();
        var local = await queue.GetLocalPatientsAsync();
        var elsewhere = (Current?.Patients ?? [])
            .DistinctBy(p => p.PatientId)
            .Where(p => !local.Any(l => l.ServerId == p.PatientId || l.ClientRecordId == p.TabletRecordId))
            .Select(p => new LocalPatientOption
            {
                ClientRecordId = p.RecordId,
                ServerId = p.PatientId,
                DisplayName = p.FullName,
                Status = "waiting",
                ClientNumber = p.ClientNumber,
                CapturedAtUtc = p.WaitingSinceUtc,
                Patient = new FieldPendingPatientDto
                {
                    ClientRecordId = p.RecordId,
                    CareProgramId = cache.Chosen?.Program.Id,
                    FullName = p.FullName,
                    Age = p.Age,
                    AgeUnit = p.AgeUnit,
                    Sex = p.Sex
                }
            });
        return [.. elsewhere, .. local];
    }

    private static QueueItem? LocalOf(List<QueueItem> here, WaitingPatientDto patient)
        => here.FirstOrDefault(p => p.ServerId == patient.PatientId || p.ClientRecordId == patient.TabletRecordId);

    private static bool IsSynced(QueueItem item) => string.Equals(item.Status, "synced", StringComparison.OrdinalIgnoreCase);

    private static FieldAppModule? ModuleOf(QueueItem item) => item.Type switch
    {
        "triage" => FieldAppModule.Triage,
        "laboratory" => FieldAppModule.Laboratory,
        "consultation" => FieldAppModule.Consultations,
        "pharmacy" => FieldAppModule.Pharmacy,
        "dental" => FieldAppModule.Dental,
        "eye" => FieldAppModule.Optometrists,
        "service" => Enum.TryParse<FieldAppModule>(item.Service?.Module, out var module) ? module : null,
        _ => null
    };
}

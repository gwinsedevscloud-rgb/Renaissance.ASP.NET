using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.JSInterop;
using MedReach.Field.Models;
using Renaissance.Application.Common;
using PatientRules = Renaissance.Application.Common.PatientRules;

namespace MedReach.Field.Services;

public sealed class AuthSessionService
{
    private const string TokenKey = "mr.field.token";
    private const string UserKey = "mr.field.user";
    private const string ExpiresKey = "mr.field.expires";
    private const string ReminderKey = "mr.field.passwordLater";

    /// <summary>A closed password reminder comes back after this long, and after signing out.</summary>
    public static readonly TimeSpan ReminderPause = TimeSpan.FromHours(1);

    private readonly IJSRuntime _js;

    public AuthSessionService(IJSRuntime js) => _js = js;

    public string? Token { get; private set; }
    public CurrentUserDto? User { get; private set; }
    public DateTime? ExpiresAtUtc { get; private set; }
    public bool IsAuthenticated => !string.IsNullOrWhiteSpace(Token) && User is not null;

    /// <summary>True when the signed-in user may open this module (role / user grants from login).</summary>
    public bool HasModule(string module)
    {
        if (User is null || string.IsNullOrWhiteSpace(module))
        {
            return false;
        }

        // Tenant / system admins already receive their full module list on login.
        return User.Modules.Any(m => string.Equals(m, module, StringComparison.OrdinalIgnoreCase));
    }

    public bool HasAnyModule(params string[] modules) =>
        modules.Any(HasModule);

    /// <summary>True when the access token expires within 30 minutes (or already expired).</summary>
    public bool NeedsRefresh =>
        ExpiresAtUtc is null || ExpiresAtUtc.Value <= DateTime.UtcNow.AddMinutes(30);

    public event Action? Changed;

    public async Task LoadAsync()
    {
        Token = await _js.InvokeAsync<string?>("localStorage.getItem", TokenKey);
        var userJson = await _js.InvokeAsync<string?>("localStorage.getItem", UserKey);
        User = string.IsNullOrWhiteSpace(userJson)
            ? null
            : JsonSerializer.Deserialize<CurrentUserDto>(userJson, JsonOptions.Default);
        var expires = await _js.InvokeAsync<string?>("localStorage.getItem", ExpiresKey);
        ExpiresAtUtc = DateTime.TryParse(expires, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt)
            ? dt.ToUniversalTime()
            : null;
        Changed?.Invoke();
    }

    public async Task SetAsync(LoginResponse response)
    {
        Token = response.Token;
        User = response.User;
        ExpiresAtUtc = response.ExpiresAtUtc == default
            ? DateTime.UtcNow.AddHours(8)
            : response.ExpiresAtUtc.ToUniversalTime();
        await _js.InvokeVoidAsync("localStorage.setItem", TokenKey, response.Token);
        await _js.InvokeVoidAsync("localStorage.setItem", UserKey,
            JsonSerializer.Serialize(response.User, JsonOptions.Default));
        await _js.InvokeVoidAsync("localStorage.setItem", ExpiresKey, ExpiresAtUtc.Value.ToString("O"));
        Changed?.Invoke();
    }

    public async Task ClearAsync()
    {
        Token = null;
        User = null;
        ExpiresAtUtc = null;
        await _js.InvokeVoidAsync("localStorage.removeItem", TokenKey);
        await _js.InvokeVoidAsync("localStorage.removeItem", UserKey);
        await _js.InvokeVoidAsync("localStorage.removeItem", ExpiresKey);
        await _js.InvokeVoidAsync("localStorage.removeItem", ReminderKey);
        Changed?.Invoke();
    }

    public async Task<DateTime?> ReminderClosedAtAsync()
        => DateTime.TryParse(await _js.InvokeAsync<string?>("localStorage.getItem", ReminderKey), null,
            System.Globalization.DateTimeStyles.RoundtripKind, out var closed) ? closed : null;

    public async Task CloseReminderAsync()
        => await _js.InvokeVoidAsync("localStorage.setItem", ReminderKey, DateTime.UtcNow.ToString("O"));
}

public sealed class DeviceIdentityService
{
    private const string DeviceKey = "mr.field.deviceId";
    private const string LabelKey = "mr.field.deviceLabel";
    private readonly IJSRuntime _js;

    public DeviceIdentityService(IJSRuntime js) => _js = js;

    public async Task<string> GetOrCreateAsync()
    {
        var existing = await _js.InvokeAsync<string?>("localStorage.getItem", DeviceKey);
        if (!string.IsNullOrWhiteSpace(existing))
        {
            return existing;
        }

        var id = Guid.NewGuid().ToString("N");
        await _js.InvokeVoidAsync("localStorage.setItem", DeviceKey, id);
        return id;
    }

    public async Task<string> GetLabelAsync()
    {
        var label = await _js.InvokeAsync<string?>("localStorage.getItem", LabelKey);
        return string.IsNullOrWhiteSpace(label) ? "MedReach Field tablet" : label.Trim();
    }

    public async Task SetLabelAsync(string label)
    {
        await _js.InvokeVoidAsync("localStorage.setItem", LabelKey,
            string.IsNullOrWhiteSpace(label) ? "MedReach Field tablet" : label.Trim());
    }
}

public sealed class ConnectivityService : IAsyncDisposable
{
    private readonly IJSRuntime _js;
    private DotNetObjectReference<ConnectivityService>? _self;

    public ConnectivityService(IJSRuntime js) => _js = js;

    public bool IsOnline { get; private set; } = true;

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        IsOnline = await _js.InvokeAsync<bool>("medreachConnectivity.isOnline");
        _self = DotNetObjectReference.Create(this);
        await _js.InvokeVoidAsync("medreachConnectivity.bind", _self);
    }

    [JSInvokable]
    public void SetOnline(bool online)
    {
        if (IsOnline == online)
        {
            return;
        }

        IsOnline = online;
        Changed?.Invoke();
    }

    public ValueTask DisposeAsync()
    {
        _self?.Dispose();
        return ValueTask.CompletedTask;
    }
}

internal static class JsonOptions
{
    public static readonly JsonSerializerOptions Default = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter(namingPolicy: null, allowIntegerValues: true) }
    };
}

public sealed class FieldApiClient
{
    private readonly HttpClient _http;
    private readonly AuthSessionService _auth;
    private readonly DeviceIdentityService _device;

    public FieldApiClient(HttpClient http, AuthSessionService auth, DeviceIdentityService device)
    {
        _http = http;
        _auth = auth;
        _device = device;
    }

    private void ApplyAuth()
    {
        _http.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(_auth.Token)
            ? null
            : new AuthenticationHeaderValue("Bearer", _auth.Token);
    }

    public async Task<LoginResponse?> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/login", request, JsonOptions.Default, ct);
        if (!response.IsSuccessStatusCode)
        {
            // The server says why: wrong password, locked account, or too many tries.
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
            return response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.TooManyRequests
                && body.Length is > 0 and < 300
                    ? throw new InvalidOperationException(body)
                    : null;
        }

        return await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions.Default, ct);
    }

    public async Task<LoginResponse> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var response = await _http.PostAsJsonAsync("api/auth/change-password", new { currentPassword, newPassword }, JsonOptions.Default, ct);
        if (!response.IsSuccessStatusCode)
        {
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
            throw new InvalidOperationException(body.Length is > 0 and < 300
                ? body
                : response.StatusCode == System.Net.HttpStatusCode.Unauthorized
                    ? "Your session has ended. Sign in again."
                    : "The password could not be saved. Try again.");
        }

        return (await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions.Default, ct))!;
    }

    public async Task<LoginResponse?> RefreshAsync(string token, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync(
            "api/auth/refresh",
            new RefreshTokenRequest { Token = token },
            JsonOptions.Default,
            ct);
        if (response.StatusCode >= System.Net.HttpStatusCode.InternalServerError)
        {
            // The server is failing, which says nothing about this session: do not report it as expired.
            response.EnsureSuccessStatusCode();
        }

        if (!response.IsSuccessStatusCode)
        {
            return null;
        }

        return await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions.Default, ct);
    }

    public async Task<bool> EnsureFreshTokenAsync(CancellationToken ct = default)
    {
        if (!_auth.IsAuthenticated || string.IsNullOrWhiteSpace(_auth.Token))
        {
            return false;
        }

        if (!_auth.NeedsRefresh)
        {
            return true;
        }

        return await RefreshSessionAsync(ct);
    }

    /// <summary>
    /// Always reloads the signed-in profile (modules/role) from the API so hospital
    /// module grants show up without signing out.
    /// </summary>
    public async Task<bool> RefreshSessionAsync(CancellationToken ct = default)
    {
        if (!_auth.IsAuthenticated || string.IsNullOrWhiteSpace(_auth.Token))
        {
            return false;
        }

        var refreshed = await RefreshAsync(_auth.Token, ct);
        if (refreshed is null || string.IsNullOrWhiteSpace(refreshed.Token))
        {
            return false;
        }

        await _auth.SetAsync(refreshed);
        return true;
    }

    public async Task<FieldDeviceDto?> RegisterDeviceAsync(CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var request = new FieldDeviceRegisterRequest
        {
            DeviceId = await _device.GetOrCreateAsync(),
            DeviceLabel = await _device.GetLabelAsync()
        };
        var response = await _http.PostAsJsonAsync("api/field-sync/devices/register", request, JsonOptions.Default, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            if (await EnsureFreshTokenAsync(ct))
            {
                ApplyAuth();
                response = await _http.PostAsJsonAsync("api/field-sync/devices/register", request, JsonOptions.Default, ct);
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(body)
                ? $"Device registration failed ({(int)response.StatusCode})"
                : body.Trim('"'));
        }

        return await response.Content.ReadFromJsonAsync<FieldDeviceDto>(JsonOptions.Default, ct);
    }

    /// <summary>The organization's uploaded logo as a data address, or null when there is none.</summary>
    public async Task<string?> GetLogoAsync(CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        using var response = await _http.GetAsync("api/branding/logo", ct);
        response.EnsureSuccessStatusCode();
        var content = await response.Content.ReadAsByteArrayAsync(ct);
        return content.Length == 0
            ? null
            : $"data:{response.Content.Headers.ContentType?.MediaType};base64,{Convert.ToBase64String(content)}";
    }

    public async Task<List<FieldStockDto>?> GetStockLevelsAsync(Guid? programId = null, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var response = await _http.GetAsync(programId is null ? "api/stock/levels" : $"api/stock/levels?programId={programId}", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<FieldStockDto>>(JsonOptions.Default, ct)
            : null;
    }

    /// <summary>The patient's prescriptions on the server, or null when they could not be fetched.</summary>
    public async Task<List<FieldPrescriptionDto>?> GetPrescriptionsAsync(Guid patientId, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var response = await _http.GetAsync($"api/pharmacy/by-patient/{patientId}", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<List<FieldPrescriptionDto>>(JsonOptions.Default, ct)
            : null;
    }

    /// <summary>The patient's vitals and laboratory results on the server, or null when they could not be fetched.</summary>
    public async Task<FieldPatientChecksDto?> GetPatientChecksAsync(Guid patientId, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        using var response = await _http.GetAsync($"api/patients/{patientId}/checks", ct);
        return response.IsSuccessStatusCode
            ? await response.Content.ReadFromJsonAsync<FieldPatientChecksDto>(JsonOptions.Default, ct)
            : null;
    }

    /// <summary>Patients waiting for this person at the given outreach.</summary>
    public async Task<List<WaitingPatientDto>> GetWaitingAsync(Guid programId, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"api/field-sync/waiting?deviceId={await _device.GetOrCreateAsync()}");
        request.Headers.Add("X-Programme-Id", programId.ToString());
        using var response = await _http.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<List<WaitingPatientDto>>(JsonOptions.Default, ct) ?? [];
    }

    public async Task<FieldSyncPullDto?> PullAsync(CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var deviceId = await _device.GetOrCreateAsync();
        var label = Uri.EscapeDataString(await _device.GetLabelAsync());
        var response = await _http.GetAsync(
            $"api/field-sync/pull?deviceId={deviceId}&deviceLabel={label}", ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            if (await EnsureFreshTokenAsync(ct))
            {
                ApplyAuth();
                response = await _http.GetAsync(
                    $"api/field-sync/pull?deviceId={deviceId}&deviceLabel={label}", ct);
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(body)
                ? $"Settings pull failed ({(int)response.StatusCode})"
                : body.Trim('"'));
        }

        return await response.Content.ReadFromJsonAsync<FieldSyncPullDto>(JsonOptions.Default, ct);
    }

    public async Task<FieldSyncPushResultDto?> PushAsync(FieldSyncPushRequest request, CancellationToken ct = default)
    {
        await EnsureFreshTokenAsync(ct);
        ApplyAuth();
        var response = await _http.PostAsJsonAsync("api/field-sync/push", request, JsonOptions.Default, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
        {
            if (await EnsureFreshTokenAsync(ct))
            {
                ApplyAuth();
                response = await _http.PostAsJsonAsync("api/field-sync/push", request, JsonOptions.Default, ct);
            }
        }

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(ct);
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(body)
                ? $"Sync failed ({(int)response.StatusCode})"
                : body);
        }

        return await response.Content.ReadFromJsonAsync<FieldSyncPushResultDto>(JsonOptions.Default, ct);
    }
}

public sealed class OutreachCacheService
{
    private const string CacheKey = "mr.field.pull";
    private const string ChoiceKey = "mr.field.programme";
    private readonly IJSRuntime _js;
    private FieldSyncPullDto? _pull;
    private Guid? _chosenId;

    public OutreachCacheService(IJSRuntime js) => _js = js;

    /// <summary>The last download, narrowed to the programme chosen on this tablet.</summary>
    public FieldSyncPullDto? Cached { get; private set; }

    /// <summary>The running programmes this person may work on (HIM, VF+). Empty for other organizations.</summary>
    public IReadOnlyList<ProgrammeOptionDto> Programmes => _pull?.Programmes ?? [];

    /// <summary>The programme chosen on this tablet, while it is still running.</summary>
    public ProgrammeOptionDto? Chosen => Programmes.FirstOrDefault(p => p.Program.Id == _chosenId);

    /// <summary>MedReach: medicines come from the programme's drug list only.</summary>
    public bool UsesDrugList => _pull?.ChoosesProgramme == true;

    /// <summary>Health-in-Motion: nets and condoms are prescribed in Consultation and given at the Pharmacy.</summary>
    public bool IsHim => UsesDrugList && Chosen?.Program.ProgramType == FieldCareProgramType.Primary;

    /// <summary>The medicines that may be chosen on the programme in use.</summary>
    public IReadOnlyList<ListedDrug> Drugs => Chosen?.Drugs ?? [];

    /// <summary>Service points that share one form screen and belong to the chosen programme.</summary>
    public IEnumerable<ServiceForm> Forms => Chosen is not { } chosen
        ? []
        : ServiceForms.All.Prepend(ServiceForms.Ancillary).Where(f => chosen.FlowModules.Any(m => m.ToString() == f.Module));

    public bool NeedsChoice => Programmes.Count > 0 && Chosen is null;

    /// <summary>The outreach named in the username at sign-in, opened on first.</summary>
    public Guid? NamedAtSignIn { get; private set; }

    /// <summary>Keeps the named outreach on the tablet too, in case it waits for approval and the page is opened again.</summary>
    public async Task NameAtSignInAsync(Guid userId, Guid? programId)
    {
        NamedAtSignIn = programId;
        if (programId is { } id)
        {
            await _js.InvokeVoidAsync("localStorage.setItem", LastKey(userId), id.ToString());
        }
    }

    /// <summary>False for staff who treat the outreach's patients but were not added to it.</summary>
    public bool CanRegister => Cached?.ActivePrimaryProgram is not null && Chosen?.CanRegister != false;

    /// <summary>Whether a station belongs to the chosen programme.</summary>
    public bool HasStation(params FieldAppModule[] modules)
        => Programmes.Count == 0 || Chosen?.FlowModules.Any(modules.Contains) == true;

    /// <summary>A station's name: the programme's own wording where there is one.</summary>
    public string StationName(FieldAppModule module, string usual)
        => Chosen is null ? usual : ProgrammeNames.ServicePoint(module);

    public bool IsOtherProgramme(Guid? programId)
        => Chosen is { } chosen && programId != chosen.Program.Id && Programmes.Any(p => p.Program.Id == programId);

    /// <summary>The other running programme a printed card belongs to, or null when it fits the chosen one.</summary>
    public CareProgramSummaryDto? OtherProgrammeOfCard(string? card)
    {
        var owner = Programmes
            .OrderByDescending(p => p.Program.OutreachCode.Length)
            .FirstOrDefault(p => card?.Trim().StartsWith($"{p.Program.OutreachCode}-", StringComparison.OrdinalIgnoreCase) == true);
        return owner is not null && IsOtherProgramme(owner.Program.Id) ? owner.Program : null;
    }

    /// <param name="rememberFor">The person who chose, so their next sign-in opens on the same programme.</param>
    public async Task ChooseAsync(Guid programId, Guid? rememberFor = null)
    {
        _chosenId = programId;
        Show();
        await _js.InvokeVoidAsync("localStorage.setItem", ChoiceKey, programId.ToString());
        if (rememberFor is { } userId)
        {
            await _js.InvokeVoidAsync("localStorage.setItem", LastKey(userId), programId.ToString());
        }
    }

    /// <summary>
    /// Opens the tablet on a programme without asking: the one this person used last here, else the first that is
    /// running. A programme that ended while in use is not replaced, so staff notice and choose. Returns a message
    /// to show when the tablet had to pick between several.
    /// </summary>
    public async Task<string?> StartAsync(Guid userId)
    {
        if (_chosenId is not null || Programmes.Count == 0)
        {
            return null;
        }

        var last = Programmes.FirstOrDefault(p => p.Program.Id == NamedAtSignIn)
            ?? (Guid.TryParse(await _js.InvokeAsync<string?>("localStorage.getItem", LastKey(userId)), out var id)
                ? Programmes.FirstOrDefault(p => p.Program.Id == id)
                : null);
        NamedAtSignIn = null;
        var start = last ?? Programmes[0];
        await ChooseAsync(start.Program.Id);
        return last is null && Programmes.Count > 1
            ? $"You are working on {ProgrammeNames.Short(start.Program.ProgramType)}: {start.Program.Name}. To change it, open the menu under your name."
            : null;
    }

    private static string LastKey(Guid userId) => $"{ChoiceKey}.last.{userId}";

    /// <summary>Each sign-in starts afresh, because another person may be using this tablet.</summary>
    public async Task ForgetChoiceAsync()
    {
        _chosenId = null;
        Show();
        await _js.InvokeVoidAsync("localStorage.removeItem", ChoiceKey);
    }

    private void Show()
    {
        if (_pull is null || _pull.Programmes.Count == 0)
        {
            Cached = _pull;
            return;
        }

        Cached = new FieldSyncPullDto
        {
            ServerTimeUtc = _pull.ServerTimeUtc,
            OutreachModuleEnabled = _pull.OutreachModuleEnabled,
            IsOutreachMode = _pull.IsOutreachMode,
            ActivePrimaryProgram = Chosen?.Program,
            // Side activities (deworming, nets, clinics) belong to VF+.
            ActiveSecondaryPrograms = Chosen?.Program.ProgramType == FieldCareProgramType.VisionFirstPlus ? _pull.ActiveSecondaryPrograms : [],
            ChoosesProgramme = _pull.ChoosesProgramme,
            Programmes = _pull.Programmes,
            FacilityName = _pull.FacilityName,
            Catalog = _pull.Catalog,
            StockLevels = Chosen?.StockLevels ?? []
        };
    }

    public FieldCatalogDto Catalog => Cached?.Catalog ?? new FieldCatalogDto();

    public async Task LoadAsync()
    {
        var json = await _js.InvokeAsync<string?>("localStorage.getItem", CacheKey);
        _pull = string.IsNullOrWhiteSpace(json)
            ? null
            : JsonSerializer.Deserialize<FieldSyncPullDto>(json, JsonOptions.Default);
        _chosenId = Guid.TryParse(await _js.InvokeAsync<string?>("localStorage.getItem", ChoiceKey), out var id) ? id : null;
        Show();
    }

    public async Task SaveStockAsync(List<FieldStockDto> levels)
    {
        if (_pull is null)
        {
            return;
        }

        // Each HIM or VF+ outreach has its own stock.
        if (Chosen is { } chosen)
        {
            chosen.StockLevels = levels;
        }
        else
        {
            _pull.StockLevels = levels;
        }

        await SaveAsync(_pull);
    }

    public async Task SaveAsync(FieldSyncPullDto pull)
    {
        _pull = pull;
        Show();
        await _js.InvokeVoidAsync("localStorage.setItem", CacheKey,
            JsonSerializer.Serialize(pull, JsonOptions.Default));
    }
}

public sealed class FieldQueueService
{
    private readonly IJSRuntime _js;
    private readonly AuthSessionService _auth;
    private readonly OutreachCacheService _cache;

    public FieldQueueService(IJSRuntime js, AuthSessionService auth, OutreachCacheService cache)
    {
        _js = js;
        _auth = auth;
        _cache = cache;
    }

    private string? SignedInUser => _auth.User?.UserName;

    /// <summary>A record is waiting to be sent.</summary>
    public event Action? Saved;

    public async Task EnqueueAsync(QueueItem item)
    {
        await _js.InvokeVoidAsync("medreachFieldStore.put", item);
        if (item.Status == "pending")
        {
            Saved?.Invoke();
        }
    }

    public Task EnqueuePatientAsync(FieldPendingPatientDto patient, string displayName)
    {
        patient.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = patient.ClientRecordId,
            Type = "patient",
            Status = "pending",
            CapturedAtUtc = patient.CapturedAtUtc,
            DisplayName = displayName,
            Patient = patient
        });
    }

    public Task EnqueueTriageAsync(FieldPendingTriageDto triage, string displayName)
    {
        triage.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = triage.ClientRecordId,
            Type = "triage",
            Status = "pending",
            CapturedAtUtc = triage.CapturedAtUtc,
            DisplayName = displayName,
            Triage = triage
        });
    }

    public Task EnqueueLaboratoryAsync(FieldPendingLaboratoryDto lab, string displayName)
    {
        lab.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = lab.ClientRecordId,
            Type = "laboratory",
            Status = "pending",
            CapturedAtUtc = lab.CapturedAtUtc,
            DisplayName = displayName,
            Laboratory = lab
        });
    }

    public Task EnqueueConsultationAsync(FieldPendingConsultationDto consult, string displayName)
    {
        consult.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = consult.ClientRecordId,
            Type = "consultation",
            Status = "pending",
            CapturedAtUtc = consult.CapturedAtUtc,
            DisplayName = displayName,
            Consultation = consult
        });
    }

    public Task EnqueuePharmacyAsync(FieldPendingPharmacyDto pharmacy, string displayName)
    {
        pharmacy.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = pharmacy.ClientRecordId,
            Type = "pharmacy",
            Status = "pending",
            CapturedAtUtc = pharmacy.CapturedAtUtc,
            DisplayName = displayName,
            Pharmacy = pharmacy
        });
    }

    public Task EnqueueDentalAsync(FieldPendingDentalDto dental, string displayName)
    {
        dental.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = dental.ClientRecordId,
            Type = "dental",
            Status = "pending",
            CapturedAtUtc = dental.CapturedAtUtc,
            DisplayName = displayName,
            Dental = dental
        });
    }

    public Task EnqueueEyeAsync(FieldPendingEyeDto eye, string displayName)
    {
        eye.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = eye.ClientRecordId,
            Type = "eye",
            Status = "pending",
            CapturedAtUtc = eye.CapturedAtUtc,
            DisplayName = displayName,
            Eye = eye
        });
    }

    public Task EnqueueSecondaryAsync(FieldPendingSecondaryDto secondary, string displayName)
    {
        secondary.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = secondary.ClientRecordId,
            Type = "secondary",
            Status = "pending",
            CapturedAtUtc = secondary.CapturedAtUtc,
            DisplayName = displayName,
            Secondary = secondary
        });
    }

    public Task EnqueueServiceAsync(FieldPendingServiceDto service, string displayName)
    {
        service.CapturedBy ??= SignedInUser;
        return EnqueueAsync(new QueueItem
        {
            ClientRecordId = service.ClientRecordId,
            Type = "service",
            Status = "pending",
            CapturedAtUtc = service.CapturedAtUtc,
            DisplayName = displayName,
            Service = service
        });
    }

    public async Task<List<QueueItem>> GetAllAsync()
        => await _js.InvokeAsync<List<QueueItem>>("medreachFieldStore.getAll") ?? [];

    public async Task<List<LocalPatientOption>> GetLocalPatientsAsync()
    {
        var all = await GetAllAsync();
        return all
            .Where(x => x.Type == "patient" && !_cache.IsOtherProgramme(x.Patient?.CareProgramId))
            .OrderByDescending(x => x.CapturedAtUtc)
            .Select(x => new LocalPatientOption
            {
                ClientRecordId = x.ClientRecordId,
                ServerId = x.ServerId,
                DisplayName = x.DisplayName ?? x.Patient?.FullName ?? "Patient",
                Status = x.Status,
                ClientNumber = x.ClientNumber ?? x.Patient?.ProgramPatientIdCode,
                CapturedAtUtc = x.CapturedAtUtc,
                Patient = x.Patient
            })
            .ToList();
    }

    /// <summary>Everything on the tablet except records of the other programme's patients.</summary>
    public async Task<List<QueueItem>> GetProgrammeItemsAsync()
    {
        var all = await GetAllAsync();
        var others = all.Where(x => x.Type == "patient" && _cache.IsOtherProgramme(x.Patient?.CareProgramId)).ToList();
        return others.Count == 0
            ? all
            : all.Where(x => !others.Contains(x) && !others.Any(p => LinksToPatient(x, p.ClientRecordId, p.ServerId))).ToList();
    }

    public async Task<List<QueueItem>> GetPatientEncountersAsync(Guid clientPatientRecordId, Guid? serverPatientId = null)
    {
        var all = await GetAllAsync();
        return all
            .Where(x => x.Type != "patient" && LinksToPatient(x, clientPatientRecordId, serverPatientId))
            .OrderByDescending(x => x.CapturedAtUtc)
            .ToList();
    }

    internal static bool LinksToPatient(QueueItem item, Guid clientPatientRecordId, Guid? serverPatientId)
    {
        Guid? clientLink = item.Type switch
        {
            "triage" => item.Triage?.ClientPatientRecordId,
            "laboratory" => item.Laboratory?.ClientPatientRecordId,
            "consultation" => item.Consultation?.ClientPatientRecordId,
            "pharmacy" => item.Pharmacy?.ClientPatientRecordId,
            "dental" => item.Dental?.ClientPatientRecordId,
            "eye" => item.Eye?.ClientPatientRecordId,
            "service" => item.Service?.ClientPatientRecordId,
            _ => null
        };
        Guid? serverLink = item.Type switch
        {
            "triage" => item.Triage?.ServerPatientId,
            "laboratory" => item.Laboratory?.ServerPatientId,
            "consultation" => item.Consultation?.ServerPatientId,
            "pharmacy" => item.Pharmacy?.ServerPatientId,
            "dental" => item.Dental?.ServerPatientId,
            "eye" => item.Eye?.ServerPatientId,
            "service" => item.Service?.ServerPatientId,
            _ => null
        };

        if (clientLink == clientPatientRecordId)
        {
            return true;
        }

        return serverPatientId.HasValue && serverLink == serverPatientId;
    }

    public async Task MarkSyncedAsync(Guid clientRecordId, Guid? serverId, string? clientNumber)
        => await _js.InvokeVoidAsync("medreachFieldStore.markSynced",
            clientRecordId.ToString(),
            serverId?.ToString(),
            clientNumber);

    public async Task MarkFailedAsync(Guid clientRecordId, string error)
        => await _js.InvokeVoidAsync("medreachFieldStore.markFailed", clientRecordId.ToString(), error);

    /// <summary>A patient of the chosen programme on this tablet who looks like the one being registered.</summary>
    public async Task<List<LocalPatientOption>> FindSimilarPatientsAsync(FieldPendingPatientDto patient)
        => (await GetLocalPatientsAsync())
            .Where(x => x.Patient is { } p
                && !patient.NotSameAs.Contains(x.ClientRecordId)
                && p.CareProgramId == patient.CareProgramId
                && PatientRules.LooksLikeSamePerson(
                    patient.FullName, patient.Sex, patient.Age, patient.AgeUnit, patient.PhoneNumber,
                    p.FullName, p.Sex, p.Age, p.AgeUnit, p.PhoneNumber))
            .ToList();

    /// <summary>Keeps the server's possible matches with the held patient, so staff can answer later.</summary>
    public async Task SetPossibleMatchesAsync(Guid clientRecordId, List<FieldPatientMatchDto> matches)
    {
        if ((await GetAllAsync()).FirstOrDefault(x => x.ClientRecordId == clientRecordId) is { } item)
        {
            item.PossibleMatches = matches;
            await EnqueueAsync(item);
        }
    }

    /// <summary>
    /// Records the answer for a held patient and sends it again, with the records that were waiting for it.
    /// <paramref name="same"/> is the registered patient, or null when this is a different person.
    /// </summary>
    public async Task AnswerPossibleMatchAsync(QueueItem item, FieldPatientMatchDto? same)
    {
        if (item.Patient is null)
        {
            return;
        }

        if (same is null)
        {
            item.Patient.NotSameAs.AddRange((item.PossibleMatches ?? []).Select(m => m.Id));
        }

        item.Patient.SamePatientNumber = same?.ClientNumber;
        item.PossibleMatches = null;

        // Save the answer first: the waiting records are only useful once the patient goes through.
        var waiting = (await GetAllAsync())
            .Where(x => x.Type != "patient" && x.Status == "failed" && LinksToPatient(x, item.ClientRecordId, item.ServerId));
        foreach (var record in waiting.Prepend(item))
        {
            record.Status = "pending";
            record.LastError = null;
            await EnqueueAsync(record);
        }
    }

    public async Task RetryFailedAsync()
        => await _js.InvokeVoidAsync("medreachFieldStore.retryFailed");

    public async Task DiscardAsync(Guid clientRecordId)
        => await _js.InvokeVoidAsync("medreachFieldStore.discard", clientRecordId.ToString());

    public async Task ClearSyncedAsync()
        => await _js.InvokeVoidAsync("medreachFieldStore.clearSynced");

    public async Task ExportJsonAsync()
        => await _js.InvokeVoidAsync("medreachFieldStore.exportJson");

    /// <summary>Demo samples for Field UI (progress chart / sync queue). Local IndexedDB only.</summary>
    public async Task SeedDemoSamplesAsync(Guid? careProgramId, DateTime? programStart = null, DateTime? programEnd = null)
    {
        var anchor = DateTime.UtcNow;
        if (programStart is { } start && programEnd is { } end && start != default && end != default)
        {
            if (end < start)
            {
                (start, end) = (end, start);
            }

            var midLocal = start.Date.AddDays(Math.Max(0, (end.Date - start.Date).Days / 2)).AddHours(10);
            anchor = DateTime.SpecifyKind(midLocal, DateTimeKind.Local).ToUniversalTime();
            if (anchor > DateTime.UtcNow)
            {
                anchor = DateTime.UtcNow.AddHours(-6);
            }
        }

        DateTime At(int hoursBefore) => anchor.AddHours(-hoursBefore);

        var samples = new List<QueueItem>
        {
            new()
            {
                ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111101"),
                Type = "patient",
                Status = "synced",
                CapturedAtUtc = At(30),
                DisplayName = "Patient URUK-DEMO-01",
                ClientNumber = "URUK-DEMO-01",
                ServerId = Guid.Parse("b1111111-1111-4111-8111-111111111101"),
                Patient = new FieldPendingPatientDto
                {
                    ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111101"),
                    CapturedAtUtc = At(30),
                    CareProgramId = careProgramId,
                    ProgramPatientIdCode = "URUK-DEMO-01",
                    FullName = "Patient URUK-DEMO-01",
                    Age = 34,
                    AgeUnit = "Years",
                    Sex = "Female",
                    PhoneNumber = "08030000001",
                    Tribe = "Ibibio",
                    Address = "Uruk Uso community"
                }
            },
            new()
            {
                ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111102"),
                Type = "triage",
                Status = "synced",
                CapturedAtUtc = At(26),
                DisplayName = "Patient URUK-DEMO-01 · triage",
                Triage = new FieldPendingTriageDto
                {
                    ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111102"),
                    ClientPatientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111101"),
                    CapturedAtUtc = At(26),
                    Weight = 68,
                    Height = 162,
                    Temperature = 36.8m,
                    SystolicBp = 118,
                    DiastolicBp = 76,
                    PulseRate = 78
                }
            },
            new()
            {
                ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111103"),
                Type = "laboratory",
                Status = "pending",
                CapturedAtUtc = At(8),
                DisplayName = "Patient URUK-DEMO-02 · Malaria RDT",
                Laboratory = new FieldPendingLaboratoryDto
                {
                    ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111103"),
                    CapturedAtUtc = At(8),
                    TestName = "Malaria RDT",
                    Result = "Negative",
                    Note = "Demo sample"
                }
            },
            new()
            {
                ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111104"),
                Type = "consultation",
                Status = "pending",
                CapturedAtUtc = At(5),
                DisplayName = "Patient URUK-DEMO-03 · consultation",
                Consultation = new FieldPendingConsultationDto
                {
                    ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111104"),
                    CapturedAtUtc = At(5),
                    Diagnoses = ["Malaria, uncomplicated"],
                    Treatments = ["ACT"],
                    Referred = false
                }
            },
            new()
            {
                ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111105"),
                Type = "pharmacy",
                Status = "failed",
                CapturedAtUtc = At(2),
                DisplayName = "Patient URUK-DEMO-03 · ACT",
                LastError = "Demo rejection — drug not in cached catalog",
                Pharmacy = new FieldPendingPharmacyDto
                {
                    ClientRecordId = Guid.Parse("a1111111-1111-4111-8111-111111111105"),
                    CapturedAtUtc = At(2),
                    DrugName = "Artemether-Lumefantrine",
                    Dosage = "80/480 mg",
                    Frequency = "BD",
                    Duration = "3 days",
                    MarkDispensed = true,
                    QuantityDispensed = 1
                }
            }
        };

        foreach (var item in samples)
        {
            await EnqueueAsync(item);
        }
    }
}

public sealed class SyncOrchestrator
{
    private readonly FieldQueueService _queue;
    private readonly FieldApiClient _api;
    private readonly DeviceIdentityService _device;
    private readonly OutreachCacheService _cache;
    private readonly ConnectivityService _connectivity;
    private readonly AuthSessionService _auth;

    public SyncOrchestrator(
        FieldQueueService queue,
        FieldApiClient api,
        DeviceIdentityService device,
        OutreachCacheService cache,
        ConnectivityService connectivity,
        AuthSessionService auth)
    {
        _queue = queue;
        _api = api;
        _device = device;
        _cache = cache;
        _connectivity = connectivity;
        _auth = auth;
    }

    public async Task<(bool Ok, string Message)> PullConfigAsync(CancellationToken ct = default)
    {
        if (!_auth.IsAuthenticated)
        {
            return (false, "Sign in first.");
        }

        if (!_connectivity.IsOnline)
        {
            return (false, "Offline — using cached outreach settings and catalogs.");
        }

        try
        {
            // Reload role modules so new stations (e.g. Optometry) appear without signing out.
            await _api.RefreshSessionAsync(ct);
            if (_auth.User?.MustChangePassword == true)
            {
                return (false, "Change your password first. Saved records stay on this tablet until then.");
            }

            // Announce this tablet so hospital admins can authorize or kick it out.
            var registration = await _api.RegisterDeviceAsync(ct);
            if (registration is not null
                && !string.Equals(registration.Status, "Authorized", StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(registration.Status, "Blocked", StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "This tablet was kicked out by an administrator.");
                }

                return (false, "This tablet is waiting for administrator approval on the hospital laptop (Administration → Field devices).");
            }

            var pull = await _api.PullAsync(ct);
            if (pull is null)
            {
                return (false, "Could not download outreach settings.");
            }

            await _cache.SaveAsync(pull);
            var catalogCount = pull.Catalog.LabTests.Count + pull.Catalog.Drugs.Count;
            return (true, $"Cached settings + catalogs ({catalogCount} options) for {pull.FacilityName}.");
        }
        catch (Exception ex)
        {
            return (false, ServerReach.IsUnreachable(ex) ? ServerReach.Message : ex.Message);
        }
    }

    private readonly SemaphoreSlim _onePush = new(1, 1);

    /// <summary>Sends what is waiting. One at a time, so the same record is never on its way twice.</summary>
    public async Task<(int Accepted, int Failed, string Message)> PushQueueAsync(CancellationToken ct = default)
    {
        await _onePush.WaitAsync(ct);
        try
        {
            return await PushWaitingAsync(ct);
        }
        finally
        {
            _onePush.Release();
        }
    }

    private async Task<(int Accepted, int Failed, string Message)> PushWaitingAsync(CancellationToken ct)
    {
        if (!_auth.IsAuthenticated)
        {
            return (0, 0, "Sign in first.");
        }

        if (!_connectivity.IsOnline)
        {
            return (0, 0, "Still offline — queue kept on this tablet.");
        }

        var all = await _queue.GetAllAsync();
        var pending = all.Where(x => string.Equals(x.Status, "pending", StringComparison.OrdinalIgnoreCase)).ToList();
        if (pending.Count == 0)
        {
            return (0, 0, "Nothing pending to sync.");
        }

        var request = new FieldSyncPushRequest
        {
            DeviceId = await _device.GetOrCreateAsync(),
            DeviceLabel = await _device.GetLabelAsync(),
            Patients = pending.Where(x => x.Type == "patient" && x.Patient is not null).Select(x => x.Patient!).ToList(),
            Triages = pending.Where(x => x.Type == "triage" && x.Triage is not null).Select(x => x.Triage!).ToList(),
            Laboratories = pending.Where(x => x.Type == "laboratory" && x.Laboratory is not null).Select(x => x.Laboratory!).ToList(),
            Consultations = pending.Where(x => x.Type == "consultation" && x.Consultation is not null).Select(x => x.Consultation!).ToList(),
            Pharmacies = pending.Where(x => x.Type == "pharmacy" && x.Pharmacy is not null).Select(x => x.Pharmacy!).ToList(),
            Dentals = pending.Where(x => x.Type == "dental" && x.Dental is not null).Select(x => x.Dental!).ToList(),
            Eyes = pending.Where(x => x.Type == "eye" && x.Eye is not null).Select(x => x.Eye!).ToList(),
            Secondaries = pending.Where(x => x.Type == "secondary" && x.Secondary is not null).Select(x => x.Secondary!).ToList(),
            Services = pending.Where(x => x.Type == "service" && x.Service is not null).Select(x => x.Service!).ToList()
        };

        try
        {
            var result = await _api.PushAsync(request, ct);
            if (result is null)
            {
                return (0, pending.Count, "Empty sync response.");
            }

            // Apply patient server IDs first so later retries can resolve links
            foreach (var item in result.Patients)
            {
                await ApplyResultAsync(item);
            }

            foreach (var item in result.Triages
                         .Concat(result.Laboratories)
                         .Concat(result.Consultations)
                         .Concat(result.Pharmacies)
                         .Concat(result.Dentals)
                         .Concat(result.Eyes)
                         .Concat(result.Secondaries)
                         .Concat(result.Services))
            {
                await ApplyResultAsync(item);
            }

            // The sent records are no longer counted from the queue, so take the server's new figures.
            try
            {
                if (await _api.GetStockLevelsAsync(_cache.Chosen?.Program.Id, ct) is { } levels)
                {
                    await _cache.SaveStockAsync(levels);
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
            {
                // The next refresh will bring them.
            }

            return (result.AcceptedCount, result.FailedCount,
                result.FailedCount > 0
                    ? $"Synced {result.AcceptedCount} · {result.FailedCount} need attention (see conflicts)"
                    : $"Synced {result.AcceptedCount} record(s).");
        }
        catch (Exception ex)
        {
            return (0, pending.Count, ServerReach.IsUnreachable(ex) ? ServerReach.Message : ex.Message);
        }
    }

    private async Task ApplyResultAsync(FieldSyncItemResultDto item)
    {
        if (item.Success)
        {
            await _queue.MarkSyncedAsync(item.ClientRecordId, item.ServerId, item.ClientNumber);
        }
        else
        {
            await _queue.MarkFailedAsync(item.ClientRecordId, item.Error ?? "Rejected");
            if (item.PossibleMatches.Count > 0)
            {
                await _queue.SetPossibleMatchesAsync(item.ClientRecordId, item.PossibleMatches);
            }
        }
    }
}

using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Web.Models;
using Renaissance.Web.Models.Enums;
using Renaissance.Web.ViewModels;

namespace Renaissance.Web.Services;

public class RenaissanceApiClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly HttpClient _http;

    public RenaissanceApiClient(HttpClient http)
    {
        _http = http;
    }

    // ----- Auth -----

    public async Task<LoginResponse> LoginAsync(string organizationCode, string userName, string password, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/login", new LoginRequest
        {
            OrganizationCode = organizationCode,
            UserName = userName,
            Password = password
        }, JsonOptions, ct);

        if (!response.IsSuccessStatusCode)
        {
            var body = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(body) ? "Invalid username or password." : body);
        }

        return (await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions, ct))!;
    }

    public Task<CurrentUserDto?> GetMeAsync(CancellationToken ct = default)
        => GetOrDefaultAsync<CurrentUserDto>("api/auth/me", ct);

    public async Task<LoginResponse> ChangePasswordAsync(string currentPassword, string newPassword, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/auth/change-password", new { currentPassword, newPassword }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<LoginResponse>(JsonOptions, ct))!;
    }

    public async Task ForgotPasswordAsync(string organizationCode, string userName, CancellationToken ct = default)
        => await EnsureSuccessWithMessageAsync(
            await _http.PostAsJsonAsync("api/auth/forgot-password", new { organizationCode, userName }, JsonOptions, ct), ct);

    public async Task ResetPasswordAsync(string code, string newPassword, CancellationToken ct = default)
        => await EnsureSuccessWithMessageAsync(
            await _http.PostAsJsonAsync("api/auth/reset-password", new { code, newPassword }, JsonOptions, ct), ct);

    public Task<List<SampleRecordPatient>> GetSampleRecordsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<SampleRecordPatient>>("api/sample-records", ct);

    public Task<List<TenantDto>> GetTenantsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<TenantDto>>("api/tenants", ct);

    public async Task<TenantDto> CreateTenantAsync(CreateTenantRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/tenants", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<TenantDto>(JsonOptions, ct))!;
    }

    public async Task<TenantDto> SetTenantActiveAsync(Guid id, bool isActive, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/tenants/{id}/active?isActive={isActive}", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<TenantDto>(JsonOptions, ct))!;
    }

    /// <summary>The uploaded logo as a data address, or null when there is none. No id means the signed-in person's organization.</summary>
    public async Task<string?> GetLogoAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync(LogoPath(tenantId), ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        var content = await response.Content.ReadAsByteArrayAsync(ct);
        return content.Length == 0
            ? null
            : $"data:{response.Content.Headers.ContentType?.MediaType};base64,{Convert.ToBase64String(content)}";
    }

    public async Task SaveLogoAsync(Stream stream, string fileName, Guid? tenantId = null, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent { { new StreamContent(stream), "file", fileName } };
        using var response = await _http.PutAsync(LogoPath(tenantId), content, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task RemoveLogoAsync(Guid? tenantId = null, CancellationToken ct = default)
    {
        using var response = await _http.DeleteAsync(LogoPath(tenantId), ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    private static string LogoPath(Guid? tenantId) => tenantId is null ? "api/branding/logo" : $"api/tenants/{tenantId}/logo";

    public Task<List<UserDto>> GetUsersAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<UserDto>>("api/users", ct);

    public Task<UserDto?> GetUserAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<UserDto>($"api/users/{id}", ct);

    public async Task<UserDto> CreateUserAsync(CreateUserRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/users", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<UserDto>(JsonOptions, ct))!;
    }

    public async Task<UserDto> UpdateUserAsync(Guid id, UpdateUserRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/users/{id}", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<UserDto>(JsonOptions, ct))!;
    }

    /// <summary>Emails a staff member their sign-in details, with a new password when asked or when they never chose their own.</summary>
    public async Task<UserDto> SendSignInDetailsAsync(Guid id, bool newPassword, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/users/{id}/send-sign-in-details", new { newPassword }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<UserDto>(JsonOptions, ct))!;
    }

    public async Task DeleteUserAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/users/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public Task<List<RoleDto>> GetRolesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<RoleDto>>("api/roles", ct);

    public Task<RoleDto?> GetRoleAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<RoleDto>($"api/roles/{id}", ct);

    public Task<List<ModuleDescriptorDto>> GetModuleCatalogAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<ModuleDescriptorDto>>("api/roles/modules", ct);

    public async Task<RoleDto> CreateRoleAsync(SaveRoleRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/roles", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<RoleDto>(JsonOptions, ct))!;
    }

    public async Task<RoleDto> UpdateRoleAsync(Guid id, SaveRoleRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/roles/{id}", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<RoleDto>(JsonOptions, ct))!;
    }

    public async Task DeleteRoleAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/roles/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Patients -----

    public async Task<List<Patient>> GetPatientsAsync(string? q = null, bool history = true, CancellationToken ct = default)
    {
        var url = string.IsNullOrWhiteSpace(q)
            ? "api/patients"
            : $"api/patients?q={Uri.EscapeDataString(q.Trim())}&history={(history ? "true" : "false")}";
        return await GetRequiredAsync<List<Patient>>(url, ct);
    }

    /// <summary>Patients by id without their visit history, which lists of records do not show and is slow to gather.</summary>
    public async Task<Dictionary<Guid, Patient>> GetPatientLookupAsync(CancellationToken ct = default)
        => (await GetRequiredAsync<List<Patient>>("api/patients?history=false", ct)).ToDictionary(p => p.Id);

    public Task<Patient?> GetPatientAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Patient>($"api/patients/{id}", ct);

    /// <summary>Vitals and laboratory results that guide consultation and pharmacy.</summary>
    public Task<PatientChecks?> GetPatientChecksAsync(Guid patientId, CancellationToken ct = default)
        => GetOrDefaultAsync<PatientChecks>($"api/patients/{patientId}/checks", ct);

    public async Task<string> PeekNextClientNumberAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/patients/next-client-number", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        var value = (await response.Content.ReadAsStringAsync(ct)).Trim();
        // API may return plain text (ACH0001) or a JSON-encoded string ("ACH0001")
        if (value.Length >= 2 && value.StartsWith('"') && value.EndsWith('"'))
        {
            value = value[1..^1];
        }

        return value;
    }

    public async Task<Patient> CreatePatientAsync(Patient patient, IEnumerable<Guid>? notSameAs = null, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync(
            "api/patients?" + string.Join('&', (notSameAs ?? []).Select(id => $"notSameAs={id}")), patient, JsonOptions, ct);
        await ThrowIfDuplicateAsync(response, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Patient>(JsonOptions, ct))!;
    }

    public async Task<Patient> UpdatePatientAsync(Guid id, Patient patient, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/patients/{id}", patient, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Patient>(JsonOptions, ct))!;
    }

    public async Task DeletePatientAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/patients/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task<bool> PatientExistsAsync(Guid patientId, CancellationToken ct = default)
        => await GetPatientAsync(patientId, ct) is not null;

    // ----- Dashboard -----

    public async Task<StakeholdersDashboardViewModel?> GetStakeholdersDashboardAsync(CancellationToken ct = default)
        => await GetOrDefaultAsync<StakeholdersDashboardViewModel>("api/stakeholders-dashboard", ct);

    public async Task<ClientDashboardViewModel?> GetDashboardAsync(Guid patientId, CancellationToken ct = default)
    {
        var dto = await GetOrDefaultAsync<ClientDashboardApiDto>($"api/client-dashboard/{patientId}", ct);
        if (dto?.Patient is null)
        {
            return null;
        }

        return new ClientDashboardViewModel
        {
            Patient = dto.Patient,
            Triages = dto.Triages,
            Consultations = dto.Consultations,
            Prescriptions = dto.PharmacyPrescriptions,
            Laboratories = dto.Laboratories,
            DentalConsultations = dto.DentalConsultations,
            Ancillaries = dto.Ancillaries,
            Optometrists = dto.Optometrists,
            Ophthalmologists = dto.Ophthalmologists,
            ServiceRecords = dto.ServiceRecords,
            HasPendingPharmacy = dto.HasPendingPharmacy
        };
    }

    // ----- Referrals -----

    public Task<List<ReferralQueueItem>> GetReferralQueueAsync(AppModule module, CancellationToken ct = default)
        => GetRequiredAsync<List<ReferralQueueItem>>($"api/referrals/queue/{module}", ct);

    public Task<int> GetReferralPendingCountAsync(AppModule module, CancellationToken ct = default)
        => GetRequiredAsync<int>($"api/referrals/pending-count/{module}", ct);

    public async Task<CreateReferralsResult> CreateReferralsAsync(CreateReferralsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/referrals", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CreateReferralsResult>(JsonOptions, ct))!;
    }

    public async Task<ReferralQueueItem> ReturnReferralToQueueAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/referrals/{id}/return-to-queue", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ReferralQueueItem>(JsonOptions, ct))!;
    }

    public async Task<ReferralQueueItem> ReassignReferralAsync(Guid id, ReassignReferralRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/referrals/{id}/reassign", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ReferralQueueItem>(JsonOptions, ct))!;
    }

    public Task<List<ModuleReferralCount>> GetReferralModuleCountsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<ModuleReferralCount>>("api/referrals/module-counts", ct);

    public Task<List<ReferralInboxItem>> GetReferralInboxAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<ReferralInboxItem>>("api/referrals/inbox", ct);

    public Task<List<PatientJourneyStep>> GetPatientJourneyAsync(Guid patientId, CancellationToken ct = default)
        => GetRequiredAsync<List<PatientJourneyStep>>($"api/referrals/journey/{patientId}", ct);

    public async Task MarkReferralReadAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/referrals/{id}/mark-read", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task MarkAllReferralsReadAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/referrals/mark-all-read", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task<ReferralQueueItem> ClaimReferralAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/referrals/{id}/claim", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ReferralQueueItem>(JsonOptions, ct))!;
    }

    public async Task<ReferralQueueItem> CompleteReferralAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/referrals/{id}/complete", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ReferralQueueItem>(JsonOptions, ct))!;
    }

    // ----- Triage -----

    public Task<List<Triage>> GetTriagesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Triage>>("api/triage", ct);

    public Task<List<PositiveTestDto>> GetPositiveTestsAsync(int recent, CancellationToken ct = default)
        => GetRequiredAsync<List<PositiveTestDto>>($"api/triage/positive-tests?recent={recent}", ct);

    public Task<Triage?> GetTriageAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Triage>($"api/triage/{id}", ct);

    public Task<List<Triage>> GetTriagesByPatientAsync(Guid patientId, CancellationToken ct = default)
        => GetRequiredAsync<List<Triage>>($"api/triage/by-patient/{patientId}", ct);

    public async Task<Triage> CreateTriageAsync(Triage triage, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/triage", triage, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Triage>(JsonOptions, ct))!;
    }

    public async Task<Triage> UpdateTriageAsync(Guid id, Triage triage, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/triage/{id}", triage, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Triage>(JsonOptions, ct))!;
    }

    public async Task DeleteTriageAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/triage/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Consultations -----

    public Task<List<Consultation>> GetConsultationsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Consultation>>("api/consultations", ct);

    public Task<Consultation?> GetConsultationAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Consultation>($"api/consultations/{id}", ct);

    public async Task<Consultation> CreateConsultationAsync(Consultation consultation, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/consultations", consultation, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Consultation>(JsonOptions, ct))!;
    }

    public async Task<Consultation> UpdateConsultationAsync(Guid id, Consultation consultation, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/consultations/{id}", consultation, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Consultation>(JsonOptions, ct))!;
    }

    public async Task UpdateItnDispenseAsync(Guid id, bool itnDispense, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(itnDispense, JsonOptions);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        var request = new HttpRequestMessage(HttpMethod.Patch, $"api/consultations/{id}/itn-dispense")
        {
            Content = content
        };
        var response = await _http.SendAsync(request, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task DeleteConsultationAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/consultations/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Outreach stock -----

    public Task<List<StockItem>> GetStockLevelsAsync(Guid? patientId = null, Guid? programId = null, CancellationToken ct = default)
        => GetRequiredAsync<List<StockItem>>(patientId is null
            ? programId is null ? "api/stock/levels" : $"api/stock/levels?programId={programId}"
            : $"api/stock/levels?patientId={patientId}", ct);

    public Task<List<StockItem>> GetStockAlertsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<StockItem>>("api/stock/alerts", ct);

    public Task<List<StockItem>> GetProgramStockAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<List<StockItem>>($"api/stock/programs/{programId}", ct);

    public async Task AddStockItemAsync(Guid programId, SaveStockItemRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/stock/programs/{programId}", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task UpdateStockItemAsync(Guid itemId, SaveStockItemRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/stock/items/{itemId}", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task ReceiveStockAsync(Guid itemId, int quantity, List<int>? days = null, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/stock/items/{itemId}/receive", new { quantity, days }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task RemoveStockItemAsync(Guid itemId, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/stock/items/{itemId}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Pharmacy -----

    public Task<List<PharmacyPrescription>> GetPharmacyPrescriptionsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<PharmacyPrescription>>("api/pharmacy", ct);

    public Task<PharmacyPrescription?> GetPharmacyAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<PharmacyPrescription>($"api/pharmacy/{id}", ct);

    public Task<List<PharmacyPrescription>> GetPharmacyByPatientAsync(Guid patientId, CancellationToken ct = default)
        => GetRequiredAsync<List<PharmacyPrescription>>($"api/pharmacy/by-patient/{patientId}", ct);

    public async Task<PharmacyPrescription> CreatePharmacyAsync(PharmacyPrescription prescription, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/pharmacy", prescription, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<PharmacyPrescription>(JsonOptions, ct))!;
    }

    public async Task DispensePharmacyAsync(IEnumerable<PharmacyDispenseUpdate> updates, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/pharmacy/dispense", updates, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task DeletePharmacyAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/pharmacy/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public Task<List<PharmacyConsultation>> GetPharmacyConsultationsAsync(Guid patientId, CancellationToken ct = default)
        => GetRequiredAsync<List<PharmacyConsultation>>($"api/pharmacy/consultations/{patientId}", ct);

    // ----- Drug list (MedReach) -----

    /// <summary>The medicines staff may choose for this patient.</summary>
    public Task<List<ListedDrug>> GetDrugsForPatientAsync(Guid patientId, CancellationToken ct = default)
        => GetRequiredAsync<List<ListedDrug>>($"api/drug-list/for-patient/{patientId}", ct);

    public Task<List<ProgramDrug>> GetProgramDrugsAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<List<ProgramDrug>>($"api/drug-list/programs/{programId}", ct);

    /// <summary>Adds the medicine when it has no id yet, otherwise saves the change.</summary>
    public async Task SaveProgramDrugAsync(Guid programId, ProgramDrug drug, CancellationToken ct = default)
    {
        var response = drug.Id == Guid.Empty
            ? await _http.PostAsJsonAsync($"api/drug-list/programs/{programId}", drug, JsonOptions, ct)
            : await _http.PutAsJsonAsync($"api/drug-list/{drug.Id}", drug, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    /// <summary>Reads an Excel drug list on the server. Without <paramref name="save"/> it only tells what would change.</summary>
    public async Task<List<DrugImportLine>> ImportDrugsAsync(Guid programId, byte[] file, string fileName, bool save, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent { { new ByteArrayContent(file), "file", fileName } };
        using var response = await _http.PostAsync($"api/drug-list/programs/{programId}/import?save={(save ? "true" : "false")}", content, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<List<DrugImportLine>>(JsonOptions, ct))!;
    }

    public async Task<List<DrugFileRow>> ReadDrugFileAsync(byte[] file, string fileName, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent { { new ByteArrayContent(file), "file", fileName } };
        using var response = await _http.PostAsync("api/drug-list/read", content, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<List<DrugFileRow>>(JsonOptions, ct))!;
    }

    public async Task<byte[]> GetDrugListExampleAsync(bool withQuantities = false, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"api/drug-list/example?withQuantities={(withQuantities ? "true" : "false")}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    // ----- Service points that share one form screen -----

    public Task<List<ServiceRecord>> GetServiceRecordsAsync(AppModule module, CancellationToken ct = default)
        => GetRequiredAsync<List<ServiceRecord>>($"api/service-records/{module}", ct);

    public Task<ServiceRecord?> GetServiceRecordAsync(AppModule module, Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<ServiceRecord>($"api/service-records/{module}/{id}", ct);

    public async Task CreateServiceRecordAsync(ServiceRecord record, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/service-records/{record.Module}", record, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task UpdateServiceRecordAsync(ServiceRecord record, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/service-records/{record.Module}/{record.Id}", record, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task DeleteServiceRecordAsync(AppModule module, Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/service-records/{module}/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Laboratory -----

    public Task<List<Laboratory>> GetLaboratoriesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Laboratory>>("api/laboratory", ct);

    public Task<Laboratory?> GetLaboratoryAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Laboratory>($"api/laboratory/{id}", ct);

    public async Task<Laboratory> CreateLaboratoryAsync(Laboratory laboratory, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/laboratory", laboratory, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Laboratory>(JsonOptions, ct))!;
    }

    public async Task<Laboratory> UpdateLaboratoryAsync(Guid id, Laboratory laboratory, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/laboratory/{id}", laboratory, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Laboratory>(JsonOptions, ct))!;
    }

    public async Task DeleteLaboratoryAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/laboratory/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Dental -----

    public Task<List<DentalConsultation>> GetDentalsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<DentalConsultation>>("api/dental-consultations", ct);

    public Task<DentalConsultation?> GetDentalAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<DentalConsultation>($"api/dental-consultations/{id}", ct);

    public async Task<DentalConsultation> CreateDentalAsync(DentalConsultation dental, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/dental-consultations", dental, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<DentalConsultation>(JsonOptions, ct))!;
    }

    public async Task<DentalConsultation> UpdateDentalAsync(Guid id, DentalConsultation dental, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/dental-consultations/{id}", dental, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<DentalConsultation>(JsonOptions, ct))!;
    }

    public async Task DeleteDentalAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/dental-consultations/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Ancillary -----

    public Task<List<Ancillary>> GetAncillariesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Ancillary>>("api/ancillary-services", ct);

    public Task<Ancillary?> GetAncillaryAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Ancillary>($"api/ancillary-services/{id}", ct);

    public async Task<Ancillary> CreateAncillaryAsync(Ancillary ancillary, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/ancillary-services", ancillary, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Ancillary>(JsonOptions, ct))!;
    }

    public async Task<Ancillary> UpdateAncillaryAsync(Guid id, Ancillary ancillary, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/ancillary-services/{id}", ancillary, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Ancillary>(JsonOptions, ct))!;
    }

    public async Task DeleteAncillaryAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/ancillary-services/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Optometrists -----

    public Task<List<Optometrist>> GetOptometristsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Optometrist>>("api/optometrists", ct);

    public Task<Optometrist?> GetOptometristAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Optometrist>($"api/optometrists/{id}", ct);

    public async Task<Optometrist> CreateOptometristAsync(Optometrist optometrist, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/optometrists", optometrist, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Optometrist>(JsonOptions, ct))!;
    }

    public async Task<Optometrist> UpdateOptometristAsync(Guid id, Optometrist optometrist, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/optometrists/{id}", optometrist, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Optometrist>(JsonOptions, ct))!;
    }

    public async Task DeleteOptometristAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/optometrists/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Ophthalmologists -----

    public Task<List<Ophthalmologist>> GetOphthalmologistsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<Ophthalmologist>>("api/ophthalmologists", ct);

    public Task<Ophthalmologist?> GetOphthalmologistAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<Ophthalmologist>($"api/ophthalmologists/{id}", ct);

    public async Task<Ophthalmologist> CreateOphthalmologistAsync(Ophthalmologist ophthalmologist, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/ophthalmologists", ophthalmologist, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Ophthalmologist>(JsonOptions, ct))!;
    }

    public async Task<Ophthalmologist> UpdateOphthalmologistAsync(Guid id, Ophthalmologist ophthalmologist, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/ophthalmologists/{id}", ophthalmologist, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Ophthalmologist>(JsonOptions, ct))!;
    }

    public async Task DeleteOphthalmologistAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/ophthalmologists/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    // ----- Backups -----

    public async Task<List<BackupInfoDto>> GetBackupsAsync(CancellationToken ct = default)
    {
        var response = await _http.GetAsync("api/backups", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return await response.Content.ReadFromJsonAsync<List<BackupInfoDto>>(JsonOptions, ct) ?? [];
    }

    public async Task<BackupCreateResultDto> CreateBackupAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/backups", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<BackupCreateResultDto>(JsonOptions, ct))!;
    }

    public async Task<byte[]> DownloadBackupAsync(string fileName, CancellationToken ct = default)
    {
        var encoded = Uri.EscapeDataString(fileName);
        var response = await _http.GetAsync($"api/backups/{encoded}/download", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public async Task DeleteBackupAsync(string fileName, CancellationToken ct = default)
    {
        var encoded = Uri.EscapeDataString(fileName);
        var response = await _http.DeleteAsync($"api/backups/{encoded}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task<BackupRestoreResultDto> RestoreBackupAsync(Stream stream, string fileName, CancellationToken ct = default)
    {
        using var content = new MultipartFormDataContent();
        var fileContent = new StreamContent(stream);
        fileContent.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/zip");
        content.Add(fileContent, "file", fileName);

        var response = await _http.PostAsync("api/backups/restore", content, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<BackupRestoreResultDto>(JsonOptions, ct))!;
    }

    // ----- Settings -----

    public Task<PublicHospitalSettingsDto?> GetPublicSettingsAsync(CancellationToken ct = default)
        => GetOrDefaultAsync<PublicHospitalSettingsDto>("api/settings/public", ct);

    public Task<List<FieldDeviceDto>?> GetFieldDevicesAsync(CancellationToken ct = default)
        => GetOrDefaultAsync<List<FieldDeviceDto>>("api/field-sync/devices", ct);

    public async Task<FieldDeviceDto> AuthorizeFieldDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/field-sync/devices/{Uri.EscapeDataString(deviceId)}/authorize", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<FieldDeviceDto>(JsonOptions, ct))!;
    }

    public async Task<FieldDeviceDto> BlockFieldDeviceAsync(string deviceId, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/field-sync/devices/{Uri.EscapeDataString(deviceId)}/block", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<FieldDeviceDto>(JsonOptions, ct))!;
    }

    public Task<FieldForwardStatusDto> GetFieldForwardStatusAsync(CancellationToken ct = default)
        => GetRequiredAsync<FieldForwardStatusDto>("api/field-forward/status", ct);

    public async Task<FieldForwardUploadResultDto> UploadFieldForwardAsync(
        FieldForwardUploadRequest request,
        CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/field-forward/upload", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<FieldForwardUploadResultDto>(JsonOptions, ct))!;
    }

    /// <summary>True on an outreach computer that was never set up.</summary>
    public async Task<bool> IsNewComputerAsync(CancellationToken ct = default)
        => (await GetOrDefaultAsync<NewComputerDto>("api/cloud-connection/start", ct))?.New == true;

    public Task<DownloadOutreachResultDto> StartComputerAsync(ConnectComputerRequest request, CancellationToken ct = default)
        => CloudAsync<DownloadOutreachResultDto>("start", request, ct);

    public Task<bool> ConnectComputerAsync(ConnectComputerRequest request, CancellationToken ct = default)
        => CloudAsync<bool>("connect", request, ct);

    public Task<bool> DisconnectComputerAsync(CancellationToken ct = default)
        => CloudAsync<bool>("disconnect", new { }, ct);

    public async Task<List<CloudOutreachDto>> GetCloudOutreachesAsync(CancellationToken ct = default)
    {
        using var response = await _http.GetAsync("api/cloud-connection/outreaches", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<List<CloudOutreachDto>>(JsonOptions, ct))!;
    }

    public Task<DownloadOutreachResultDto> DownloadOutreachAsync(string? outreachCode, CancellationToken ct = default)
        => CloudAsync<DownloadOutreachResultDto>("download", new { outreachCode }, ct);

    private async Task<T> CloudAsync<T>(string action, object body, CancellationToken ct)
    {
        var response = await _http.PostAsJsonAsync("api/cloud-connection/" + action, body, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct))!;
    }

    public Task<HospitalSettingsDto> GetHospitalSettingsAsync(CancellationToken ct = default)
        => GetRequiredAsync<HospitalSettingsDto>("api/settings", ct);

    public async Task<HospitalSettingsDto> UpdateHospitalSettingsAsync(UpdateHospitalSettingsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/settings", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<HospitalSettingsDto>(JsonOptions, ct))!;
    }

    public Task<LanAccessStatusDto> GetLanAccessStatusAsync(CancellationToken ct = default)
        => GetRequiredAsync<LanAccessStatusDto>("api/settings/lan/status", ct);

    public async Task<LanAccessUnlockResponse> UnlockLanAccessAsync(string password, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/settings/lan/unlock", new LanAccessUnlockRequest
        {
            Password = password
        }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<LanAccessUnlockResponse>(JsonOptions, ct))!;
    }

    public Task<LanSettingsDto> GetLanSettingsAsync(CancellationToken ct = default)
        => GetRequiredAsync<LanSettingsDto>("api/settings/lan", ct);

    public Task<DeploymentInfoDto> GetDeploymentInfoAsync(CancellationToken ct = default)
        => GetRequiredAsync<DeploymentInfoDto>("api/settings/deployment", ct);

    public Task<LanServerLaunchInfoDto> GetLanLauncherAsync(CancellationToken ct = default)
        => GetRequiredAsync<LanServerLaunchInfoDto>("api/settings/lan/launcher", ct);

    public async Task<LanServerLaunchResultDto> InstallLanDesktopShortcutAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/settings/lan/desktop-shortcut", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<LanServerLaunchResultDto>(JsonOptions, ct))!;
    }

    public async Task<LanServerLaunchResultDto> StartLanServerAsync(CancellationToken ct = default)
    {
        var response = await _http.PostAsync("api/settings/lan/start", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<LanServerLaunchResultDto>(JsonOptions, ct))!;
    }

    public async Task<LanSettingsDto> UpdateLanSettingsAsync(UpdateLanSettingsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/settings/lan", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<LanSettingsDto>(JsonOptions, ct))!;
    }

    public async Task ChangeLanAccessPasswordAsync(ChangeLanAccessPasswordRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/settings/lan/password", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public Task<HospitalModulesConfigDto> GetHospitalModulesConfigAsync(CancellationToken ct = default)
        => GetRequiredAsync<HospitalModulesConfigDto>("api/settings/modules", ct);

    public async Task<HospitalModulesConfigDto> UpdateHospitalModulesConfigAsync(UpdateHospitalModulesRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/settings/modules", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<HospitalModulesConfigDto>(JsonOptions, ct))!;
    }

    public Task<HospitalModulesStateDto> GetActiveHospitalModulesAsync(CancellationToken ct = default)
        => GetRequiredAsync<HospitalModulesStateDto>("api/settings/modules/active", ct);

    // ----- Exports -----

    public Task<List<ExportModuleInfoDto>> GetExportModulesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<ExportModuleInfoDto>>("api/exports/modules", ct);

    public Task<List<ExportOutreachOptionDto>> GetExportOutreachOptionsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<ExportOutreachOptionDto>>("api/exports/outreach-options", ct);

    public async Task<ExportPreviewDto> PreviewExportAsync(ExportRecordsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/exports/preview", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ExportPreviewDto>(JsonOptions, ct))!;
    }

    public async Task<(byte[] Content, string FileName)> DownloadExportAsync(ExportRecordsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/exports/download", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        var fileName = response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
            ?? $"renaissance-export-{DateTime.UtcNow:yyyyMMdd-HHmm}.xlsx";
        return (await response.Content.ReadAsByteArrayAsync(ct), fileName);
    }

    // ----- Performance -----

    public Task<StaffPerformanceReport> GetPerformanceAsync(
        Guid? careProgramId, DateTime? fromUtc, DateTime? toUtc, CancellationToken ct = default)
    {
        var query = new List<string>();
        if (careProgramId is { } program) query.Add($"careProgramId={program}");
        if (fromUtc is { } from) query.Add($"from={Uri.EscapeDataString(from.ToString("O"))}");
        if (toUtc is { } to) query.Add($"to={Uri.EscapeDataString(to.ToString("O"))}");
        return GetRequiredAsync<StaffPerformanceReport>($"api/performance?{string.Join('&', query)}", ct);
    }

    // ----- Care Programs -----

    public Task<OutreachStatusDto> GetOutreachStatusAsync(CancellationToken ct = default)
        => GetRequiredAsync<OutreachStatusDto>("api/care-programs/outreach-status", ct);

    public Task<PeopleSeenDto> GetPeopleSeenAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<PeopleSeenDto>($"api/care-programs/{programId}/people-seen", ct);

    public Task<List<CareProgramDto>> GetCareProgramsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<CareProgramDto>>("api/care-programs", ct);

    public Task<CareProgramDto?> GetCareProgramAsync(Guid id, CancellationToken ct = default)
        => GetOrDefaultAsync<CareProgramDto>($"api/care-programs/{id}", ct);

    public async Task<CareProgramDto> CreateCareProgramAsync(SaveCareProgramRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/care-programs", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CareProgramDto>(JsonOptions, ct))!;
    }

    public async Task<CareProgramDto> UpdateCareProgramAsync(Guid id, SaveCareProgramRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/care-programs/{id}", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CareProgramDto>(JsonOptions, ct))!;
    }

    public async Task DeleteCareProgramAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.DeleteAsync($"api/care-programs/{id}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public async Task<CareProgramDto> ActivateCareProgramAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/care-programs/{id}/activate", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CareProgramDto>(JsonOptions, ct))!;
    }

    public async Task<CareProgramDto> EndCareProgramAsync(Guid id, CancellationToken ct = default)
    {
        var response = await _http.PostAsync($"api/care-programs/{id}/end", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CareProgramDto>(JsonOptions, ct))!;
    }

    public async Task<GenerateProgramIdsResult> GenerateProgramIdsAsync(Guid id, GenerateProgramIdsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync($"api/care-programs/{id}/generate-ids", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<GenerateProgramIdsResult>(JsonOptions, ct))!;
    }

    public async Task<CareProgramDto> SetupQueueTagsAsync(Guid id, int count = 500, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync(
            $"api/care-programs/{id}/setup-queue-tags",
            new SetupQueueTagsRequest { Count = count },
            JsonOptions,
            ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<CareProgramDto>(JsonOptions, ct))!;
    }

    public Task<List<ProgramPatientIdDto>> GetProgramPatientIdsAsync(Guid id, ProgramPatientIdStatus? status = null, CancellationToken ct = default)
    {
        var url = status.HasValue
            ? $"api/care-programs/{id}/patient-ids?status={status.Value}"
            : $"api/care-programs/{id}/patient-ids";
        return GetRequiredAsync<List<ProgramPatientIdDto>>(url, ct);
    }

    /// <summary>One sheet of 500 numbered cards, counted from 1.</summary>
    public Task<List<ProgramPatientIdDto>> GetCardSheetAsync(Guid id, int sheet, CancellationToken ct = default)
        => GetRequiredAsync<List<ProgramPatientIdDto>>($"api/care-programs/{id}/patient-ids?sheet={sheet}", ct);

    public async Task<ValidateProgramIdResult> ValidateProgramPatientIdAsync(string code, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/care-programs/validate-id", new ValidateProgramIdRequest { Code = code }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ValidateProgramIdResult>(JsonOptions, ct))!;
    }

    public async Task<ResolveProgramIdResult> ResolveProgramPatientIdAsync(string code, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/care-programs/resolve-id", new ValidateProgramIdRequest { Code = code }, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ResolveProgramIdResult>(JsonOptions, ct))!;
    }

    public async Task<Patient> RegisterOutreachPatientAsync(RegisterOutreachPatientRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/care-programs/register-patient", request, JsonOptions, ct);
        await ThrowIfDuplicateAsync(response, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<Patient>(JsonOptions, ct))!;
    }

    public Task<OutreachModuleSettingsDto> GetOutreachModuleSettingsAsync(CancellationToken ct = default)
        => GetRequiredAsync<OutreachModuleSettingsDto>("api/settings/outreach-module", ct);

    public async Task<OutreachModuleSettingsDto> UpdateOutreachModuleSettingsAsync(UpdateOutreachModuleSettingsRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync("api/settings/outreach-module", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<OutreachModuleSettingsDto>(JsonOptions, ct))!;
    }

    public Task<List<CareProgramSummaryDto>> GetAccessibleSecondaryProgramsAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<CareProgramSummaryDto>>("api/secondary-outreach/accessible", ct);

    public async Task<SecondaryOutreachRegistrationDto> RegisterSecondaryOutreachAsync(RegisterSecondaryOutreachRequest request, CancellationToken ct = default)
    {
        var response = await _http.PostAsJsonAsync("api/secondary-outreach/register", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<SecondaryOutreachRegistrationDto>(JsonOptions, ct))!;
    }

    public Task<List<SecondaryOutreachRegistrationDto>> GetSecondaryRegistrationsAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<List<SecondaryOutreachRegistrationDto>>($"api/secondary-outreach/{programId}/registrations", ct);

    public Task<List<SecondaryOutreachEnrollmentDto>> GetSecondaryEnrolledAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<List<SecondaryOutreachEnrollmentDto>>($"api/secondary-outreach/{programId}/enrolled", ct);

    public async Task UpdateCareProgramStaffAsync(Guid programId, UpdateCareProgramStaffRequest request, CancellationToken ct = default)
    {
        var response = await _http.PutAsJsonAsync($"api/secondary-outreach/{programId}/staff", request, JsonOptions, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public Task<ConsolidatedReportDto> GetConsolidatedReportAsync(CareProgramType? programType, string? location, CancellationToken ct = default)
        => GetRequiredAsync<ConsolidatedReportDto>(
            $"api/stakeholders-dashboard/consolidated?programType={programType}&location={Uri.EscapeDataString(location ?? string.Empty)}", ct);

    public Task<Dictionary<string, string>> GetStaffNamesAsync(CancellationToken ct = default)
        => GetRequiredAsync<Dictionary<string, string>>("api/staff-names", ct);

    public Task<HimReport> GetHimReportAsync(Guid? programId, DateTime? from, DateTime? to, CancellationToken ct = default)
        => GetRequiredAsync<HimReport>(
            $"api/stakeholders-dashboard/him-report?careProgramId={programId}&from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}", ct);

    public Task<OutreachStakeholdersDashboardDto> GetOutreachReportAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<OutreachStakeholdersDashboardDto>($"api/stakeholders-dashboard/outreach/{programId}", ct);

    public Task<StakeholdersOutreachOverviewDto> GetStakeholdersOutreachOverviewAsync(CancellationToken ct = default)
        => GetRequiredAsync<StakeholdersOutreachOverviewDto>("api/stakeholders-dashboard/outreach-overview", ct);

    public Task<ProgrammeSetup> GetProgrammeSetupAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<ProgrammeSetup>($"api/care-programs/{programId}/setup", ct);

    public Task<ProgrammeSetup> SaveServicePointsAsync(Guid programId, IEnumerable<AppModule> points, bool draft = false, CancellationToken ct = default)
        => SaveSetupAsync(HttpMethod.Put, programId, $"service-points{Draft(draft)}", new { ServicePoints = points.ToList() }, ct);

    public Task<ProgrammeSetup> SaveSetupItemsAsync(Guid programId, List<SetupItem> items, bool lab, bool draft = false, CancellationToken ct = default)
        => SaveSetupAsync(HttpMethod.Put, programId, (lab ? "lab-tests" : "items") + Draft(draft), items, ct);

    public Task<ProgrammeSetup> SetConnectionAsync(Guid programId, bool worksOffline, CancellationToken ct = default)
        => SaveSetupAsync(HttpMethod.Put, programId, "connection", new { WorksOffline = worksOffline }, ct);

    public Task<ProgrammeSetup> FinishSetupAsync(Guid programId, bool start, CancellationToken ct = default)
        => SaveSetupAsync(HttpMethod.Post, programId, "finish", new { Start = start }, ct);

    public Task<ProgrammeSetup> GetProgrammeCopyAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<ProgrammeSetup>($"api/care-programs/{programId}/setup/copy", ct);

    public Task<ProgrammeSetup> CopyProgrammeAsync(Guid programId, CopyProgrammeRequest request, CancellationToken ct = default)
        => SaveSetupAsync(HttpMethod.Post, programId, "copy", request, ct);

    public async Task ReachSetupStepAsync(Guid programId, int step, CancellationToken ct = default)
    {
        using var response = await _http.PutAsync($"api/care-programs/{programId}/setup/step/{step}", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    /// <summary>A draft keeps an unfinished step as it is.</summary>
    private static string? Draft(bool draft) => draft ? "?draft=true" : null;

    private async Task<ProgrammeSetup> SaveSetupAsync(HttpMethod method, Guid programId, string part, object body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, $"api/care-programs/{programId}/setup/{part}")
        {
            Content = JsonContent.Create(body, options: JsonOptions)
        };
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<ProgrammeSetup>(JsonOptions, ct))!;
    }

    public Task<DailyStock> GetDailyStockAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<DailyStock>($"api/stock/programs/{programId}/daily", ct);

    // ----- Feedback on outreaches -----

    /// <summary>Null when there is no form at that address.</summary>
    public Task<PublicFeedbackDto?> OpenFeedbackFormAsync(string token, CancellationToken ct = default)
        => token.Length == 12 && token.All(char.IsAsciiLetterOrDigit)
            ? GetOrDefaultAsync<PublicFeedbackDto>($"api/feedback-form/{token}", ct)
            : Task.FromResult<PublicFeedbackDto?>(null);

    public Task<SendFeedbackResult> SendFeedbackAsync(string token, SendFeedbackRequest request, CancellationToken ct = default)
        => FeedbackAsync<SendFeedbackResult>(HttpMethod.Post, $"api/feedback-form/{token}", request, ct);

    public Task<List<FeedbackOutreachDto>> GetFeedbackOutreachesAsync(CancellationToken ct = default)
        => GetRequiredAsync<List<FeedbackOutreachDto>>("api/feedback/outreaches", ct);

    public Task<FeedbackResultsDto> GetFeedbackResultsAsync(Guid? programId, CancellationToken ct = default)
        => GetRequiredAsync<FeedbackResultsDto>($"api/feedback/results?careProgramId={programId}", ct);

    public async Task<byte[]> DownloadFeedbackAsync(Guid? programId, CancellationToken ct = default)
    {
        using var response = await _http.GetAsync($"api/feedback/results/excel?careProgramId={programId}", ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    public Task<FeedbackLinkDto> GetFeedbackLinkAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<FeedbackLinkDto>($"api/feedback/{programId}", ct);

    public Task<FeedbackLinkDto> SetFeedbackOpenAsync(Guid programId, bool open, CancellationToken ct = default)
        => FeedbackAsync<FeedbackLinkDto>(HttpMethod.Put, $"api/feedback/{programId}/open?open={open}", null, ct);

    public Task<FeedbackPatientsDto> GetFeedbackPatientsAsync(Guid programId, string? search, bool all, int page, CancellationToken ct = default)
        => GetRequiredAsync<FeedbackPatientsDto>($"api/feedback/{programId}/patients?search={Uri.EscapeDataString(search ?? "")}&all={all}&page={page}", ct);

    public Task<FeedbackPhonesDto> GetFeedbackPhonesAsync(Guid programId, CancellationToken ct = default)
        => GetRequiredAsync<FeedbackPhonesDto>($"api/feedback/{programId}/phones", ct);

    public async Task MarkFeedbackSentAsync(Guid programId, Guid patientId, CancellationToken ct = default)
    {
        using var response = await _http.PostAsync($"api/feedback/{programId}/sent/{patientId}", null, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
    }

    public Task<int> MarkFeedbackSentAsync(Guid programId, DateTime asOf, CancellationToken ct = default)
        => FeedbackAsync<int>(HttpMethod.Post, $"api/feedback/{programId}/sent?asOf={Uri.EscapeDataString(asOf.ToString("O"))}", null, ct);

    public Task<FeedbackEmailResult> EmailFeedbackAsync(Guid programId, List<string> addresses, CancellationToken ct = default)
        => FeedbackAsync<FeedbackEmailResult>(HttpMethod.Post, $"api/feedback/{programId}/email", new FeedbackEmailRequest(addresses), ct);

    private async Task<T> FeedbackAsync<T>(HttpMethod method, string url, object? body, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, url) { Content = body is null ? null : JsonContent.Create(body, options: JsonOptions) };
        using var response = await _http.SendAsync(request, ct);
        await EnsureSuccessWithMessageAsync(response, ct);
        return (await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct))!;
    }

    // ----- Helpers -----

    private static async Task ThrowIfDuplicateAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.StatusCode == System.Net.HttpStatusCode.UnprocessableEntity
            && await response.Content.ReadFromJsonAsync<PossibleDuplicate>(JsonOptions, ct) is { Matches.Count: > 0 } duplicate)
        {
            throw new PossibleDuplicateException(duplicate);
        }
    }

    private static async Task EnsureSuccessWithMessageAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }

        var body = (await response.Content.ReadAsStringAsync(ct)).Trim().Trim('"');
        if (response.StatusCode == System.Net.HttpStatusCode.Conflict && body.Length > 0)
        {
            throw new RecordChangedException(body);
        }

        throw new InvalidOperationException(string.IsNullOrWhiteSpace(body)
            ? $"Request failed ({(int)response.StatusCode})."
            : body);
    }

    private async Task<T> GetRequiredAsync<T>(string url, CancellationToken ct)
    {
        var response = await _http.GetAsync(url, ct);
        response.EnsureSuccessStatusCode();
        var value = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return value ?? throw new InvalidOperationException($"Empty response from {url}");
    }

    private async Task<T?> GetOrDefaultAsync<T>(string url, CancellationToken ct) where T : class
    {
        var response = await _http.GetAsync(url, ct);
        if (response.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }

        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
    }

    private sealed class ClientDashboardApiDto
    {
        public Patient? Patient { get; set; }
        public List<Triage> Triages { get; set; } = [];
        public List<Consultation> Consultations { get; set; } = [];
        public List<DentalConsultation> DentalConsultations { get; set; } = [];
        public List<Laboratory> Laboratories { get; set; } = [];
        public List<PharmacyPrescription> PharmacyPrescriptions { get; set; } = [];
        public List<Ancillary> Ancillaries { get; set; } = [];
        public List<Optometrist> Optometrists { get; set; } = [];
        public List<Ophthalmologist> Ophthalmologists { get; set; } = [];
        public List<ServiceRecord> ServiceRecords { get; set; } = [];
        public bool HasPendingPharmacy { get; set; }
    }
}

public class PharmacyDispenseUpdate
{
    public Guid Id { get; set; }
    public DispensationStatus Status { get; set; }
    public int? QuantityDispensed { get; set; }
    public int? DaysSupplied { get; set; }
    public string? DispensationNote { get; set; }
    public bool Dispensed { get; set; }
    public bool Substituted { get; set; }
    public string? SubstituteDrug { get; set; }
    public string? SubstituteDose { get; set; }
    public string? SubstituteReason { get; set; }
}

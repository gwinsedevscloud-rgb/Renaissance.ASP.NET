using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Infrastructure.Services;

public class FieldForwardService : IFieldForwardService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    /// <summary>One request keeps uploading for this long, so the person does not have to press again every 40 records.</summary>
    private static readonly TimeSpan UploadTime = TimeSpan.FromSeconds(40);

    /// <summary>Two open pages must not queue the same visits at once.</summary>
    private static readonly SemaphoreSlim QueueLock = new(1, 1);

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly DeploymentOptions _deployment;
    private readonly IHttpClientFactory _httpClientFactory;

    public FieldForwardService(
        IApplicationDbContext db,
        ITenantContext tenant,
        IOptions<DeploymentOptions> deployment,
        IHttpClientFactory httpClientFactory)
    {
        _db = db;
        _tenant = tenant;
        _deployment = deployment.Value;
        _httpClientFactory = httpClientFactory;
    }

    public async Task<FieldForwardStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_deployment.EnableCloudUpload)
        {
            return new FieldForwardStatusDto
            {
                Enabled = false,
                DefaultCloudApiBaseUrl = NormalizeBaseUrl(_deployment.CloudApiBaseUrl)
            };
        }

        await QueueVisitsAsync(cancellationToken);

        var pending = await _db.FieldForwardOutboxes.AsNoTracking()
            .CountAsync(x => x.Status == FieldForwardStatuses.Pending, cancellationToken);
        var failed = await _db.FieldForwardOutboxes.AsNoTracking()
            .CountAsync(x => x.Status == FieldForwardStatuses.Failed, cancellationToken);
        var uploaded = await _db.FieldForwardOutboxes.AsNoTracking()
            .CountAsync(x => x.Status == FieldForwardStatuses.Uploaded, cancellationToken);

        var oldestPending = await _db.FieldForwardOutboxes.AsNoTracking()
            .Where(x => x.Status == FieldForwardStatuses.Pending)
            .OrderBy(x => x.QueuedAtUtc)
            .Select(x => (DateTime?)x.QueuedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var lastUploaded = await _db.FieldForwardOutboxes.AsNoTracking()
            .Where(x => x.Status == FieldForwardStatuses.Uploaded && x.UploadedAtUtc != null)
            .OrderByDescending(x => x.UploadedAtUtc)
            .Select(x => x.UploadedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        var recentFailures = await _db.FieldForwardOutboxes.AsNoTracking()
            .Where(x => x.Status == FieldForwardStatuses.Failed)
            .OrderByDescending(x => x.QueuedAtUtc)
            .Take(20)
            .Select(x => new FieldForwardItemDto
            {
                ClientRecordId = x.ClientRecordId,
                RecordType = x.RecordType,
                ClientNumber = x.ClientNumber,
                Status = x.Status,
                LastError = x.LastError,
                CapturedAtUtc = x.CapturedAtUtc,
                QueuedAtUtc = x.QueuedAtUtc,
                UploadedAtUtc = x.UploadedAtUtc
            })
            .ToListAsync(cancellationToken);

        return new FieldForwardStatusDto
        {
            Enabled = true,
            DefaultCloudApiBaseUrl = NormalizeBaseUrl(_deployment.CloudApiBaseUrl),
            PendingCount = pending,
            FailedCount = failed,
            UploadedCount = uploaded,
            OldestPendingUtc = oldestPending,
            LastUploadedUtc = lastUploaded,
            RecentFailures = recentFailures
        };
    }

    public async Task<FieldForwardUploadResultDto> UploadAsync(
        FieldForwardUploadRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!_deployment.EnableCloudUpload)
        {
            throw new InvalidOperationException(
                "Cloud upload is only available on a LAN outreach laptop (Deployment:EnableCloudUpload).");
        }

        if (string.IsNullOrWhiteSpace(request.OrganizationCode)
            || string.IsNullOrWhiteSpace(request.UserName)
            || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new InvalidOperationException("Organization code, username and password are required.");
        }

        var baseUrl = NormalizeBaseUrl(
            string.IsNullOrWhiteSpace(request.CloudApiBaseUrl)
                ? _deployment.CloudApiBaseUrl
                : request.CloudApiBaseUrl);

        var batchSize = request.BatchSize is >= 1 and <= 100 ? request.BatchSize : 40;

        await QueueVisitsAsync(cancellationToken);

        var attempted = 0;
        var refused = new List<Guid>();
        var pending = await NextBatchAsync();

        if (pending.Count == 0)
        {
            return new FieldForwardUploadResultDto
            {
                Message = "Nothing to upload.",
                Remaining = 0
            };
        }

        using var http = await SignInAsync(baseUrl, request, cancellationToken);
        await ApproveComputerAsync(http, cancellationToken);

        var uploaded = 0;
        var failed = 0;
        var failures = new List<FieldForwardItemDto>();

        var clock = Stopwatch.StartNew();
        do
        {
            await SendAsync(pending);
            await _db.SaveChangesAsync(cancellationToken);
            attempted += pending.Count;
            refused.AddRange(pending.Where(x => x.Status == FieldForwardStatuses.Failed).Select(x => x.ClientRecordId));
        }
        while (clock.Elapsed < UploadTime && refused.Count < 500 && (pending = await NextBatchAsync()).Count > 0);

        var remaining = await _db.FieldForwardOutboxes.AsNoTracking()
            .CountAsync(x => x.Status == FieldForwardStatuses.Pending || x.Status == FieldForwardStatuses.Failed, cancellationToken);

        return new FieldForwardUploadResultDto
        {
            Attempted = attempted,
            Uploaded = uploaded,
            Failed = failed,
            Remaining = remaining,
            Message = remaining == 0
                ? $"Uploaded {uploaded} record(s). The laptop is clear."
                : $"Uploaded {uploaded}, failed {failed}. {remaining} still waiting — run upload again.",
            Failures = failures.Take(20).ToList()
        };

        // Records that failed before go last, so they never hold up the others.
        Task<List<FieldForwardOutbox>> NextBatchAsync() => _db.FieldForwardOutboxes
            .Where(x => (x.Status == FieldForwardStatuses.Pending || x.Status == FieldForwardStatuses.Failed) && !refused.Contains(x.ClientRecordId))
            .OrderBy(x => x.AttemptCount).ThenBy(x => x.QueuedAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        async Task SendAsync(List<FieldForwardOutbox> batch)
        {
            // Patients first across the batch, then encounters, so cloud receipts exist before linked visits.
            // A visit may be recorded on a different tablet from the one that registered the patient,
            // and one typed or corrected on this computer may build on what a tablet recorded.
            foreach (var stage in batch.GroupBy(x => x.RecordType switch { "Patient" => 0, "Secondary" => 1, CloudQueue.VisitRecordType => 3, _ => 2 }).OrderBy(g => g.Key))
            {
                foreach (var group in stage.GroupBy(x => x.DeviceId))
                {
                    var chunk = group.ToList();
                    var push = BuildPushRequest(group.Key, chunk);
                    FieldSyncPushResultDto? result;
                    try
                    {
                        using var response = await http.PostAsJsonAsync("api/field-sync/push", push, JsonOptions, cancellationToken);
                        var body = await response.Content.ReadAsStringAsync(cancellationToken);
                        if (!response.IsSuccessStatusCode)
                        {
                            MarkAllFailed(chunk, $"Cloud push failed ({(int)response.StatusCode}): {TrimError(body)}");
                            failed += chunk.Count;
                            failures.AddRange(chunk.Select(ToItemDto));
                            continue;
                        }

                        result = JsonSerializer.Deserialize<FieldSyncPushResultDto>(body, JsonOptions)
                            ?? throw new InvalidOperationException("Cloud returned an empty push result.");
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        MarkAllFailed(chunk, TrimError(ex.Message));
                        failed += chunk.Count;
                        failures.AddRange(chunk.Select(ToItemDto));
                        continue;
                    }

                    ApplyPushResult(chunk, result, ref uploaded, ref failed, failures);
                }
            }

        }
    }

    /// <summary>MedReach only: visits typed into this computer's own pages are not queued when they are saved, but here.</summary>
    private async Task QueueVisitsAsync(CancellationToken cancellationToken)
    {
        if (_tenant.TenantId != Tenant.DefaultTenantId)
        {
            return;
        }

        await QueueLock.WaitAsync(cancellationToken);
        try
        {
            await CloudQueue.AddVisitsAsync(_db, cancellationToken);
        }
        finally
        {
            QueueLock.Release();
        }
    }

    /// <summary>
    /// The person signed in for the upload answers for this computer, so an administrator approves it by uploading.
    /// One that was blocked online stays blocked, and tablets are still approved one by one.
    /// </summary>
    private static async Task ApproveComputerAsync(HttpClient http, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.PostAsJsonAsync("api/field-sync/devices/register",
                new FieldDeviceRegisterRequest { DeviceId = CloudQueue.ComputerDeviceId, DeviceLabel = CloudQueue.ComputerLabel }, JsonOptions, cancellationToken);
            if (response.IsSuccessStatusCode
                && await response.Content.ReadFromJsonAsync<FieldDeviceDto>(JsonOptions, cancellationToken) is { Status: nameof(FieldDeviceStatus.Pending) })
            {
                using var approved = await http.PostAsync($"api/field-sync/devices/{CloudQueue.ComputerDeviceId}/authorize", null, cancellationToken);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Without approval the cloud refuses the records and says why.
        }
    }

    /// <summary>
    /// The address people know ends in "/api/", which is the folder the online API runs in; its own addresses start with "api/" again.
    /// On a server without that folder the same address already is the API. Both are tried.
    /// </summary>
    private async Task<HttpClient> SignInAsync(string baseUrl, FieldForwardUploadRequest request, CancellationToken cancellationToken)
    {
        var root = baseUrl.EndsWith("/api/", StringComparison.OrdinalIgnoreCase) ? baseUrl[..^4] : null;
        var http = Client(baseUrl);
        try
        {
            var answer = await PostLoginAsync(http);
            if (root is not null && answer.Status is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized && string.IsNullOrWhiteSpace(answer.Body))
            {
                http.Dispose();
                http = Client(root);
                answer = await PostLoginAsync(http);
            }

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ReadToken(answer.Status, answer.Body));
            return http;
        }
        catch
        {
            http.Dispose();
            throw;
        }

        HttpClient Client(string address)
        {
            var client = _httpClientFactory.CreateClient("CloudMedReach");
            client.BaseAddress = new Uri(address, UriKind.Absolute);
            client.Timeout = TimeSpan.FromMinutes(2);
            return client;
        }

        async Task<(HttpStatusCode Status, string Body)> PostLoginAsync(HttpClient client)
        {
            using var response = await client.PostAsJsonAsync("api/auth/login", new
            {
                organizationCode = request.OrganizationCode.Trim(),
                userName = request.UserName.Trim(),
                password = request.Password
            }, JsonOptions, cancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
        }
    }

    private static string ReadToken(HttpStatusCode status, string body)
    {
        if ((int)status is < 200 or > 299)
        {
            var detail = string.IsNullOrWhiteSpace(body)
                ? (status == HttpStatusCode.Unauthorized
                    ? "Invalid organization code, username or password on the cloud."
                    : $"HTTP {(int)status}")
                : TrimError(body);
            throw new InvalidOperationException($"Cloud login failed: {detail}");
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("token", out var tokenElement)
            || tokenElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(tokenElement.GetString()))
        {
            throw new InvalidOperationException("Cloud login did not return a token.");
        }

        if (doc.RootElement.TryGetProperty("user", out var user)
            && user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("mustChangePassword", out var mustChange)
            && mustChange.ValueKind == JsonValueKind.True)
        {
            throw new InvalidOperationException(
                "This online account must change its password first. Sign in to the online website, choose a new password, then upload again.");
        }

        return tokenElement.GetString()!;
    }

    private static FieldSyncPushRequest BuildPushRequest(string deviceId, List<FieldForwardOutbox> items)
    {
        var label = items.Select(x => x.DeviceLabel).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x));
        var push = new FieldSyncPushRequest
        {
            DeviceId = deviceId,
            DeviceLabel = label
        };

        foreach (var item in items)
        {
            switch (item.RecordType)
            {
                case "Patient":
                    var patient = JsonSerializer.Deserialize<FieldPendingPatientDto>(item.PayloadJson, JsonOptions)
                        ?? throw new InvalidOperationException("Invalid patient outbox payload.");
                    if (!string.IsNullOrWhiteSpace(item.ClientNumber))
                    {
                        patient.ClientNumber = item.ClientNumber;
                    }
                    push.Patients.Add(patient);
                    break;
                case "Triage":
                    push.Triages.Add(ClearLanPatientId(Deserialize<FieldPendingTriageDto>(item.PayloadJson)));
                    break;
                case "Laboratory":
                    push.Laboratories.Add(ClearLanPatientId(Deserialize<FieldPendingLaboratoryDto>(item.PayloadJson)));
                    break;
                case "Consultation":
                    push.Consultations.Add(ClearLanPatientId(Deserialize<FieldPendingConsultationDto>(item.PayloadJson)));
                    break;
                case "Pharmacy":
                    push.Pharmacies.Add(ClearLanPatientId(Deserialize<FieldPendingPharmacyDto>(item.PayloadJson)));
                    break;
                case "Dental":
                    push.Dentals.Add(ClearLanPatientId(Deserialize<FieldPendingDentalDto>(item.PayloadJson)));
                    break;
                case "Eye":
                    push.Eyes.Add(ClearLanPatientId(Deserialize<FieldPendingEyeDto>(item.PayloadJson)));
                    break;
                case "Service":
                    push.Services.Add(ClearLanPatientId(Deserialize<FieldPendingServiceDto>(item.PayloadJson)));
                    break;
                case "Secondary":
                    var secondary = Deserialize<FieldPendingSecondaryDto>(item.PayloadJson);
                    if (!string.IsNullOrWhiteSpace(item.ClientNumber))
                    {
                        secondary.RegistrationCode = item.ClientNumber;
                    }
                    push.Secondaries.Add(secondary);
                    break;
                case CloudQueue.VisitRecordType:
                    push.Visits.Add(Deserialize<FieldPendingVisitDto>(item.PayloadJson));
                    break;
                default:
                    throw new InvalidOperationException($"Unknown outbox record type '{item.RecordType}'.");
            }
        }

        return push;
    }

    private static T Deserialize<T>(string json)
        => JsonSerializer.Deserialize<T>(json, JsonOptions)
           ?? throw new InvalidOperationException($"Invalid outbox payload for {typeof(T).Name}.");

    /// <summary>
    /// LAN server patient Guids are not valid in the cloud. Clear them so the cloud maps via ClientPatientRecordId.
    /// </summary>
    private static T ClearLanPatientId<T>(T pending) where T : FieldPendingPatientLink
    {
        pending.ServerPatientId = null;
        return pending;
    }

    private static FieldPendingTriageDto ClearLanPatientId(FieldPendingTriageDto pending)
    {
        pending.ServerPatientId = null;
        return pending;
    }

    private void ApplyPushResult(
        List<FieldForwardOutbox> chunk,
        FieldSyncPushResultDto result,
        ref int uploaded,
        ref int failed,
        List<FieldForwardItemDto> failures)
    {
        var byId = result.Patients
            .Concat(result.Triages)
            .Concat(result.Laboratories)
            .Concat(result.Consultations)
            .Concat(result.Pharmacies)
            .Concat(result.Dentals)
            .Concat(result.Eyes)
            .Concat(result.Services)
            .Concat(result.Secondaries)
            .Concat(result.Visits)
            .ToDictionary(x => x.ClientRecordId);

        foreach (var item in chunk)
        {
            item.AttemptCount++;
            if (!byId.TryGetValue(item.ClientRecordId, out var itemResult))
            {
                item.Status = FieldForwardStatuses.Failed;
                item.LastError = "Cloud did not return a result for this record.";
                failed++;
                failures.Add(ToItemDto(item));
                continue;
            }

            if (itemResult.Success)
            {
                item.Status = FieldForwardStatuses.Uploaded;
                item.LastError = null;
                item.UploadedAtUtc = DateTime.UtcNow;
                item.CloudServerId = itemResult.ServerId;
                if (!string.IsNullOrWhiteSpace(itemResult.ClientNumber))
                {
                    item.ClientNumber = itemResult.ClientNumber;
                }
                uploaded++;
            }
            else
            {
                item.Status = FieldForwardStatuses.Failed;
                item.LastError = TrimError(itemResult.Error ?? "Upload failed.");
                failed++;
                failures.Add(ToItemDto(item));
            }
        }
    }

    private static void MarkAllFailed(List<FieldForwardOutbox> chunk, string error)
    {
        foreach (var item in chunk)
        {
            item.AttemptCount++;
            item.Status = FieldForwardStatuses.Failed;
            item.LastError = error;
        }
    }

    private static FieldForwardItemDto ToItemDto(FieldForwardOutbox x) => new()
    {
        ClientRecordId = x.ClientRecordId,
        RecordType = x.RecordType,
        ClientNumber = x.ClientNumber,
        Status = x.Status,
        LastError = x.LastError,
        CapturedAtUtc = x.CapturedAtUtc,
        QueuedAtUtc = x.QueuedAtUtc,
        UploadedAtUtc = x.UploadedAtUtc
    };

    private static string NormalizeBaseUrl(string? url)
    {
        var value = (url ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            value = "https://medreach.ecews.org/api/";
        }

        if (!value.EndsWith('/'))
        {
            value += "/";
        }

        if (!value.EndsWith("/api/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("medreach.ecews.org", StringComparison.OrdinalIgnoreCase)
            && !value.Contains("/api", StringComparison.OrdinalIgnoreCase))
        {
            value = value.TrimEnd('/') + "/api/";
        }

        return value;
    }

    private static string TrimError(string? message)
    {
        var text = (message ?? string.Empty).Trim();
        if (text.Length > 900)
        {
            text = text[..900] + "…";
        }
        return string.IsNullOrWhiteSpace(text) ? "Unknown error." : text;
    }
}

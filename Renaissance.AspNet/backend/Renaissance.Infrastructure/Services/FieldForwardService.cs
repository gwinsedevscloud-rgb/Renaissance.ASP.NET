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

namespace Renaissance.Infrastructure.Services;

public class FieldForwardService : IFieldForwardService
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly IApplicationDbContext _db;
    private readonly DeploymentOptions _deployment;
    private readonly IHttpClientFactory _httpClientFactory;

    public FieldForwardService(
        IApplicationDbContext db,
        IOptions<DeploymentOptions> deployment,
        IHttpClientFactory httpClientFactory)
    {
        _db = db;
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

        var pending = await _db.FieldForwardOutboxes
            .Where(x => x.Status == FieldForwardStatuses.Pending || x.Status == FieldForwardStatuses.Failed)
            .OrderBy(x => x.QueuedAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
        {
            return new FieldForwardUploadResultDto
            {
                Message = "Nothing to upload.",
                Remaining = 0
            };
        }

        using var http = _httpClientFactory.CreateClient("CloudMedReach");
        http.BaseAddress = new Uri(baseUrl, UriKind.Absolute);
        http.Timeout = TimeSpan.FromMinutes(2);

        var token = await LoginAsync(http, request.OrganizationCode.Trim(), request.UserName.Trim(), request.Password, cancellationToken);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var uploaded = 0;
        var failed = 0;
        var failures = new List<FieldForwardItemDto>();

        // Patients first across the batch, then encounters, so cloud receipts exist before linked visits.
        foreach (var group in pending.GroupBy(x => x.DeviceId))
        {
            var deviceItems = group.ToList();
            var patients = deviceItems.Where(x => x.RecordType == "Patient").ToList();
            var secondaries = deviceItems.Where(x => x.RecordType == "Secondary").ToList();
            var encounters = deviceItems.Where(x => x.RecordType is not ("Patient" or "Secondary")).ToList();

            foreach (var chunk in new[] { patients, secondaries, encounters }.Where(c => c.Count > 0))
            {
                var push = BuildPushRequest(group.Key, chunk);
                FieldSyncPushResultDto? result;
                try
                {
                    using var response = await http.PostAsJsonAsync("field-sync/push", push, JsonOptions, cancellationToken);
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

        await _db.SaveChangesAsync(cancellationToken);

        var remaining = await _db.FieldForwardOutboxes.AsNoTracking()
            .CountAsync(x => x.Status == FieldForwardStatuses.Pending || x.Status == FieldForwardStatuses.Failed, cancellationToken);

        return new FieldForwardUploadResultDto
        {
            Attempted = pending.Count,
            Uploaded = uploaded,
            Failed = failed,
            Remaining = remaining,
            Message = remaining == 0
                ? $"Uploaded {uploaded} record(s). The laptop is clear."
                : $"Uploaded {uploaded}, failed {failed}. {remaining} still waiting — run upload again.",
            Failures = failures.Take(20).ToList()
        };
    }

    private static async Task<string> LoginAsync(
        HttpClient http,
        string organizationCode,
        string userName,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await http.PostAsJsonAsync("auth/login", new
        {
            organizationCode,
            userName,
            password
        }, JsonOptions, cancellationToken);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var detail = string.IsNullOrWhiteSpace(body)
                ? ((int)response.StatusCode == 401
                    ? "Invalid organization code, username or password on the cloud."
                    : $"HTTP {(int)response.StatusCode}")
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

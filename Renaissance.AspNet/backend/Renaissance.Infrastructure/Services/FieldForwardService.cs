using System.Diagnostics;
using System.Net;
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

    /// <summary>The Upload button and the automatic sending take turns, so nothing is sent twice.</summary>
    private static readonly SemaphoreSlim SendLock = new(1, 1);

    /// <summary>The computer asks about every minute, so after this long without an answer it is offline.</summary>
    public static readonly TimeSpan OnlineFor = TimeSpan.FromMinutes(3);

    private readonly IApplicationDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly DeploymentOptions _deployment;
    private readonly CloudClient _cloud;

    public FieldForwardService(
        IApplicationDbContext db,
        ITenantContext tenant,
        IOptions<DeploymentOptions> deployment,
        CloudClient cloud)
    {
        _db = db;
        _tenant = tenant;
        _deployment = deployment.Value;
        _cloud = cloud;
    }

    public async Task<FieldForwardStatusDto> GetStatusAsync(CancellationToken cancellationToken = default)
    {
        if (!_deployment.EnableCloudUpload)
        {
            return new FieldForwardStatusDto
            {
                Enabled = false,
                DefaultCloudApiBaseUrl = CloudClient.NormalizeBaseUrl(_deployment.CloudApiBaseUrl)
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

        var connection = await _db.CloudConnections.AsNoTracking().FirstOrDefaultAsync(cancellationToken);

        return new FieldForwardStatusDto
        {
            Enabled = true,
            Connection = connection is null ? null : new CloudConnectionDto
            {
                Label = connection.Label,
                ConnectedBy = connection.ConnectedBy,
                ConnectedAtUtc = connection.ConnectedAtUtc,
                Online = connection.LastOnlineUtc > DateTime.UtcNow - OnlineFor,
                LastSentUtc = connection.LastSentUtc,
                LastDownloadUtc = connection.LastDownloadUtc,
                Refused = connection.Refused
            },
            DefaultCloudApiBaseUrl = CloudClient.NormalizeBaseUrl(_deployment.CloudApiBaseUrl),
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

        var baseUrl = CloudClient.NormalizeBaseUrl(
            string.IsNullOrWhiteSpace(request.CloudApiBaseUrl)
                ? _deployment.CloudApiBaseUrl
                : request.CloudApiBaseUrl);

        var batchSize = request.BatchSize is >= 1 and <= 100 ? request.BatchSize : 40;

        await QueueVisitsAsync(cancellationToken);
        await SendLock.WaitAsync(cancellationToken);
        try
        {
            if (!await _db.FieldForwardOutboxes.AsNoTracking().AnyAsync(x => x.Status != FieldForwardStatuses.Uploaded, cancellationToken))
            {
                return new FieldForwardUploadResultDto
                {
                    Message = "Nothing to upload.",
                    Remaining = 0
                };
            }

            using var http = await _cloud.SignInAsync(baseUrl, request.OrganizationCode, request.UserName, request.Password, cancellationToken);
            await ApproveComputerAsync(http, cancellationToken);
            return await SendAllAsync(http, "api/field-sync/push", batchSize, retryRefused: true, automatic: false, cancellationToken);
        }
        finally
        {
            SendLock.Release();
        }
    }

    public async Task SendWaitingAsync(bool retryRefused, CancellationToken cancellationToken = default)
    {
        if (!_deployment.EnableCloudUpload
            || await _db.CloudConnections.FirstOrDefaultAsync(cancellationToken) is not { } connection)
        {
            return;
        }

        await QueueVisitsAsync(cancellationToken);
        if (!await SendLock.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            using var http = _cloud.WithKey(connection);
            if (http is null)
            {
                connection.Refused = "This computer's key can no longer be read. Connect it again.";
                await _db.SaveChangesAsync(cancellationToken);
                return;
            }

            // Asked even when nothing waits, so the page can say whether this computer is online and still accepted.
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(20));
                using var hello = await http.GetAsync("api/outreach-computers/check", limit.Token);
                if (hello.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    var reason = await hello.Content.ReadAsStringAsync(limit.Token);
                    // Hotel and airport Wi-Fi answer in the place of the online server, with a page of their own.
                    if (hello.Headers.Contains(CloudClient.ComputerHeader))
                    {
                        connection.Refused = CloudClient.TrimError(reason)[..Math.Min(CloudClient.TrimError(reason).Length, 500)];
                        await _db.SaveChangesAsync(cancellationToken);
                    }

                    return;
                }

                if (!hello.IsSuccessStatusCode || !hello.Headers.Contains(CloudClient.ComputerHeader))
                {
                    return;
                }
            }

            connection.Refused = null;
            connection.LastOnlineUtc = DateTime.UtcNow;
            await _db.SaveChangesAsync(cancellationToken);

            var result = await SendAllAsync(http, "api/outreach-computers/push", 40, retryRefused, automatic: true, cancellationToken);
            if (result.Uploaded > 0)
            {
                connection.LastSentUtc = connection.LastOnlineUtc = DateTime.UtcNow;
                await _db.SaveChangesAsync(cancellationToken);
            }
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException)
        {
            // No internet just now. Everything still waits and is sent at a later try.
        }
        finally
        {
            SendLock.Release();
        }
    }

    /// <summary>
    /// Sends batch after batch until nothing waits or the time is up. When <paramref name="automatic"/>, a lost
    /// connection ends it with an exception and leaves the records waiting instead of marking them as failed.
    /// </summary>
    private async Task<FieldForwardUploadResultDto> SendAllAsync(
        HttpClient http, string pushAddress, int batchSize, bool retryRefused, bool automatic, CancellationToken cancellationToken)
    {
        var attempted = 0;
        var refused = new List<Guid>();
        var uploaded = 0;
        var failed = 0;
        var failures = new List<FieldForwardItemDto>();

        var clock = Stopwatch.StartNew();
        List<FieldForwardOutbox> pending;
        while (clock.Elapsed < UploadTime && refused.Count < 500 && (pending = await NextBatchAsync()).Count > 0)
        {
            await SendAsync(pending);
            attempted += pending.Count;
            refused.AddRange(pending.Where(x => x.Status == FieldForwardStatuses.Failed).Select(x => x.ClientRecordId));
        }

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
            .Where(x => (x.Status == FieldForwardStatuses.Pending || (retryRefused && x.Status == FieldForwardStatuses.Failed)) && !refused.Contains(x.ClientRecordId))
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
                    var before = chunk.ToDictionary(x => x.ClientRecordId, x => (x.QueuedAtUtc, x.Status));
                    FieldSyncPushResultDto? result;
                    try
                    {
                        var push = BuildPushRequest(group.Key, chunk);
                        using var response = await http.PostAsJsonAsync(pushAddress, push, JsonOptions, cancellationToken);
                        var body = await response.Content.ReadAsStringAsync(cancellationToken);
                        if (automatic && response.StatusCode is not (HttpStatusCode.OK or HttpStatusCode.BadRequest))
                        {
                            // The online server is restarting or busy, or has just stopped accepting this computer.
                            throw new HttpRequestException($"HTTP {(int)response.StatusCode}");
                        }

                        if (!response.IsSuccessStatusCode)
                        {
                            MarkAllFailed(chunk, $"Cloud push failed ({(int)response.StatusCode}): {CloudClient.TrimError(body)}");
                            failed += chunk.Count;
                            failures.AddRange(chunk.Select(ToItemDto));
                            await SaveAsync(chunk, before);
                            continue;
                        }

                        try
                        {
                            result = JsonSerializer.Deserialize<FieldSyncPushResultDto>(body, JsonOptions)
                                ?? throw new InvalidOperationException("Cloud returned an empty push result.");
                        }
                        catch (JsonException) when (automatic)
                        {
                            throw new HttpRequestException("Something else than the online website answered.");
                        }
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException && !(automatic && ex is HttpRequestException))
                    {
                        MarkAllFailed(chunk, CloudClient.TrimError(ex.Message));
                        failed += chunk.Count;
                        failures.AddRange(chunk.Select(ToItemDto));
                        await SaveAsync(chunk, before);
                        continue;
                    }

                    ApplyPushResult(chunk, result, ref uploaded, ref failed, failures);
                    await SaveAsync(chunk, before);
                }
            }
        }

        // A record corrected while its older version was on the way is waiting again, and must stay so.
        async Task SaveAsync(List<FieldForwardOutbox> chunk, Dictionary<Guid, (DateTime QueuedAtUtc, string Status)> before)
        {
            await QueueLock.WaitAsync(cancellationToken);
            try
            {
                var ids = chunk.Select(x => x.ClientRecordId).ToList();
                var now = await _db.FieldForwardOutboxes.AsNoTracking()
                    .Where(x => ids.Contains(x.ClientRecordId))
                    .Select(x => new { x.ClientRecordId, x.QueuedAtUtc })
                    .ToDictionaryAsync(x => x.ClientRecordId, x => x.QueuedAtUtc, cancellationToken);
                foreach (var item in chunk.Where(x => now.GetValueOrDefault(x.ClientRecordId) != before[x.ClientRecordId].QueuedAtUtc))
                {
                    item.Status = before[item.ClientRecordId].Status;
                    refused.Add(item.ClientRecordId);
                }

                await _db.SaveChangesAsync(cancellationToken);
            }
            finally
            {
                QueueLock.Release();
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
                item.LastError = CloudClient.TrimError(itemResult.Error ?? "Upload failed.");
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
}

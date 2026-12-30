using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Infrastructure.Services;

public class CloudConnectionService(RenaissanceDbContext db, IOptions<DeploymentOptions> deployment, CloudClient cloud, IPasswordHasher passwords)
    : ICloudConnectionService
{
    private static readonly Guid MedReach = Tenant.DefaultTenantId;
    private static readonly SemaphoreSlim OneAtATime = new(1, 1);

    public async Task<bool> IsNewAsync(CancellationToken cancellationToken = default)
        => deployment.Value.EnableCloudUpload
            && !await db.CloudConnections.IgnoreQueryFilters().AnyAsync(x => x.TenantId == MedReach && x.LastDownloadUtc != null, cancellationToken)
            && !await db.Users.AnyAsync(x => x.TenantId == MedReach && !x.Archived && (x.CreatedBy == null || x.CreatedBy != "seed"), cancellationToken);

    public async Task<CloudStateDto> GetStateAsync(CancellationToken cancellationToken = default)
    {
        var connection = await db.CloudConnections.IgnoreQueryFilters().AsNoTracking().FirstOrDefaultAsync(x => x.TenantId == MedReach, cancellationToken);
        var rows = db.FieldForwardOutboxes.IgnoreQueryFilters().AsNoTracking();
        return new CloudStateDto
        {
            Connected = connection is not null,
            Online = connection?.LastOnlineUtc > DateTime.UtcNow - FieldForwardService.OnlineFor,
            Refused = connection?.Refused is not null,
            Waiting = await rows.CountAsync(x => x.Status == FieldForwardStatuses.Pending, cancellationToken),
            Problems = await rows.CountAsync(x => x.Status == FieldForwardStatuses.Failed, cancellationToken),
            LastSentUtc = connection?.LastSentUtc
        };
    }

    private Task<CloudConnection?> ConnectionAsync(CancellationToken cancellationToken)
        => db.CloudConnections.IgnoreQueryFilters().FirstOrDefaultAsync(x => x.TenantId == MedReach, cancellationToken);

    public async Task ConnectAsync(ConnectComputerRequest request, CancellationToken cancellationToken = default)
    {
        if (!deployment.Value.EnableCloudUpload)
        {
            throw new InvalidOperationException("Only an outreach computer can be connected to the online website.");
        }

        if (string.IsNullOrWhiteSpace(request.OrganizationCode) || string.IsNullOrWhiteSpace(request.UserName) || string.IsNullOrWhiteSpace(request.Password))
        {
            throw new InvalidOperationException("Organization code, username and password are required.");
        }

        var address = CloudClient.NormalizeBaseUrl(deployment.Value.CloudApiBaseUrl);
        var uri = new Uri(address, UriKind.Absolute);
        if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback)
        {
            throw new InvalidOperationException("The online address must start with https.");
        }

        var connection = await ConnectionAsync(cancellationToken);
        var computerId = connection?.ComputerId ?? "computer-" + Convert.ToHexString(RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        var label = $"Outreach computer {Environment.MachineName}";

        await OnlineAsync(async () =>
        {
            using var http = await cloud.SignInAsync(address, request.OrganizationCode, request.UserName, request.Password, cancellationToken);
            using var response = await http.PostAsJsonAsync("api/outreach-computers/connect",
                new IssueComputerKeyRequest { ComputerId = computerId, Label = label }, CloudClient.Json, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Forbidden)
            {
                throw new InvalidOperationException("Use an administrator's account to connect this computer.");
            }

            var answer = await ReadAsync<IssueComputerKeyResponse>(response, cancellationToken);
            if (connection is null)
            {
                connection = new CloudConnection { TenantId = MedReach, ComputerId = computerId };
                db.CloudConnections.Add(connection);
            }

            connection.Label = label;
            connection.CloudAddress = http.BaseAddress!.ToString();
            connection.ProtectedKey = cloud.Protect(answer.Key);
            connection.ConnectedBy = request.UserName.Trim();
            connection.ConnectedAtUtc = DateTime.UtcNow;
            connection.LastOnlineUtc = connection.ConnectedAtUtc;
            connection.Refused = null;
            await db.SaveChangesAsync(cancellationToken);
            return true;
        }, cancellationToken);
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        if (await ConnectionAsync(cancellationToken) is { } connection)
        {
            db.CloudConnections.Remove(connection);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    public Task<List<CloudOutreachDto>> GetOutreachesAsync(CancellationToken cancellationToken = default)
        => OnlineAsync(async () =>
        {
            using var http = await OpenAsync(cancellationToken);
            return await GetAsync<List<CloudOutreachDto>>(http, "api/outreach-computers/outreaches", cancellationToken);
        }, cancellationToken);

    public async Task<DownloadOutreachResultDto> DownloadAsync(string? outreachCode, CancellationToken cancellationToken = default)
    {
        await OneAtATime.WaitAsync(cancellationToken);
        try
        {
            // Everything is fetched before anything is changed, so a lost connection leaves the computer as it was.
            var parts = await OnlineAsync(async () =>
            {
                using var http = await OpenAsync(cancellationToken);
                var fetched = new Dictionary<string, List<Dictionary<string, JsonElement>>>();
                foreach (var part in OutreachSetup.Parts)
                {
                    var rows = fetched[part] = [];
                    SetupPageDto page;
                    do
                    {
                        page = await GetAsync<SetupPageDto>(http,
                            $"api/outreach-computers/setup/{part}?skip={rows.Count}&outreach={Uri.EscapeDataString(outreachCode?.Trim() ?? string.Empty)}", cancellationToken);
                        rows.AddRange(page.Rows);
                    }
                    while (page.More && page.Rows.Count > 0);
                }

                return fetched;
            }, cancellationToken);

            db.ChangeTracker.Clear();
            db.TenantIsolationDisabled = true;
            try
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                var result = await ApplyAsync(parts, cancellationToken);
                (await ConnectionAsync(cancellationToken))!.LastDownloadUtc = DateTime.UtcNow;
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result;
            }
            finally
            {
                db.TenantIsolationDisabled = false;
                db.ChangeTracker.Clear();
            }
        }
        finally
        {
            OneAtATime.Release();
        }
    }

    private async Task<DownloadOutreachResultDto> ApplyAsync(Dictionary<string, List<Dictionary<string, JsonElement>>> parts, CancellationToken ct)
    {
        List<T> Read<T>(string part) where T : class, new() => parts[part].Select(row => OutreachSetup.FromRow<T>(db, row)).ToList();

        var organization = Read<Tenant>(OutreachSetup.Organization);
        var users = Read<AppUser>(OutreachSetup.Users);
        var programmes = Read<CareProgram>(OutreachSetup.Programmes);
        var patients = Read<Patient>(OutreachSetup.Patients);
        if (organization.Any(x => x.Id != MedReach) || users.Any(x => x.TenantId != MedReach)
            || programmes.Any(x => x.TenantId != MedReach) || patients.Any(x => x.TenantId != MedReach))
        {
            throw new InvalidOperationException("The online server sent records of another organization. Nothing was changed.");
        }

        await MergeAsync(organization, await db.Tenants.Where(x => x.Id == MedReach).ToListAsync(ct), x => x.Id);
        await MergeAsync(Read<TenantLogo>(OutreachSetup.Logo), await db.TenantLogos.Where(x => x.TenantId == MedReach).ToListAsync(ct), x => x.TenantId);

        var roles = Read<AppRole>(OutreachSetup.Roles);
        var localRoles = await db.Roles.Where(x => x.TenantId == null || x.TenantId == MedReach).ToListAsync(ct);
        foreach (var clash in localRoles.Where(l => !l.Archived && roles.Any(r => r.Id != l.Id && r.TenantId == l.TenantId && Same(r.Name, l.Name))))
        {
            clash.Name = Renamed(clash.Name, clash.Id);
        }

        await db.SaveChangesAsync(ct);
        await MergeAsync(roles, localRoles, x => x.Id);
        var roleIds = roles.Select(x => x.Id).ToList();
        await ReplaceAsync(Read<RoleModuleAccess>(OutreachSetup.RoleModules),
            await db.RoleModuleAccess.Where(x => roleIds.Contains(x.RoleId)).ToListAsync(ct), x => (x.RoleId, x.Module));

        await MergeUsersAsync(users);
        var userIds = users.Select(x => x.Id).ToHashSet();
        await ReplaceAsync(Read<UserModuleAccess>(OutreachSetup.UserModules),
            (await db.UserModuleAccess.ToListAsync(ct)).Where(x => userIds.Contains(x.UserId)).ToList(), x => (x.UserId, x.Module));

        var settings = Read<HospitalSettings>(OutreachSetup.Settings);
        var localSettings = await db.HospitalSettings.Where(x => x.TenantId == MedReach).ToListAsync(ct);
        // The row number is the computer's own, and so are the addresses people use on its Wi-Fi.
        foreach (var incoming in settings)
        {
            incoming.Id = localSettings.FirstOrDefault()?.Id ?? 0;
            incoming.WebAccessUrl = localSettings.FirstOrDefault()?.WebAccessUrl ?? string.Empty;
            incoming.ApiAccessUrl = localSettings.FirstOrDefault()?.ApiAccessUrl ?? string.Empty;
        }

        await MergeAsync(settings, localSettings, x => x.TenantId);
        await ReplaceAsync(Read<HospitalModuleConfig>(OutreachSetup.Modules),
            await db.HospitalModuleConfigs.Where(x => x.TenantId == MedReach || x.TenantId == Guid.Empty).ToListAsync(ct), x => (x.TenantId, x.Module));
        await ReplaceAsync(Read<ModuleReferralLink>(OutreachSetup.Links),
            await db.ModuleReferralLinks.Where(x => x.TenantId == MedReach || x.TenantId == Guid.Empty).ToListAsync(ct), x => (x.TenantId, x.SourceModule, x.TargetModule));

        var ids = programmes.Select(x => x.Id).ToList();
        // The counter must never move backwards, or this computer would give out numbers it already used.
        await MergeAsync(programmes, await db.CarePrograms.Where(x => ids.Contains(x.Id)).ToListAsync(ct), x => x.Id,
            (local, incoming) => incoming.NextSerialNumber = Math.Max(local.NextSerialNumber, incoming.NextSerialNumber));
        await ReplaceAsync(Read<CareProgramStaff>(OutreachSetup.Staff).Where(x => userIds.Contains(x.UserId)).ToList(),
            await db.CareProgramStaff.Where(x => ids.Contains(x.CareProgramId)).ToListAsync(ct), x => (x.CareProgramId, x.UserId));
        await MergeAsync(Read<ProgramDrug>(OutreachSetup.Drugs), await db.ProgramDrugs.Where(x => ids.Contains(x.CareProgramId)).ToListAsync(ct), x => x.Id);

        // Once items were given out from this computer, its own count is the right one.
        var used = (await db.OutreachStockMovements.Where(x => ids.Contains(x.StockItem!.CareProgramId) && x.SourceRecordId != null)
            .Select(x => x.StockItemId).Distinct().ToListAsync(ct)).ToHashSet();
        var stock = Read<OutreachStockItem>(OutreachSetup.Stock);
        await MergeAsync(stock, await db.OutreachStockItems.Where(x => ids.Contains(x.CareProgramId)).ToListAsync(ct), x => x.Id,
            (local, incoming) => incoming.QuantityOnHand = used.Contains(local.Id) ? local.QuantityOnHand : incoming.QuantityOnHand);
        await ReplaceAsync(Read<OutreachStockDay>(OutreachSetup.StockDays),
            await db.OutreachStockDays.Where(x => ids.Contains(x.StockItem!.CareProgramId)).ToListAsync(ct), x => (x.StockItemId, x.Date));

        // Patients already here are left alone: they were registered or corrected on this computer.
        // The online server gives them another id, so they are recognised by their number.
        var known = (await db.Patients.Where(x => x.TenantId == MedReach).Select(x => new { x.Id, x.ClientNumber }).ToListAsync(ct));
        var byNumber = known.ToDictionary(x => x.ClientNumber, x => x.Id, StringComparer.OrdinalIgnoreCase);
        var here = known.Select(x => x.Id).ToHashSet();
        var localIds = new Dictionary<Guid, Guid>();
        var added = new List<Patient>();
        foreach (var patient in patients)
        {
            if (byNumber.TryGetValue(patient.ClientNumber, out var localId))
            {
                localIds[patient.Id] = localId;
            }
            else
            {
                localIds[patient.Id] = patient.Id;
                if (here.Add(patient.Id))
                {
                    added.Add(patient);
                }
            }
        }

        await MergeAsync(added, [], x => x.Id);

        // Cards already used on this computer stay used.
        var cards = Read<ProgramPatientId>(OutreachSetup.Cards);
        foreach (var card in cards.Where(x => x.PatientId is not null))
        {
            card.PatientId = localIds.TryGetValue(card.PatientId!.Value, out var localId) ? localId : null;
        }

        await MergeAsync(cards, await db.ProgramPatientIds.Where(x => ids.Contains(x.CareProgramId)).ToListAsync(ct), x => x.Id, (local, incoming) =>
        {
            if (local.PatientId is not null)
            {
                (incoming.Status, incoming.PatientId, incoming.RegisteredAtUtc) = (local.Status, local.PatientId, local.RegisteredAtUtc);
            }
        });

        // Tablets approved online need no second approval here, and one blocked online is blocked here too.
        var tablets = await db.FieldDevices.Where(x => x.TenantId == MedReach).ToDictionaryAsync(x => x.DeviceId, ct);
        foreach (var tablet in Read<FieldDevice>(OutreachSetup.Tablets).Where(x => x.TenantId == MedReach))
        {
            tablet.ComputerKeyHash = null;
            if (!tablets.TryGetValue(tablet.DeviceId, out var local))
            {
                db.FieldDevices.Add(tablet);
            }
            else if (tablet.Status == FieldDeviceStatus.Blocked || local.Status == FieldDeviceStatus.Pending)
            {
                (local.Status, local.AuthorizedAtUtc, local.AuthorizedBy, local.BlockedAtUtc, local.BlockedBy)
                    = (tablet.Status, tablet.AuthorizedAtUtc, tablet.AuthorizedBy, tablet.BlockedAtUtc, tablet.BlockedBy);
            }
        }

        await db.SaveChangesAsync(ct);

        return new DownloadOutreachResultDto
        {
            Outreaches = programmes.Where(x => x.Status == CareProgramStatus.Active).Select(x => $"{x.Name} ({x.OutreachCode})").Order().ToList(),
            Staff = users.Count(x => x is { Archived: false, IsActive: true } && x.PasswordHash.Contains('.')),
            StockItems = stock.Count(x => !x.Archived),
            Patients = added.Count
        };

        async Task MergeUsersAsync(List<AppUser> incoming)
        {
            var local = await db.Users.Where(x => x.TenantId == MedReach).ToListAsync(ct);
            var coming = incoming.Select(x => x.Id).ToHashSet();
            foreach (var user in local.Where(x => !coming.Contains(x.Id)))
            {
                // A new computer starts with example accounts whose passwords are widely known. The real ones replace them.
                if (user.CreatedBy == "seed")
                {
                    user.IsActive = false;
                    user.Archived = true;
                }

                if (incoming.Any(x => Same(x.UserName, user.UserName)))
                {
                    user.UserName = Renamed(user.UserName, user.Id);
                    user.IsActive = false;
                    user.Archived = true;
                }
            }

            foreach (var platform in await db.Users.Where(x => x.TenantId == null && x.IsActive && x.CreatedBy == "seed").ToListAsync(ct))
            {
                platform.IsActive = !passwords.Verify("Platform@123", platform.PasswordHash);
            }

            await db.SaveChangesAsync(ct);
            await MergeAsync(incoming, local, x => x.Id);
        }

        async Task MergeAsync<T, TKey>(List<T> incoming, List<T> local, Func<T, TKey> key, Action<T, T>? keep = null) where T : class where TKey : notnull
        {
            var existing = local.ToDictionary(key);
            foreach (var record in incoming)
            {
                if (existing.TryGetValue(key(record), out var mine))
                {
                    keep?.Invoke(mine, record);
                    db.Entry(mine).CurrentValues.SetValues(record);
                }
                else
                {
                    db.Set<T>().Add(record);
                }
            }

            await db.SaveChangesAsync(ct);
        }

        async Task ReplaceAsync<T, TKey>(List<T> incoming, List<T> local, Func<T, TKey> key) where T : class where TKey : notnull
        {
            var keys = incoming.Select(key).ToHashSet();
            db.Set<T>().RemoveRange(local.Where(x => !keys.Contains(key(x))));
            await MergeAsync(incoming, local.Where(x => keys.Contains(key(x))).ToList(), key);
        }

        static bool Same(string a, string b) => a.Equals(b, StringComparison.OrdinalIgnoreCase);

        static string Renamed(string name, Guid id) => $"{(name.Length > 40 ? name[..40] : name)}~{id.ToString("N")[..8]}";
    }

    private async Task<HttpClient> OpenAsync(CancellationToken cancellationToken)
    {
        var connection = await ConnectionAsync(cancellationToken)
            ?? throw new InvalidOperationException("Connect this computer to the online website first.");
        return cloud.WithKey(connection)
            ?? throw new InvalidOperationException("This computer's key can no longer be read. Connect it again.");
    }

    private static async Task<T> GetAsync<T>(HttpClient http, string address, CancellationToken cancellationToken)
    {
        using var response = await http.GetAsync(address, cancellationToken);
        return await ReadAsync<T>(response, cancellationToken);
    }

    private static async Task<T> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new InvalidOperationException(response.StatusCode is HttpStatusCode.NotFound || string.IsNullOrWhiteSpace(body)
                ? $"The online website could not do this (HTTP {(int)response.StatusCode}). It may need an update first."
                : CloudClient.TrimError(body));
        }

        return JsonSerializer.Deserialize<T>(body, CloudClient.Json) ?? throw new JsonException();
    }

    /// <summary>Says "no internet" in plain words, whichever way the connection failed.</summary>
    private static async Task<T> OnlineAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken)
    {
        try
        {
            return await work();
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            throw new InvalidOperationException("The online website could not be reached. Check the internet connection and try again.");
        }
    }
}

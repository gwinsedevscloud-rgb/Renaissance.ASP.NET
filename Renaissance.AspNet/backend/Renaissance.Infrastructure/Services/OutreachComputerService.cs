using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Infrastructure.Services;

public class OutreachComputerService(RenaissanceDbContext db, ITenantContext tenant) : IOutreachComputerService
{
    public async Task<string> IssueKeyAsync(IssueComputerKeyRequest request, Guid userId, string userName, CancellationToken cancellationToken = default)
    {
        if (tenant.TenantId != Tenant.DefaultTenantId)
        {
            throw new InvalidOperationException("Outreach computers can only be connected for MedReach.");
        }

        var id = request.ComputerId?.Trim() ?? string.Empty;
        if (!id.StartsWith("computer-", StringComparison.Ordinal) || id.Length is < 20 or > 80)
        {
            throw new InvalidOperationException("This computer did not say which one it is.");
        }

        var now = DateTime.UtcNow;
        var device = await db.FieldDevices.FirstOrDefaultAsync(x => x.DeviceId == id, cancellationToken);
        if (device?.Status == FieldDeviceStatus.Blocked)
        {
            throw new InvalidOperationException("This computer was blocked. Authorize it again on the website, under Field devices.");
        }

        if (device is null)
        {
            device = new FieldDevice { TenantId = Tenant.DefaultTenantId, DeviceId = id, FirstSeenUtc = now };
            db.FieldDevices.Add(device);
        }

        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var label = string.IsNullOrWhiteSpace(request.Label) ? CloudQueue.ComputerLabel : request.Label.Trim();
        device.DeviceLabel = label.Length > 120 ? label[..120] : label;
        device.ComputerKeyHash = Hash(key);
        device.ConnectedByUserId = userId;
        device.Status = FieldDeviceStatus.Authorized;
        device.AuthorizedAtUtc = now;
        device.AuthorizedBy = userName;
        device.LastActor = userName;
        device.LastSeenUtc = now;
        await db.SaveChangesAsync(cancellationToken);
        return key;
    }

    public async Task<FieldDevice?> FindAsync(string? computerId, string? key, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(computerId) || string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        // Nobody is signed in yet, so the organization is named here instead of by the usual filter.
        var device = await db.FieldDevices.IgnoreQueryFilters().AsNoTracking()
            .FirstOrDefaultAsync(x => x.TenantId == Tenant.DefaultTenantId && x.DeviceId == computerId, cancellationToken);
        return device?.ComputerKeyHash is { } hash
            && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(hash), Encoding.ASCII.GetBytes(Hash(key)))
            ? device
            : null;
    }

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    public async Task TrustTabletAsync(string deviceId, string? label, FieldDevice computer, CancellationToken cancellationToken = default)
    {
        var id = deviceId.Trim();
        if (id.Length is 0 or > 80)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var device = await db.FieldDevices.FirstOrDefaultAsync(x => x.DeviceId == id, cancellationToken);
        if (device is null)
        {
            device = new FieldDevice { TenantId = Tenant.DefaultTenantId, DeviceId = id, DeviceLabel = label, FirstSeenUtc = now, LastSeenUtc = now };
            db.FieldDevices.Add(device);
        }

        if (device.Status == FieldDeviceStatus.Pending)
        {
            device.Status = FieldDeviceStatus.Authorized;
            device.AuthorizedAtUtc = now;
            device.AuthorizedBy = computer.DeviceLabel;
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private IQueryable<CareProgram> Offline(string? outreachCode)
    {
        var code = outreachCode?.Trim().ToUpperInvariant() ?? string.Empty;
        var recent = DateTime.UtcNow.AddDays(-60);
        return db.CarePrograms.AsNoTracking()
            .Where(p => !p.Archived && p.WorksOffline && (code == string.Empty || p.OutreachCode == code)
                // One that ended lately is still sent, so the computer learns that it ended.
                && (p.Status == CareProgramStatus.Active || (p.Status == CareProgramStatus.Ended && p.EndDate >= recent)));
    }

    public Task<List<CloudOutreachDto>> GetOutreachesAsync(CancellationToken cancellationToken = default)
        => Offline(null)
            .Where(p => p.Status == CareProgramStatus.Active)
            .OrderBy(p => p.OutreachCode)
            .Select(p => new CloudOutreachDto { Code = p.OutreachCode, Name = p.Name, StartDate = p.StartDate, EndDate = p.EndDate })
            .ToListAsync(cancellationToken);

    public async Task<SetupPageDto> ReadSetupAsync(string part, string? outreachCode, int skip, CancellationToken cancellationToken = default)
    {
        var id = tenant.RequireTenantId();
        var programmes = Offline(outreachCode);
        var ids = programmes.Select(p => p.Id);
        var running = programmes.Where(p => p.Status == CareProgramStatus.Active).Select(p => p.Id);

        switch (part)
        {
            case OutreachSetup.Organization:
                return await PageAsync(db.Tenants.Where(x => x.Id == id));
            case OutreachSetup.Logo:
                return await PageAsync(db.TenantLogos.Where(x => x.TenantId == id));
            case OutreachSetup.Roles:
                return await PageAsync(db.Roles.Where(x => x.TenantId == null || x.TenantId == id).OrderBy(x => x.Id));
            case OutreachSetup.RoleModules:
                return await PageAsync(db.RoleModuleAccess.Where(x => x.Role!.TenantId == null || x.Role.TenantId == id).OrderBy(x => x.RoleId).ThenBy(x => x.Module));
            case OutreachSetup.Users:
                return await UsersAsync();
            case OutreachSetup.UserModules:
                return await PageAsync(db.UserModuleAccess.Where(x => db.Users.Any(u => u.Id == x.UserId && u.TenantId == id)).OrderBy(x => x.UserId).ThenBy(x => x.Module));
            case OutreachSetup.Settings:
                return await PageAsync(db.HospitalSettings.Where(x => x.TenantId == id));
            case OutreachSetup.Modules:
                return await PageAsync(db.HospitalModuleConfigs.Where(x => x.TenantId == id || x.TenantId == Guid.Empty).OrderBy(x => x.TenantId).ThenBy(x => x.Module));
            case OutreachSetup.Links:
                return await PageAsync(db.ModuleReferralLinks.Where(x => x.TenantId == id || x.TenantId == Guid.Empty)
                    .OrderBy(x => x.TenantId).ThenBy(x => x.SourceModule).ThenBy(x => x.TargetModule));
            case OutreachSetup.Programmes:
                return await PageAsync(programmes.OrderBy(x => x.Id));
            case OutreachSetup.Staff:
                return await PageAsync(db.CareProgramStaff.Where(x => ids.Contains(x.CareProgramId)).OrderBy(x => x.CareProgramId).ThenBy(x => x.UserId));
            case OutreachSetup.Drugs:
                return await PageAsync(db.ProgramDrugs.Where(x => ids.Contains(x.CareProgramId)).OrderBy(x => x.Id));
            case OutreachSetup.Stock:
                return await PageAsync(db.OutreachStockItems.Where(x => ids.Contains(x.CareProgramId)).OrderBy(x => x.Id));
            case OutreachSetup.StockDays:
                return await PageAsync(db.OutreachStockDays.Where(x => ids.Contains(x.StockItem!.CareProgramId)).OrderBy(x => x.StockItemId).ThenBy(x => x.Date));
            case OutreachSetup.Patients:
                return await PageAsync(db.Patients.Where(x => x.CareProgramId != null && running.Contains(x.CareProgramId.Value)).OrderBy(x => x.Id));
            case OutreachSetup.Cards:
                return await PageAsync(db.ProgramPatientIds.Where(x => running.Contains(x.CareProgramId)).OrderBy(x => x.Id));
            case OutreachSetup.Tablets:
                return await PageAsync(db.FieldDevices.Where(x => x.ComputerKeyHash == null && x.Status != FieldDeviceStatus.Pending).OrderBy(x => x.DeviceId));
            default:
                throw new InvalidOperationException("This part of the setup is not known here.");
        }

        async Task<SetupPageDto> PageAsync<T>(IQueryable<T> records) where T : class
        {
            var page = await records.AsNoTracking().Skip(skip).Take(OutreachSetup.PageSize + 1).ToListAsync(cancellationToken);
            return new SetupPageDto
            {
                Rows = page.Take(OutreachSetup.PageSize).Select(x => OutreachSetup.ToRow(db, x)).ToList(),
                More = page.Count > OutreachSetup.PageSize
            };
        }

        // Everybody's name goes along, so records show who made them. Only people who can work on these outreaches,
        // and administrators, can also sign in on the computer.
        async Task<SetupPageDto> UsersAsync()
        {
            var assigned = await db.CareProgramStaff.Where(x => ids.Contains(x.CareProgramId)).Select(x => x.UserId).ToListAsync(cancellationToken);
            var working = assigned.ToHashSet();
            var users = await db.Users.AsNoTracking()
                .Include(u => u.Role).ThenInclude(r => r!.ModuleAccess)
                .Include(u => u.ModuleAccess)
                .Where(u => u.TenantId == id)
                .OrderBy(u => u.Id).Skip(skip).Take(OutreachSetup.PageSize + 1)
                .AsSplitQuery()
                .ToListAsync(cancellationToken);
            foreach (var user in users)
            {
                user.Email = null;
                if (!working.Contains(user.Id) && OutreachAccess.IsRestricted(user))
                {
                    user.PasswordHash = "not-on-this-computer";
                }
            }

            return new SetupPageDto
            {
                Rows = users.Take(OutreachSetup.PageSize).Select(x => OutreachSetup.ToRow(db, x)).ToList(),
                More = users.Count > OutreachSetup.PageSize
            };
        }
    }
}

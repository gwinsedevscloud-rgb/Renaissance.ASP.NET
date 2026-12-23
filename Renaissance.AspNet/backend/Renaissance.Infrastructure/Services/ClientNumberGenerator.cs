using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Infrastructure.Services;

public class ClientNumberGenerator : IClientNumberGenerator
{
    private readonly RenaissanceDbContext _db;
    private readonly ITenantContext _tenant;
    private readonly string _siteTag;

    public ClientNumberGenerator(RenaissanceDbContext db, ITenantContext tenant, IOptions<DeploymentOptions> deployment)
    {
        _db = db;
        _tenant = tenant;
        _siteTag = SiteTag(deployment.Value);
    }

    /// <summary>
    /// A field laptop counts separately from the online server, so its numbers carry letters of their own
    /// and the two can never issue the same one. The online server uses none.
    /// </summary>
    private static string SiteTag(DeploymentOptions deployment)
    {
        var configured = new string((deployment.SiteCode ?? string.Empty).Where(char.IsLetter).ToArray()).ToUpperInvariant();
        if (configured.Length > 0)
        {
            return configured.Length > 4 ? configured[..4] : configured;
        }

        if (!deployment.EnableCloudUpload)
        {
            return string.Empty;
        }

        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ";
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(Environment.MachineName.ToUpperInvariant()));
        return new string(hash.Take(3).Select(b => letters[b % letters.Length]).ToArray());
    }

    private Guid TenantId => _tenant.TenantId ?? Tenant.DefaultTenantId;

    public async Task<T> WithNumberLockAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default)
    {
        if (_db.Database.CurrentTransaction is not null)
        {
            await AcquireLockAsync(cancellationToken);
            return await work(cancellationToken);
        }

        await using var transaction = await _db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await AcquireLockAsync(cancellationToken);
            var result = await work(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            _db.ChangeTracker.Clear();
            throw;
        }
    }

    /// <summary>Held until the surrounding transaction ends.</summary>
    private Task<int> AcquireLockAsync(CancellationToken cancellationToken)
    {
        var resource = $"patient-numbers:{TenantId}";
        return _db.Database.ExecuteSqlInterpolatedAsync(
            $@"DECLARE @result int;
               EXEC @result = sp_getapplock @Resource = {resource}, @LockMode = 'Exclusive', @LockOwner = 'Transaction', @LockTimeout = 30000;
               IF @result < 0 THROW 50001, 'Patient numbering is busy. Please try again.', 1;",
            cancellationToken);
    }

    public async Task<string> PeekNextAsync(CancellationToken cancellationToken = default)
    {
        var sequence = await _db.ClientNumberSequences
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, cancellationToken);

        var next = (sequence?.LastSequence ?? 0) + 1;
        return await FormatFacilityNumberAsync(next, cancellationToken);
    }

    public async Task<string> GenerateAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            var next = await _db.Database
                .SqlQuery<long>($@"UPDATE client_number_sequence
                                   SET LastSequence = LastSequence + 1, Version = Version + 1
                                   OUTPUT inserted.LastSequence AS Value
                                   WHERE Id = 1")
                .ToListAsync(cancellationToken);

            if (next.Count == 0)
            {
                throw new InvalidOperationException("The patient number sequence is missing. Restart the API.");
            }

            var number = await FormatFacilityNumberAsync(next[0], cancellationToken);
            if (!await IsTakenAsync(number, null, cancellationToken))
            {
                return number;
            }
        }
    }

    public async Task<string> NextForProgramAsync(CareProgram program, CancellationToken cancellationToken = default)
    {
        // Read the counter from the database: the tracked program may have been loaded before the lock.
        var serial = await _db.CarePrograms.AsNoTracking()
            .Where(p => p.Id == program.Id)
            .Select(p => p.NextSerialNumber)
            .FirstAsync(cancellationToken);
        serial = Math.Max(serial, 1);

        var number = FormatProgramNumber(program, serial);
        while (await IsTakenAsync(number, null, cancellationToken))
        {
            number = FormatProgramNumber(program, ++serial);
        }

        program.NextSerialNumber = serial + 1;
        return number;
    }

    public async Task<bool> IsTakenAsync(string code, Guid? claimingCardId = null, CancellationToken cancellationToken = default)
    {
        // Uniqueness is for the whole organization, including outreaches the caller cannot see and deleted records.
        var tenantId = TenantId;
        return await _db.Patients.IgnoreQueryFilters()
                   .AnyAsync(p => p.TenantId == tenantId && p.ClientNumber == code, cancellationToken)
               || await _db.SecondaryOutreachRegistrations.IgnoreQueryFilters()
                   .AnyAsync(r => r.RegistrationCode == code && r.CareProgram!.TenantId == tenantId, cancellationToken)
               || await _db.ProgramPatientIds.IgnoreQueryFilters()
                   // A fresh number must avoid every printed card; claiming a card only has to avoid used ones.
                   .AnyAsync(x => x.Code == code && x.Id != claimingCardId && x.CareProgram!.TenantId == tenantId
                       && (claimingCardId == null || x.Status != ProgramPatientIdStatus.Available), cancellationToken);
    }

    public string FormatProgramNumber(CareProgram program, int serial)
        => $"{program.OutreachCode}-{_siteTag}{serial.ToString().PadLeft(program.SerialPadding, '0')}";

    private async Task<string> FormatFacilityNumberAsync(long sequence, CancellationToken cancellationToken)
    {
        var tenantId = TenantId;
        var prefix = await _db.HospitalSettings.AsNoTracking()
            .Where(x => x.TenantId == tenantId)
            .Select(x => x.ClientNumberPrefix)
            .FirstOrDefaultAsync(cancellationToken);

        prefix = string.IsNullOrWhiteSpace(prefix) ? "ACH" : prefix.Trim().ToUpperInvariant();
        return $"{prefix}{_siteTag}{sequence:D4}";
    }
}

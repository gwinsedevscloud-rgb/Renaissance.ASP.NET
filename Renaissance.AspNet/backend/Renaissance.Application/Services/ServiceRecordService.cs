using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IServiceRecordService
{
    Task<List<ServiceRecord>> GetRecentAsync(AppModule module, int count, CancellationToken cancellationToken = default);
    Task<ServiceRecord?> GetByIdAsync(AppModule module, Guid id, CancellationToken cancellationToken = default);
    Task<ServiceRecord> CreateAsync(ServiceRecord record, CancellationToken cancellationToken = default);
    Task<ServiceRecord?> UpdateAsync(AppModule module, Guid id, ServiceRecord incoming, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(AppModule module, Guid id, CancellationToken cancellationToken = default);
}

public class ServiceRecordService : IServiceRecordService
{
    private readonly IApplicationDbContext _db;
    private readonly IReferralService _referrals;

    public ServiceRecordService(IApplicationDbContext db, IReferralService referrals)
    {
        _db = db;
        _referrals = referrals;
    }

    public async Task<List<ServiceRecord>> GetRecentAsync(AppModule module, int count, CancellationToken cancellationToken = default)
        => await _db.ServiceRecords.AsNoTracking()
            .Where(r => r.Module == module && !r.Archived)
            .OrderByDescending(r => r.CreatedDate)
            .Take(Math.Clamp(count, 1, 200))
            .ToListAsync(cancellationToken);

    public async Task<ServiceRecord?> GetByIdAsync(AppModule module, Guid id, CancellationToken cancellationToken = default)
        => await _db.ServiceRecords.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == id && r.Module == module && !r.Archived, cancellationToken);

    public async Task<ServiceRecord> CreateAsync(ServiceRecord record, CancellationToken cancellationToken = default)
    {
        record.Answers = await CleanAsync(record.Module, record.PatientId, record.Answers, cancellationToken);
        if (record.Id == Guid.Empty)
        {
            record.Id = Guid.NewGuid();
        }

        AuditHelper.SetCreated(record);
        _db.ServiceRecords.Add(record);
        await _db.SaveChangesAsync(cancellationToken);
        await _referrals.CompleteActiveForPatientModuleAsync(
            record.PatientId, record.Module, record.CreatedBy ?? "system", cancellationToken);
        return record;
    }

    public async Task<ServiceRecord?> UpdateAsync(AppModule module, Guid id, ServiceRecord incoming, CancellationToken cancellationToken = default)
    {
        var record = await _db.ServiceRecords.FirstOrDefaultAsync(r => r.Id == id && r.Module == module && !r.Archived, cancellationToken);
        if (record is null)
        {
            return null;
        }

        RecordChangedException.ThrowIfChanged(record, incoming.UpdatedDate);
        record.Answers = await CleanAsync(module, record.PatientId, incoming.Answers, cancellationToken);
        AuditHelper.SetUpdated(record);
        await _db.SaveChangesAsync(cancellationToken);
        return record;
    }

    public async Task<bool> DeleteAsync(AppModule module, Guid id, CancellationToken cancellationToken = default)
    {
        var record = await _db.ServiceRecords.FirstOrDefaultAsync(r => r.Id == id && r.Module == module && !r.Archived, cancellationToken);
        if (record is null)
        {
            return false;
        }

        AuditHelper.SoftDelete(record);
        await _db.SaveChangesAsync(cancellationToken);
        return true;
    }

    private async Task<Dictionary<string, string>> CleanAsync(
        AppModule module, Guid patientId, Dictionary<string, string>? answers, CancellationToken cancellationToken)
    {
        var form = ServiceForms.Find(module.ToString()) ?? throw new InvalidOperationException("This service point has no form.");
        var patient = await _db.Patients.AsNoTracking()
            .Where(p => p.Id == patientId && !p.Archived)
            .Select(p => new { p.Sex })
            .FirstOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("Patient not found.");

        var cleaned = ServiceForms.Clean(form, answers ?? [], patient.Sex, DateTime.UtcNow, out var problem);
        return problem is null ? cleaned : throw new InvalidOperationException(problem);
    }
}

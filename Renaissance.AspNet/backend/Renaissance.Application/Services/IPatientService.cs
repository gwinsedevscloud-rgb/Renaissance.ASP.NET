using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Services;

public interface IPatientService
{
    /// <param name="history">False leaves out the visit history, which takes a query for every service point.</param>
    Task<List<PatientListItemDto>> GetAllAsync(string? q, bool history = true, CancellationToken cancellationToken = default);
    Task<Patient?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<string> PeekNextClientNumberAsync(CancellationToken cancellationToken = default);
    Task<Patient> CreateAsync(Patient patient, IReadOnlyCollection<Guid>? notSameAs = null, CancellationToken cancellationToken = default);
    Task<Patient?> UpdateAsync(Guid id, Patient incoming, CancellationToken cancellationToken = default);
    Task<bool> DeleteAsync(Guid id, CancellationToken cancellationToken = default);
}

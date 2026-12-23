using Renaissance.Domain.Entities;

namespace Renaissance.Application.Common.Interfaces;

/// <summary>
/// The only place patient numbers come from. Numbers are handed out one caller at a time per organization,
/// and a number already held by a patient, registration or printed card is never handed out again.
/// </summary>
public interface IClientNumberGenerator
{
    Task<string> PeekNextAsync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Runs <paramref name="work"/> in a transaction while holding the organization's numbering lock.
    /// Any number taken inside must also be saved inside.
    /// </summary>
    Task<T> WithNumberLockAsync<T>(Func<CancellationToken, Task<T>> work, CancellationToken cancellationToken = default);

    /// <summary>Next facility number. Call inside <see cref="WithNumberLockAsync{T}"/>.</summary>
    Task<string> GenerateAsync(CancellationToken cancellationToken = default);

    /// <summary>Next number for an outreach, advancing its counter. Call inside <see cref="WithNumberLockAsync{T}"/>.</summary>
    Task<string> NextForProgramAsync(CareProgram program, CancellationToken cancellationToken = default);

    /// <summary>Whether the number is already used in this organization, ignoring the card being claimed.</summary>
    Task<bool> IsTakenAsync(string code, Guid? claimingCardId = null, CancellationToken cancellationToken = default);

    /// <summary>Formats an outreach number, marked with this server's site letters when it is a field laptop.</summary>
    string FormatProgramNumber(CareProgram program, int serial);
}

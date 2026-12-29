using Renaissance.Application.DTOs;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IOutreachModeService
{
    Task<bool> IsOutreachModuleEnabledAsync(CancellationToken cancellationToken = default);
    Task<bool> IsOutreachModeAsync(CancellationToken cancellationToken = default);
    Task<CareProgramSummaryDto?> GetActiveProgramAsync(CancellationToken cancellationToken = default);
    Task<OutreachStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);
    Task<AppModule?> GetNextModuleAfterAsync(AppModule sourceModule, Guid patientId, CancellationToken cancellationToken = default);
    IReadOnlyList<AppModule> GetFlowModules();
    /// <summary>Counts for one programme's service points, limited to the patients this user may see.</summary>
    Task<PeopleSeenDto> GetPeopleSeenAsync(Guid programId, CancellationToken cancellationToken = default);
}

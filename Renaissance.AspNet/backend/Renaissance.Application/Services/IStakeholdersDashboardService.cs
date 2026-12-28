using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

public interface IStakeholdersDashboardService
{
    Task<StakeholdersDashboardDto> GetAsync(CancellationToken cancellationToken = default);

    /// <summary>All programmes and locations together, optionally limited to one of either. Null outside MedReach.</summary>
    Task<ConsolidatedReportDto?> GetConsolidatedAsync(
        Renaissance.Domain.Enums.CareProgramType? programType,
        string? location,
        CancellationToken cancellationToken = default);
}

using Renaissance.Application.DTOs;

namespace Renaissance.Application.Common.Interfaces;

public interface ITenantLogoService
{
    Task<TenantLogoDto?> GetAsync(Guid tenantId, CancellationToken cancellationToken = default);

    /// <summary>Adds or replaces the logo. Throws <see cref="InvalidOperationException"/> when the picture is not acceptable.</summary>
    Task SaveAsync(Guid tenantId, byte[] content, string actor, CancellationToken cancellationToken = default);

    Task RemoveAsync(Guid tenantId, CancellationToken cancellationToken = default);
}

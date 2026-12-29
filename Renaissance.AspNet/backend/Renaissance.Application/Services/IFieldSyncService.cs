using Renaissance.Application.DTOs;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IFieldSyncService
{
    Task<FieldSyncPullDto> PullAsync(
        string? deviceId = null,
        string? deviceLabel = null,
        string? actor = null,
        CancellationToken cancellationToken = default);

    Task<FieldSyncPushResultDto> PushAsync(
        FieldSyncPushRequest request,
        string actor,
        Guid userId,
        bool isSystemAdmin,
        CancellationToken cancellationToken = default);

    /// <summary>Patients waiting at the given service points, urgent first, then by longest wait. Approved tablets only.</summary>
    Task<List<FieldWaitingPatientDto>> GetWaitingAsync(
        string deviceId,
        string actor,
        IReadOnlyList<AppModule> modules,
        CancellationToken cancellationToken = default);

    Task<List<FieldDeviceDto>> ListDevicesAsync(CancellationToken cancellationToken = default);

    Task<FieldDeviceDto> RegisterDeviceAsync(
        FieldDeviceRegisterRequest request,
        string actor,
        CancellationToken cancellationToken = default);

    Task<FieldDeviceDto> AuthorizeDeviceAsync(
        string deviceId,
        string actor,
        CancellationToken cancellationToken = default);

    Task<FieldDeviceDto> BlockDeviceAsync(
        string deviceId,
        string actor,
        CancellationToken cancellationToken = default);
}

using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

public interface IFieldForwardService
{
    Task<FieldForwardStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<FieldForwardUploadResultDto> UploadAsync(
        FieldForwardUploadRequest request,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Sends what is waiting with this computer's own key, when it is connected and there is internet.
    /// Records that were refused before are only tried again when <paramref name="retryRefused"/> is set.
    /// </summary>
    Task SendWaitingAsync(bool retryRefused, CancellationToken cancellationToken = default);
}

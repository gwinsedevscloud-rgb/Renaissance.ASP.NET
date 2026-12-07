using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

public interface IFieldForwardService
{
    Task<FieldForwardStatusDto> GetStatusAsync(CancellationToken cancellationToken = default);

    Task<FieldForwardUploadResultDto> UploadAsync(
        FieldForwardUploadRequest request,
        CancellationToken cancellationToken = default);
}

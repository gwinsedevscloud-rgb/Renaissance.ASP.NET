using Renaissance.Application.DTOs;

namespace Renaissance.Application.Services;

/// <summary>On the outreach computer: its own connection to the online server.</summary>
public interface ICloudConnectionService
{
    /// <summary>Never set up: it has no staff yet but the example accounts every installation starts with.</summary>
    Task<bool> IsNewAsync(CancellationToken cancellationToken = default);

    /// <summary>Numbers only, for the status line that MedReach Desktop shows to everybody.</summary>
    Task<CloudStateDto> GetStateAsync(CancellationToken cancellationToken = default);

    /// <summary>Signs in online once with an administrator's account and keeps only a key for this computer.</summary>
    Task ConnectAsync(ConnectComputerRequest request, CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);

    /// <summary>The offline outreaches that are running online.</summary>
    Task<List<CloudOutreachDto>> GetOutreachesAsync(CancellationToken cancellationToken = default);

    /// <summary>Copies an outreach's setup, staff, stock and patients to this computer. All of it or nothing.</summary>
    Task<DownloadOutreachResultDto> DownloadAsync(string? outreachCode, CancellationToken cancellationToken = default);
}

/// <summary>On the online server: the outreach computers it trusts.</summary>
public interface IOutreachComputerService
{
    Task<string> IssueKeyAsync(IssueComputerKeyRequest request, Guid userId, string userName, CancellationToken cancellationToken = default);

    /// <summary>The device a key belongs to, or null when the key is wrong. The caller checks whether it is blocked.</summary>
    Task<Renaissance.Domain.Entities.FieldDevice?> FindAsync(string? computerId, string? key, CancellationToken cancellationToken = default);

    /// <summary>A tablet that was approved on the outreach computer needs no second approval here. A blocked one stays blocked.</summary>
    Task TrustTabletAsync(string deviceId, string? label, Renaissance.Domain.Entities.FieldDevice computer, CancellationToken cancellationToken = default);

    Task<List<CloudOutreachDto>> GetOutreachesAsync(CancellationToken cancellationToken = default);

    Task<SetupPageDto> ReadSetupAsync(string part, string? outreachCode, int skip, CancellationToken cancellationToken = default);
}

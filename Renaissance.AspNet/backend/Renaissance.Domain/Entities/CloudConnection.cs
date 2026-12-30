namespace Renaissance.Domain.Entities;

/// <summary>
/// How an outreach computer reaches the online server by itself. Made once by an administrator; the password they
/// typed is never kept, only this computer's own key, which can be blocked online under Field devices.
/// </summary>
public class CloudConnection
{
    public Guid TenantId { get; set; }
    /// <summary>The name of this computer in the online list of field devices.</summary>
    public string ComputerId { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string CloudAddress { get; set; } = string.Empty;
    /// <summary>Encrypted for this Windows account, so a copy of the database alone cannot be used to connect.</summary>
    public string ProtectedKey { get; set; } = string.Empty;
    public string ConnectedBy { get; set; } = string.Empty;
    public DateTime ConnectedAtUtc { get; set; }
    /// <summary>The last time the online server answered.</summary>
    public DateTime? LastOnlineUtc { get; set; }
    public DateTime? LastSentUtc { get; set; }
    public DateTime? LastDownloadUtc { get; set; }
    /// <summary>The online server no longer accepts this computer. Null while all is well.</summary>
    public string? Refused { get; set; }
}

using Renaissance.Domain.Enums;

namespace Renaissance.Domain.Entities;

/// <summary>
/// Field tablet that has joined or synced via api/field-sync.
/// </summary>
public class FieldDevice
{
    /// <summary>Each organization approves or blocks a tablet for itself.</summary>
    public Guid TenantId { get; set; }
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public FieldDeviceStatus Status { get; set; } = FieldDeviceStatus.Pending;
    public DateTime FirstSeenUtc { get; set; }
    public DateTime LastSeenUtc { get; set; }
    public DateTime? LastPullUtc { get; set; }
    public DateTime? LastPushUtc { get; set; }
    public string? LastActor { get; set; }
    public DateTime? AuthorizedAtUtc { get; set; }
    public string? AuthorizedBy { get; set; }
    public DateTime? BlockedAtUtc { get; set; }
    public string? BlockedBy { get; set; }

    /// <summary>Set for an outreach computer that sends by itself: a fingerprint of its key, never the key.</summary>
    public string? ComputerKeyHash { get; set; }
    /// <summary>The administrator who connected that computer.</summary>
    public Guid? ConnectedByUserId { get; set; }
}

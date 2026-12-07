namespace Renaissance.Domain.Entities;

/// <summary>
/// Raw Field push item waiting to be forwarded from a LAN laptop to the cloud after an outreach trip.
/// </summary>
public class FieldForwardOutbox
{
    public Guid ClientRecordId { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public string DeviceId { get; set; } = string.Empty;
    public string? DeviceLabel { get; set; }
    public string PayloadJson { get; set; } = string.Empty;
    public string? ClientNumber { get; set; }
    public Guid LanServerId { get; set; }
    public string Status { get; set; } = FieldForwardStatuses.Pending;
    public string? LastError { get; set; }
    public DateTime CapturedAtUtc { get; set; }
    public DateTime QueuedAtUtc { get; set; }
    public DateTime? UploadedAtUtc { get; set; }
    public Guid? CloudServerId { get; set; }
    public int AttemptCount { get; set; }
}

public static class FieldForwardStatuses
{
    public const string Pending = "Pending";
    public const string Uploaded = "Uploaded";
    public const string Failed = "Failed";
}

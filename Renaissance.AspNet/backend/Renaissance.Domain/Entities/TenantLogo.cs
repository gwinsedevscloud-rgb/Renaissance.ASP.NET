namespace Renaissance.Domain.Entities;

/// <summary>An organization's logo. Kept out of <see cref="Tenant"/> so the picture is only read when it is shown.</summary>
public class TenantLogo
{
    public Guid TenantId { get; set; }
    public Tenant? Tenant { get; set; }
    public byte[] Content { get; set; } = [];
    public string ContentType { get; set; } = string.Empty;
    public DateTime UpdatedAtUtc { get; set; }
    public string? UpdatedBy { get; set; }
}

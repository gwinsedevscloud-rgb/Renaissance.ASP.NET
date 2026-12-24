using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;

namespace Renaissance.Application.Services;

public class TenantLogoService : ITenantLogoService
{
    public const int MaxBytes = 1024 * 1024;

    private readonly IApplicationDbContext _db;

    public TenantLogoService(IApplicationDbContext db)
    {
        _db = db;
    }

    public Task<TenantLogoDto?> GetAsync(Guid tenantId, CancellationToken cancellationToken = default)
        => _db.TenantLogos.AsNoTracking()
            .Where(l => l.TenantId == tenantId)
            .Select(l => new TenantLogoDto(l.Content, l.ContentType))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task SaveAsync(Guid tenantId, byte[] content, string actor, CancellationToken cancellationToken = default)
    {
        if (content.Length == 0)
        {
            throw new InvalidOperationException("Choose a logo to upload.");
        }

        if (content.Length > MaxBytes)
        {
            throw new InvalidOperationException("The logo must be 1 MB or smaller.");
        }

        var contentType = DetectImageType(content)
            ?? throw new InvalidOperationException("The logo must be a PNG, JPG or WebP picture.");

        if (!await _db.Tenants.AnyAsync(t => t.Id == tenantId, cancellationToken))
        {
            throw new InvalidOperationException("Organization not found.");
        }

        var logo = await _db.TenantLogos.FirstOrDefaultAsync(l => l.TenantId == tenantId, cancellationToken);
        if (logo is null)
        {
            logo = new TenantLogo { TenantId = tenantId };
            _db.TenantLogos.Add(logo);
        }

        logo.Content = content;
        logo.ContentType = contentType;
        logo.UpdatedAtUtc = DateTime.UtcNow;
        logo.UpdatedBy = actor;
        await _db.SaveChangesAsync(cancellationToken);
    }

    public async Task RemoveAsync(Guid tenantId, CancellationToken cancellationToken = default)
    {
        var logo = await _db.TenantLogos.FirstOrDefaultAsync(l => l.TenantId == tenantId, cancellationToken);
        if (logo is not null)
        {
            _db.TenantLogos.Remove(logo);
            await _db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Goes by the file's own bytes, not its name. SVG is refused because it can carry scripts.</summary>
    private static string? DetectImageType(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
        {
            return "image/png";
        }

        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
        {
            return "image/jpeg";
        }

        return content.Length > 12 && content.StartsWith("RIFF"u8) && content[8..].StartsWith("WEBP"u8)
            ? "image/webp"
            : null;
    }
}

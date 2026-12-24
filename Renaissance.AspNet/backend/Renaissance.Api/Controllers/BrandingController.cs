using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>Organization logos: everyone sees their own, its administrators change it, the platform admin manages all.</summary>
[ApiController]
public class BrandingController : ControllerBase
{
    // Room for the form around the picture; the service checks the picture itself.
    private const int RequestLimit = TenantLogoService.MaxBytes + 64 * 1024;

    private readonly ITenantLogoService _logos;
    private readonly ITenantContext _tenant;

    public BrandingController(ITenantLogoService logos, ITenantContext tenant)
    {
        _logos = logos;
        _tenant = tenant;
    }

    [HttpGet("api/branding/logo")]
    public Task<IActionResult> GetOwn(CancellationToken cancellationToken)
        => _tenant.TenantId is { } id ? GetLogoAsync(id, cancellationToken) : Task.FromResult<IActionResult>(NoContent());

    [HttpPut("api/branding/logo")]
    [RequireModule(AppModule.Administration)]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> SaveOwn(IFormFile file, CancellationToken cancellationToken)
        => _tenant.TenantId is { } id ? SaveLogoAsync(id, file, cancellationToken) : Task.FromResult<IActionResult>(Forbid());

    [HttpDelete("api/branding/logo")]
    [RequireModule(AppModule.Administration)]
    public Task<IActionResult> RemoveOwn(CancellationToken cancellationToken)
        => _tenant.TenantId is { } id ? RemoveLogoAsync(id, cancellationToken) : Task.FromResult<IActionResult>(Forbid());

    [HttpGet("api/tenants/{id:guid}/logo")]
    [RequireModule(AppModule.Tenants)]
    public Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
        => GetLogoAsync(id, cancellationToken);

    [HttpPut("api/tenants/{id:guid}/logo")]
    [RequireModule(AppModule.Tenants)]
    [RequestSizeLimit(RequestLimit)]
    public Task<IActionResult> Save(Guid id, IFormFile file, CancellationToken cancellationToken)
        => SaveLogoAsync(id, file, cancellationToken);

    [HttpDelete("api/tenants/{id:guid}/logo")]
    [RequireModule(AppModule.Tenants)]
    public Task<IActionResult> Remove(Guid id, CancellationToken cancellationToken)
        => RemoveLogoAsync(id, cancellationToken);

    private async Task<IActionResult> GetLogoAsync(Guid tenantId, CancellationToken cancellationToken)
        => await _logos.GetAsync(tenantId, cancellationToken) is { } logo
            ? File(logo.Content, logo.ContentType)
            : NoContent();

    private async Task<IActionResult> SaveLogoAsync(Guid tenantId, IFormFile file, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await file.CopyToAsync(buffer, cancellationToken);

        try
        {
            await _logos.SaveAsync(tenantId, buffer.ToArray(), User.FindFirstValue(ClaimTypes.Name) ?? "admin", cancellationToken);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    private async Task<IActionResult> RemoveLogoAsync(Guid tenantId, CancellationToken cancellationToken)
    {
        await _logos.RemoveAsync(tenantId, cancellationToken);
        return NoContent();
    }
}

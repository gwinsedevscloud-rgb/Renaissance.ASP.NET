using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;
using System.Security.Claims;

namespace Renaissance.Api.Controllers;

[ApiController]
[Route("api/field-sync")]
public class FieldSyncController : ControllerBase
{
    private readonly IFieldSyncService _sync;

    private readonly IUserModuleAccessService _access;

    public FieldSyncController(IFieldSyncService sync, IUserModuleAccessService access)
    {
        _sync = sync;
        _access = access;
    }

    /// <summary>Patients waiting at the service points this person is assigned to.</summary>
    [HttpGet("waiting")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<List<FieldWaitingPatientDto>>> Waiting([FromQuery] string deviceId, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var userId))
        {
            return Unauthorized();
        }

        try
        {
            var modules = (await _access.GetAccessibleModulesAsync(userId, cancellationToken))
                .Where(m => m == AppModule.Triage || HospitalModuleCatalog.ReferralTargetModules.Contains(m))
                .ToList();
            return Ok(await _sync.GetWaitingAsync(deviceId, User.Identity?.Name ?? "field", modules, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>Download outreach config + clinical catalogs for offline caching.</summary>
    [HttpGet("pull")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<FieldSyncPullDto>> Pull(
        [FromQuery] string? deviceId = null,
        [FromQuery] string? deviceLabel = null,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var actor = User.Identity?.Name ?? "field";
            return Ok(await _sync.PullAsync(deviceId, deviceLabel, actor, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>Upload queued offline clinical records from a field tablet.</summary>
    [HttpPost("push")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<FieldSyncPushResultDto>> Push(
        [FromBody] FieldSyncPushRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = User.Identity?.Name ?? "field";
            var userIdValue = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
            if (!Guid.TryParse(userIdValue, out var userId))
            {
                return Unauthorized();
            }

            var isAdmin = User.IsInRole("Administrator") || User.IsInRole("Tenant Administrator");
            return Ok(await _sync.PushAsync(request, actor, userId, isAdmin, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>Tablet announces itself after sign-in so admins can see and approve it.</summary>
    [HttpPost("devices/register")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<FieldDeviceDto>> RegisterDevice(
        [FromBody] FieldDeviceRegisterRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = User.Identity?.Name ?? "field";
            return Ok(await _sync.RegisterDeviceAsync(request, actor, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>List field tablets that have joined or synced (admin visibility).</summary>
    [HttpGet("devices")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<List<FieldDeviceDto>>> Devices(CancellationToken cancellationToken)
        => Ok(await _sync.ListDevicesAsync(cancellationToken));

    /// <summary>Authorize / save a tablet so it can pull and push.</summary>
    [HttpPost("devices/{deviceId}/authorize")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldDeviceDto>> AuthorizeDevice(
        string deviceId,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = User.Identity?.Name ?? "admin";
            return Ok(await _sync.AuthorizeDeviceAsync(deviceId, actor, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    /// <summary>Kick out a tablet so it cannot sync until authorized again.</summary>
    [HttpPost("devices/{deviceId}/block")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldDeviceDto>> BlockDevice(
        string deviceId,
        CancellationToken cancellationToken)
    {
        try
        {
            var actor = User.Identity?.Name ?? "admin";
            return Ok(await _sync.BlockDeviceAsync(deviceId, actor, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

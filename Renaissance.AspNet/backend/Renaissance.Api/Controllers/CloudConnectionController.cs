using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Renaissance.Api.Authorization;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>On the outreach computer: connecting it to the online website, and getting an outreach from there.</summary>
[ApiController]
[Route("api/cloud-connection")]
public class CloudConnectionController(ICloudConnectionService cloud, ITenantContext tenant, IOptions<DeploymentOptions> deployment) : ControllerBase
{
    public record StartDto(bool New);

    public class StartRequest : ConnectComputerRequest
    {
        public string? OutreachCode { get; set; }
    }

    /// <summary>Whether this is an outreach computer that has never been set up.</summary>
    [HttpGet("start")]
    [AllowAnonymous]
    public async Task<StartDto> IsNew(CancellationToken cancellationToken)
        => new(await cloud.IsNewAsync(cancellationToken));

    /// <summary>How many records wait. No names or numbers of patients, so nobody has to be signed in.</summary>
    [HttpGet("state")]
    [AllowAnonymous]
    public async Task<ActionResult<CloudStateDto>> State(CancellationToken cancellationToken)
        => deployment.Value.EnableCloudUpload ? await cloud.GetStateAsync(cancellationToken) : NotFound();

    /// <summary>
    /// First use of a new computer. Nobody has an account on it yet, so the online administrator's sign-in is what
    /// protects this. Once done it is closed, and connecting again needs an administrator who is signed in here.
    /// </summary>
    [HttpPost("start")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-login")]
    public async Task<ActionResult<DownloadOutreachResultDto>> Start([FromBody] StartRequest request, CancellationToken cancellationToken)
    {
        if (!await cloud.IsNewAsync(cancellationToken))
        {
            return BadRequest("This computer is already set up. Sign in to it instead.");
        }

        return await TryAsync(async () =>
        {
            await cloud.ConnectAsync(request, cancellationToken);
            return await cloud.DownloadAsync(request.OutreachCode, cancellationToken);
        });
    }

    [HttpPost("connect")]
    [RequireModule(AppModule.Administration)]
    [EnableRateLimiting("auth-login")]
    public Task<ActionResult<bool>> Connect([FromBody] ConnectComputerRequest request, CancellationToken cancellationToken)
        => TryAsync(async () =>
        {
            await cloud.ConnectAsync(request, cancellationToken);
            return true;
        });

    [HttpPost("disconnect")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<bool>> Disconnect(CancellationToken cancellationToken)
        => TryAsync(async () =>
        {
            await cloud.DisconnectAsync(cancellationToken);
            return true;
        });

    [HttpGet("outreaches")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<List<CloudOutreachDto>>> Outreaches(CancellationToken cancellationToken)
        => TryAsync(() => cloud.GetOutreachesAsync(cancellationToken));

    [HttpPost("download")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<DownloadOutreachResultDto>> Download([FromBody] DownloadOutreachRequest request, CancellationToken cancellationToken)
        => TryAsync(() => cloud.DownloadAsync(request.OutreachCode, cancellationToken));

    private async Task<ActionResult<T>> TryAsync<T>(Func<Task<T>> work)
    {
        if (User.Identity?.IsAuthenticated == true && tenant.TenantId != Tenant.DefaultTenantId)
        {
            return BadRequest("Only MedReach outreach computers can be connected.");
        }

        try
        {
            return Ok(await work());
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

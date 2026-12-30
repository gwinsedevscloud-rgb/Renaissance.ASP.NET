using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Renaissance.Api.Authorization;
using Renaissance.Api.Services;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Services;

namespace Renaissance.Api.Controllers;

/// <summary>
/// For outreach computers that send by themselves. Each has a key of its own, which can do only what is here:
/// send records and copy an outreach's setup. Blocking the computer under Field devices stops it at once.
/// </summary>
[ApiController]
[Route("api/outreach-computers")]
public class OutreachComputersController(IOutreachComputerService computers, IFieldSyncService sync) : ControllerBase
{
    [HttpPost("connect")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<IssueComputerKeyResponse>> Connect([FromBody] IssueComputerKeyRequest request, CancellationToken cancellationToken)
    {
        if (!Guid.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub"), out var userId))
        {
            return Unauthorized();
        }

        try
        {
            return new IssueComputerKeyResponse { Key = await computers.IssueKeyAsync(request, userId, User.Identity?.Name ?? "admin", cancellationToken) };
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpGet("check")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    public Task<IActionResult> Check(CancellationToken cancellationToken)
        => AsComputerAsync(_ => Task.FromResult<IActionResult>(NoContent()), cancellationToken);

    [HttpGet("outreaches")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    public Task<IActionResult> Outreaches(CancellationToken cancellationToken)
        => AsComputerAsync(async _ => Ok(await computers.GetOutreachesAsync(cancellationToken)), cancellationToken);

    [HttpGet("setup/{part}")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    public Task<IActionResult> Setup(string part, string? outreach, int skip, CancellationToken cancellationToken)
        => AsComputerAsync(async _ => Ok(await computers.ReadSetupAsync(part, outreach, Math.Max(skip, 0), cancellationToken)), cancellationToken);

    [HttpPost("push")]
    [AllowAnonymous]
    [EnableRateLimiting("auth-refresh")]
    public Task<IActionResult> Push([FromBody] FieldSyncPushRequest request, CancellationToken cancellationToken)
        => AsComputerAsync(async computer =>
        {
            if (string.IsNullOrWhiteSpace(request.DeviceId) || request.DeviceId.Trim() == CloudQueue.ComputerDeviceId)
            {
                request.DeviceId = computer.DeviceId;
                request.DeviceLabel = computer.DeviceLabel;
            }
            else
            {
                await computers.TrustTabletAsync(request.DeviceId, request.DeviceLabel, computer, cancellationToken);
            }

            return Ok(await sync.PushAsync(request, User.Identity!.Name!, computer.ConnectedByUserId ?? Guid.Empty, true, cancellationToken));
        }, cancellationToken);

    /// <summary>Checks the key, then works for MedReach in the name of the administrator who connected the computer.</summary>
    private async Task<IActionResult> AsComputerAsync(Func<FieldDevice, Task<IActionResult>> work, CancellationToken cancellationToken)
    {
        // Lets the computer tell this server's answer from that of a Wi-Fi sign-in page.
        Response.Headers[CloudClient.ComputerHeader] = "1";

        var computer = await computers.FindAsync(Request.Headers[CloudClient.ComputerHeader], Request.Headers[CloudClient.KeyHeader], cancellationToken);
        if (computer is null)
        {
            return Unauthorized("This computer is not connected to the online website. Connect it again.");
        }

        if (computer.Status != FieldDeviceStatus.Authorized)
        {
            return StatusCode(StatusCodes.Status403Forbidden, "This computer was blocked online. An administrator can authorize it again on the website, under Field devices.");
        }

        HttpContext.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.Name, computer.AuthorizedBy ?? "outreach computer"),
            new Claim(HttpTenantContext.TenantIdClaim, computer.TenantId.ToString())
        ], "OutreachComputer"));

        try
        {
            return await work(computer);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

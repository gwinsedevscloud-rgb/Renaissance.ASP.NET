using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>How a tablet finds the right server before anyone has signed in. The code is the one after the @ in a username.</summary>
[ApiController]
[Route("api/lan")]
[AllowAnonymous]
public class LanController(IApplicationDbContext db, IOptions<DeploymentOptions> deployment) : ControllerBase
{
    public record HelloDto(string App, bool HasOutreach, List<string> Outreaches);

    public record WhereDto(string App, bool Offline);

    /// <summary>Answers only on a local server: which outreaches this computer works for.</summary>
    [HttpGet("hello")]
    public async Task<ActionResult<HelloDto>> Hello(string? code, CancellationToken cancellationToken)
    {
        if (!deployment.Value.AllowLanAccess)
        {
            return NotFound();
        }

        var codes = await LanOutreaches.CodesAsync(db, deployment.Value, cancellationToken);
        return new HelloDto("medreach", codes.Contains(code?.Trim() ?? string.Empty, StringComparer.OrdinalIgnoreCase), codes);
    }

    /// <summary>
    /// Asked of the online server: is this a running offline outreach, whose tablets belong on the outreach computer?
    /// An unknown code gets the same answer as an online outreach; sign-in explains what is wrong with it.
    /// </summary>
    [HttpGet("where")]
    [EnableRateLimiting("auth-refresh")]
    public async Task<ActionResult<WhereDto>> Where(string? code, CancellationToken cancellationToken)
    {
        var wanted = code?.Trim().ToUpperInvariant();
        var offline = !deployment.Value.EnableCloudUpload && !string.IsNullOrEmpty(wanted)
            && await db.CarePrograms.IgnoreQueryFilters().AnyAsync(
                p => p.TenantId == Tenant.DefaultTenantId && !p.Archived && p.OutreachCode == wanted
                    && p.Status == CareProgramStatus.Active && p.ProgramType != CareProgramType.Secondary && p.WorksOffline,
                cancellationToken);
        return new WhereDto("medreach", offline);
    }
}

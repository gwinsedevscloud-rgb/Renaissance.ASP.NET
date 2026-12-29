using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>How a tablet recognizes the outreach computer on the Wi-Fi, before anyone has signed in.</summary>
[ApiController]
[Route("api/lan")]
[AllowAnonymous]
public class LanController(IApplicationDbContext db, IOptions<DeploymentOptions> deployment) : ControllerBase
{
    public record HelloDto(string App, bool HasOutreach);

    /// <summary>Answers only on a local server. The code is the one after the @ in a username.</summary>
    [HttpGet("hello")]
    public async Task<ActionResult<HelloDto>> Hello(string? code, CancellationToken cancellationToken)
    {
        if (!deployment.Value.AllowLanAccess)
        {
            return NotFound();
        }

        var wanted = code?.Trim().ToUpperInvariant();
        // Nobody is signed in, so the organization is named here instead of by the usual filter.
        var has = !string.IsNullOrEmpty(wanted) && await db.CarePrograms.IgnoreQueryFilters().AnyAsync(
            p => p.TenantId == Tenant.DefaultTenantId && !p.Archived && p.OutreachCode == wanted && p.Status == CareProgramStatus.Active, cancellationToken);
        return new HelloDto("medreach", has);
    }
}

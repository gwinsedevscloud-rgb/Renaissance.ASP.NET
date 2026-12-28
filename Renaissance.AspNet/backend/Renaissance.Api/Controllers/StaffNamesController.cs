using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Api.Controllers;

/// <summary>Names of the organization's own staff by username, so records can show who attended to the patient.</summary>
[ApiController]
[Authorize]
[Route("api/staff-names")]
public class StaffNamesController(IApplicationDbContext db, ITenantContext tenant) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<Dictionary<string, string>>> Get(CancellationToken cancellationToken)
        => tenant.TenantId is { } id ? Ok(await StaffNames.LoadAsync(db, id, cancellationToken)) : Ok(new Dictionary<string, string>());
}

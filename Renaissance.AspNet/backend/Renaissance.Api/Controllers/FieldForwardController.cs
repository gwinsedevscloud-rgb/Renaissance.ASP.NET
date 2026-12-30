using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Api.Services;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

[ApiController]
[Route("api/field-forward")]
public class FieldForwardController : ControllerBase
{
    private readonly IFieldForwardService _forward;

    public FieldForwardController(IFieldForwardService forward)
    {
        _forward = forward;
    }

    /// <summary>What waits on this computer goes up together, whichever outreach the person has open.</summary>
    private void AllOutreaches() => HttpContext.Items.Remove(HttpTenantContext.OtherProgrammesKey);

    [HttpGet("status")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldForwardStatusDto>> Status(CancellationToken cancellationToken)
    {
        AllOutreaches();
        return Ok(await _forward.GetStatusAsync(cancellationToken));
    }

    [HttpPost("upload")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldForwardUploadResultDto>> Upload(
        [FromBody] FieldForwardUploadRequest request,
        CancellationToken cancellationToken)
    {
        AllOutreaches();
        try
        {
            return Ok(await _forward.UploadAsync(request, cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

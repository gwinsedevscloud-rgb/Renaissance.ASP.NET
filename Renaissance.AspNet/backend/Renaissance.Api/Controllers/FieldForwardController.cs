using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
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

    [HttpGet("status")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldForwardStatusDto>> Status(CancellationToken cancellationToken)
        => Ok(await _forward.GetStatusAsync(cancellationToken));

    [HttpPost("upload")]
    [RequireModule(AppModule.Administration)]
    public async Task<ActionResult<FieldForwardUploadResultDto>> Upload(
        [FromBody] FieldForwardUploadRequest request,
        CancellationToken cancellationToken)
    {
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

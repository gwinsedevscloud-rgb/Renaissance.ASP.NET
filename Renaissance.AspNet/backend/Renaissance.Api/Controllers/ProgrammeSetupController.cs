using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>The guided setup of a HIM or VF+ outreach. It sets stock and medicines, so it needs an administrator.</summary>
[ApiController]
[Route("api/care-programs/{programId:guid}/setup")]
[RequireModule(AppModule.Administration)]
public class ProgrammeSetupController(IProgrammeSetupService setup) : ControllerBase
{
    private string Actor => User.Identity?.Name ?? "admin";

    [HttpGet]
    public Task<ActionResult<ProgrammeSetupDto>> Get(Guid programId, CancellationToken cancellationToken)
        => RunAsync(() => setup.GetAsync(programId, cancellationToken));

    [HttpPut("service-points")]
    public Task<ActionResult<ProgrammeSetupDto>> SavePoints(Guid programId, [FromBody] SaveServicePointsRequest request, [FromQuery] bool draft, CancellationToken cancellationToken)
        => RunAsync(() => setup.SaveServicePointsAsync(programId, request.ServicePoints, draft, Actor, cancellationToken));

    [HttpPut("items")]
    public Task<ActionResult<ProgrammeSetupDto>> SaveItems(Guid programId, [FromBody] List<SetupItemDto> items, [FromQuery] bool draft, CancellationToken cancellationToken)
        => RunAsync(() => setup.SaveItemsAsync(programId, items, draft, Actor, cancellationToken));

    [HttpPut("lab-tests")]
    public Task<ActionResult<ProgrammeSetupDto>> SaveLabTests(Guid programId, [FromBody] List<SetupItemDto> tests, [FromQuery] bool draft, CancellationToken cancellationToken)
        => RunAsync(() => setup.SaveLabTestsAsync(programId, tests, draft, Actor, cancellationToken));

    [HttpPut("step/{step:int}")]
    public Task<ActionResult<bool>> Reach(Guid programId, int step, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            await setup.ReachAsync(programId, step, Actor, cancellationToken);
            return true;
        });

    [HttpPut("connection")]
    public Task<ActionResult<ProgrammeSetupDto>> SetConnection(Guid programId, [FromBody] SetConnectionRequest request, CancellationToken cancellationToken)
        => RunAsync(() => setup.SetConnectionAsync(programId, request.WorksOffline, Actor, cancellationToken));

    [HttpPost("finish")]
    public Task<ActionResult<ProgrammeSetupDto>> Finish(Guid programId, [FromBody] FinishSetupRequest request, CancellationToken cancellationToken)
        => RunAsync(() => setup.FinishAsync(programId, request.Start, Actor, cancellationToken));

    [HttpGet("copy")]
    public Task<ActionResult<ProgrammeSetupDto>> GetCopy(Guid programId, CancellationToken cancellationToken)
        => RunAsync(() => setup.GetCopyAsync(programId, cancellationToken));

    [HttpPost("copy")]
    public Task<ActionResult<ProgrammeSetupDto>> Copy(Guid programId, [FromBody] CopyProgrammeRequest request, CancellationToken cancellationToken)
        => RunAsync(() => setup.CopyAsync(programId, request, Actor, cancellationToken));

    private async Task<ActionResult<T>> RunAsync<T>(Func<Task<T>> action)
    {
        try
        {
            return Ok(await action());
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

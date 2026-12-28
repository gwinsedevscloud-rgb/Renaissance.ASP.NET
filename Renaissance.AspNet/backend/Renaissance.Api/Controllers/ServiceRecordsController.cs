using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renaissance.Application.Common;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>Records of the service points described in <see cref="ServiceForms"/>. Access follows the service point in the address.</summary>
[ApiController]
[Route("api/service-records/{module}")]
[Authorize]
public class ServiceRecordsController(IServiceRecordService records, IUserModuleAccessService access) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> GetRecent(AppModule module, CancellationToken cancellationToken)
        => RunAsync(module, async () => Ok(await records.GetRecentAsync(module, 50, cancellationToken)), cancellationToken);

    [HttpGet("{id:guid}")]
    public Task<IActionResult> GetById(AppModule module, Guid id, CancellationToken cancellationToken)
        => RunAsync(module, async () => await records.GetByIdAsync(module, id, cancellationToken) is { } record ? Ok(record) : NotFound(), cancellationToken);

    [HttpPost]
    public Task<IActionResult> Create(AppModule module, [FromBody] ServiceRecord record, CancellationToken cancellationToken)
        => RunAsync(module, async () =>
        {
            record.Module = module;
            return Ok(await records.CreateAsync(record, cancellationToken));
        }, cancellationToken);

    [HttpPut("{id:guid}")]
    public Task<IActionResult> Update(AppModule module, Guid id, [FromBody] ServiceRecord record, CancellationToken cancellationToken)
        => RunAsync(module, async () => await records.UpdateAsync(module, id, record, cancellationToken) is { } saved ? Ok(saved) : NotFound(), cancellationToken);

    [HttpDelete("{id:guid}")]
    public Task<IActionResult> Delete(AppModule module, Guid id, CancellationToken cancellationToken)
        => RunAsync(module, async () => await records.DeleteAsync(module, id, cancellationToken) ? NoContent() : NotFound(), cancellationToken);

    private async Task<IActionResult> RunAsync(AppModule module, Func<Task<IActionResult>> action, CancellationToken cancellationToken)
    {
        if (ServiceForms.Find(module.ToString()) is null)
        {
            return NotFound();
        }

        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier) ?? User.FindFirstValue("sub");
        if (!Guid.TryParse(raw, out var userId) || !await access.HasModuleAccessAsync(userId, module, cancellationToken))
        {
            return Forbid();
        }

        try
        {
            return await action();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }
}

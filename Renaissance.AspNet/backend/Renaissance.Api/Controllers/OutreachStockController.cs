using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

[ApiController]
[Route("api/stock")]
[Authorize]
public class OutreachStockController : ControllerBase
{
    private readonly IOutreachStockService _stock;

    public OutreachStockController(IOutreachStockService stock) => _stock = stock;

    private string Actor => User.Identity?.Name ?? "admin";

    /// <summary>What can be given out now, for the screens that dispense.</summary>
    [HttpGet("levels")]
    public async Task<ActionResult<List<StockItemDto>>> Levels([FromQuery] Guid? patientId, [FromQuery] Guid? programId, CancellationToken cancellationToken)
        => Ok(await _stock.GetLevelsAsync(patientId, programId, cancellationToken));

    [HttpGet("alerts")]
    public async Task<ActionResult<List<StockItemDto>>> Alerts(CancellationToken cancellationToken)
        => Ok(await _stock.GetAlertsAsync(cancellationToken));

    [HttpGet("programs/{programId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<List<StockItemDto>>> List(Guid programId, CancellationToken cancellationToken)
        => Run(() => _stock.GetProgramStockAsync(programId, cancellationToken));

    /// <summary>Planned and given-out numbers for each day of the outreach.</summary>
    [HttpGet("programs/{programId:guid}/daily")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<DailyStockDto>> Daily(Guid programId, CancellationToken cancellationToken)
        => Run(() => _stock.GetDailyAsync(programId, cancellationToken));

    [HttpPost("programs/{programId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<StockItemDto>> Add(Guid programId, [FromBody] SaveStockItemRequest request,
        CancellationToken cancellationToken)
        => Run(() => _stock.AddAsync(programId, request, Actor, cancellationToken));

    [HttpPut("items/{itemId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<StockItemDto>> Update(Guid itemId, [FromBody] SaveStockItemRequest request,
        CancellationToken cancellationToken)
        => Run(() => _stock.UpdateAsync(itemId, request, Actor, cancellationToken));

    [HttpPost("items/{itemId:guid}/receive")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<StockItemDto>> Receive(Guid itemId, [FromBody] ReceiveStockRequest request,
        CancellationToken cancellationToken)
        => Run(() => _stock.ReceiveAsync(itemId, request.Quantity, request.Days, Actor, cancellationToken));

    [HttpDelete("items/{itemId:guid}")]
    [RequireModule(AppModule.Administration)]
    public async Task<IActionResult> Remove(Guid itemId, CancellationToken cancellationToken)
    {
        try
        {
            await _stock.RemoveAsync(itemId, Actor, cancellationToken);
            return NoContent();
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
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

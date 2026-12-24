using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

[ApiController]
[Route("api/performance")]
[RequireModule(AppModule.Administration)]
public class PerformanceController : ControllerBase
{
    private readonly IPerformanceService _performance;

    public PerformanceController(IPerformanceService performance) => _performance = performance;

    [HttpGet]
    public async Task<IActionResult> Get(
        [FromQuery] Guid? careProgramId, [FromQuery] DateTimeOffset? from, [FromQuery] DateTimeOffset? to, CancellationToken cancellationToken)
        => Ok(await _performance.GetAsync(careProgramId, from?.UtcDateTime, to?.UtcDateTime, cancellationToken));
}
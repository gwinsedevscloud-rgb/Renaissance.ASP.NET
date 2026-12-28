using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

/// <summary>The medicines each programme works with. Administrators keep the list; staff can only choose from it.</summary>
[ApiController]
[Route("api/drug-list")]
public class DrugListController(IDrugListService drugs) : ControllerBase
{
    private string Actor => User.Identity?.Name ?? "admin";

    [HttpGet("for-patient/{patientId:guid}")]
    [RequirePatientAccess]
    public async Task<ActionResult<List<ListedDrug>>> ForPatient(Guid patientId, CancellationToken cancellationToken)
        => Ok(await drugs.GetForPatientAsync(patientId, cancellationToken));

    [HttpGet("programs/{programId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<List<ProgramDrugDto>>> List(Guid programId, CancellationToken cancellationToken)
        => RunAsync(() => drugs.GetForEditingAsync(programId, Actor, cancellationToken));

    [HttpPost("programs/{programId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<ProgramDrugDto>> Add(Guid programId, [FromBody] SaveProgramDrugRequest request, CancellationToken cancellationToken)
        => RunAsync(() => drugs.AddAsync(programId, request, Actor, cancellationToken));

    [HttpPut("{drugId:guid}")]
    [RequireModule(AppModule.Administration)]
    public Task<ActionResult<ProgramDrugDto>> Update(Guid drugId, [FromBody] SaveProgramDrugRequest request, CancellationToken cancellationToken)
        => RunAsync(() => drugs.UpdateAsync(drugId, request, Actor, cancellationToken));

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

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
public class DrugListController(IDrugListService drugs, IDrugListFile reader) : ControllerBase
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

    [HttpGet("example")]
    [RequireModule(AppModule.Administration)]
    public IActionResult Example([FromQuery] bool withQuantities)
        => File(reader.Example(withQuantities), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "drug-list-example.xlsx");

    /// <summary>The rows of an Excel drug list, for a page that lets the user finish them. Nothing is saved.</summary>
    [HttpPost("read")]
    [RequireModule(AppModule.Administration)]
    [RequestSizeLimit(5 * 1024 * 1024 + 64 * 1024)]
    public Task<ActionResult<List<DrugFileRow>>> Read(IFormFile file, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            return reader.Read(buffer);
        });

    /// <summary>Reads an Excel drug list. Tells what would change, and only changes it with save=true.</summary>
    [HttpPost("programs/{programId:guid}/import")]
    [RequireModule(AppModule.Administration)]
    [RequestSizeLimit(5 * 1024 * 1024 + 64 * 1024)]
    public Task<ActionResult<List<DrugImportLine>>> Import(Guid programId, IFormFile file, [FromQuery] bool save, CancellationToken cancellationToken)
        => RunAsync(async () =>
        {
            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, cancellationToken);
            buffer.Position = 0;
            return await drugs.ImportAsync(programId, reader.Read(buffer), save, Actor, cancellationToken);
        });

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

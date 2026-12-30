using Microsoft.AspNetCore.Mvc;
using Renaissance.Api.Authorization;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Controllers;

[ApiController]
[Route("api/patients")]
public class PatientsController : ControllerBase
{
    private readonly IPatientService _patients;

    public PatientsController(IPatientService patients)
    {
        _patients = patients;
    }

    [HttpGet]
    [RequirePatientAccess]
    public async Task<ActionResult<List<PatientListItemDto>>> GetAll(
        [FromQuery] string? q,
        CancellationToken cancellationToken,
        [FromQuery] bool history = true)
    {
        var patients = await _patients.GetAllAsync(q, history, cancellationToken);
        return Ok(patients);
    }

    [HttpGet("{id:guid}")]
    [RequirePatientAccess]
    public async Task<ActionResult<Patient>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var patient = await _patients.GetByIdAsync(id, cancellationToken);
        return patient is null ? NotFound() : Ok(patient);
    }

    /// <summary>Vitals and laboratory results, for those who treat the patient or may open the whole record.</summary>
    [HttpGet("{id:guid}/checks")]
    [RequireAnyModule(AppModule.Consultations, AppModule.Pharmacy, AppModule.ClientDashboard)]
    public async Task<ActionResult<PatientChecksDto>> GetChecks(
        Guid id, [FromServices] IPatientChecksService checks, CancellationToken cancellationToken)
        => await checks.GetAsync(id, cancellationToken) is { } found ? Ok(found) : NotFound();

    [HttpGet("next-client-number")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<string>> PeekNextClientNumber(CancellationToken cancellationToken)
    {
        var clientNumber = await _patients.PeekNextClientNumberAsync(cancellationToken);
        return Ok(clientNumber);
    }

    [HttpPost]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<Patient>> Create(
        [FromBody] Patient patient,
        [FromQuery] Guid[] notSameAs,
        CancellationToken cancellationToken)
    {
        try
        {
            var created = await _patients.CreateAsync(patient, notSameAs, cancellationToken);
            return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
        }
        catch (PossibleDuplicateException ex)
        {
            return UnprocessableEntity(new PossibleDuplicateDto { Message = ex.Message, Matches = ex.Matches });
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpPut("{id:guid}")]
    [RequireModule(AppModule.Clients)]
    public async Task<ActionResult<Patient>> Update(Guid id, [FromBody] Patient incoming, CancellationToken cancellationToken)
    {
        try
        {
            var patient = await _patients.UpdateAsync(id, incoming, cancellationToken);
            return patient is null ? NotFound() : Ok(patient);
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    [HttpDelete("{id:guid}")]
    [RequireModule(AppModule.Clients)]
    public async Task<IActionResult> Delete(Guid id, CancellationToken cancellationToken)
    {
        var deleted = await _patients.DeleteAsync(id, cancellationToken);
        return deleted ? NoContent() : NotFound();
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Renaissance.Api.Authorization;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Services;

namespace Renaissance.Api.Controllers;

/// <summary>The form people fill in after an outreach. Anybody with the link may use it, without signing in.</summary>
[ApiController]
[Route("api/feedback-form/{token:length(12)}")]
[AllowAnonymous]
[EnableRateLimiting("feedback")]
[RequestSizeLimit(64 * 1024)]
public class FeedbackFormController(IFeedbackService feedback) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<PublicFeedbackDto>> Open(string token, CancellationToken cancellationToken)
        => await feedback.OpenAsync(token, cancellationToken) is { } form ? Ok(form) : NotFound();

    [HttpPost]
    public async Task<ActionResult<SendFeedbackResult>> Send(string token, [FromBody] SendFeedbackRequest request, CancellationToken cancellationToken)
        => await feedback.SendAsync(token, request, cancellationToken) is { } result ? Ok(result) : NotFound();
}

/// <summary>Sending the form and reading the results: administrators and M&amp;E officers of MedReach.</summary>
[ApiController]
[Route("api/feedback")]
[RequireModule(AppModule.Administration)]
public class FeedbackController(IFeedbackService feedback) : ControllerBase
{
    private string Actor => User.Identity?.Name ?? "admin";

    [HttpGet("outreaches")]
    public async Task<ActionResult<List<FeedbackOutreachDto>>> Outreaches(CancellationToken cancellationToken)
        => Found(await feedback.GetOutreachesAsync(cancellationToken));

    [HttpGet("results")]
    public async Task<ActionResult<FeedbackResultsDto>> Results([FromQuery] Guid? careProgramId, CancellationToken cancellationToken)
        => Found(await feedback.GetResultsAsync(careProgramId, cancellationToken));

    [HttpGet("results/excel")]
    public async Task<IActionResult> Excel([FromQuery] Guid? careProgramId, CancellationToken cancellationToken)
    {
        if (await feedback.GetResultsAsync(careProgramId, cancellationToken) is not { } results
            || await feedback.GetAnswersAsync(careProgramId, cancellationToken) is not { } answers)
        {
            return NotFound();
        }

        var name = careProgramId is null
            ? "All outreaches"
            : (await feedback.GetOutreachesAsync(cancellationToken))?.FirstOrDefault(o => o.Id == careProgramId)?.Name ?? "Outreach";
        return File(FeedbackWorkbook.Build(name, results, answers), "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    [HttpGet("{careProgramId:guid}")]
    public async Task<ActionResult<FeedbackLinkDto>> Link(Guid careProgramId, CancellationToken cancellationToken)
        => Found(await feedback.GetLinkAsync(careProgramId, cancellationToken));

    [HttpPut("{careProgramId:guid}/open")]
    public async Task<ActionResult<FeedbackLinkDto>> SetOpen(Guid careProgramId, [FromQuery] bool open, CancellationToken cancellationToken)
        => Found(await feedback.SetOpenAsync(careProgramId, open, Actor, cancellationToken));

    [HttpGet("{careProgramId:guid}/patients")]
    public async Task<ActionResult<FeedbackPatientsDto>> Patients(
        Guid careProgramId, [FromQuery] string? search, [FromQuery] bool all, [FromQuery] int page = 1, CancellationToken cancellationToken = default)
        => Found(await feedback.GetPatientsAsync(careProgramId, search, all, page, cancellationToken));

    [HttpGet("{careProgramId:guid}/phones")]
    public async Task<ActionResult<FeedbackPhonesDto>> Phones(Guid careProgramId, CancellationToken cancellationToken)
        => Found(await feedback.GetPhonesAsync(careProgramId, cancellationToken));

    [HttpPost("{careProgramId:guid}/sent/{patientId:guid}")]
    public async Task<IActionResult> MarkSent(Guid careProgramId, Guid patientId, CancellationToken cancellationToken)
        => await feedback.MarkSentAsync(careProgramId, patientId, Actor, cancellationToken) ? NoContent() : NotFound();

    [HttpPost("{careProgramId:guid}/sent")]
    public async Task<IActionResult> MarkAllSent(Guid careProgramId, [FromQuery] DateTime asOf, CancellationToken cancellationToken)
        => await feedback.MarkAllSentAsync(careProgramId, asOf, Actor, cancellationToken) is { } count ? Ok(count) : NotFound();

    [HttpPost("{careProgramId:guid}/email")]
    public async Task<ActionResult<FeedbackEmailResult>> Email(Guid careProgramId, [FromBody] FeedbackEmailRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return Found(await feedback.EmailAsync(careProgramId, request.Addresses ?? [], cancellationToken));
        }
        catch (InvalidOperationException ex)
        {
            return BadRequest(ex.Message);
        }
    }

    private ActionResult<T> Found<T>(T? value) where T : class => value is null ? NotFound() : Ok(value);
}

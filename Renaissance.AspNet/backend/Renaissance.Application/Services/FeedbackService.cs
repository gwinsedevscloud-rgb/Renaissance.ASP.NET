using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

public interface IFeedbackService
{
    /// <summary>For anybody with the link. Null when there is no such form.</summary>
    Task<PublicFeedbackDto?> OpenAsync(string token, CancellationToken cancellationToken = default);

    /// <summary>For anybody with the link. Null when there is no such form.</summary>
    Task<SendFeedbackResult?> SendAsync(string token, SendFeedbackRequest request, CancellationToken cancellationToken = default);

    /// <summary>MedReach only: null for other organizations.</summary>
    Task<List<FeedbackOutreachDto>?> GetOutreachesAsync(CancellationToken cancellationToken = default);
    Task<FeedbackLinkDto?> GetLinkAsync(Guid careProgramId, CancellationToken cancellationToken = default);
    Task<FeedbackLinkDto?> SetOpenAsync(Guid careProgramId, bool open, string actor, CancellationToken cancellationToken = default);
    Task<FeedbackPatientsDto?> GetPatientsAsync(Guid careProgramId, string? search, bool all, int page, CancellationToken cancellationToken = default);
    Task<FeedbackPhonesDto?> GetPhonesAsync(Guid careProgramId, CancellationToken cancellationToken = default);
    Task<bool> MarkSentAsync(Guid careProgramId, Guid patientId, string actor, CancellationToken cancellationToken = default);
    Task<int?> MarkAllSentAsync(Guid careProgramId, DateTime asOf, string actor, CancellationToken cancellationToken = default);
    Task<FeedbackEmailResult?> EmailAsync(Guid careProgramId, IReadOnlyList<string> addresses, CancellationToken cancellationToken = default);

    /// <summary>One outreach, or all of them together when none is given.</summary>
    Task<FeedbackResultsDto?> GetResultsAsync(Guid? careProgramId, CancellationToken cancellationToken = default);
    Task<List<FeedbackAnswerRow>?> GetAnswersAsync(Guid? careProgramId, CancellationToken cancellationToken = default);
}

public sealed record FeedbackAnswerRow(string Outreach, DateTime At, string? PatientNumber, Dictionary<string, string> Answers);

public class FeedbackService(IApplicationDbContext db, ITenantContext tenant, IEmailSender email) : IFeedbackService
{
    public const int PageSize = 25;
    public const int MaxEmails = 20;
    private const int NewestComments = 100;

    private bool Applies => tenant.TenantId == Tenant.DefaultTenantId;

    // Side activities belong to a HIM or VF+ outreach, whose form covers them. A draft has had no patients yet.
    private IQueryable<CareProgram> Outreaches => db.CarePrograms.AsNoTracking()
        .Where(p => !p.Archived && p.ProgramType != CareProgramType.Secondary && p.Status != CareProgramStatus.Draft);

    // ----- For anybody with the link. Nobody is signed in, so the organization is checked here instead of by the filters. -----

    private Task<FeedbackLink?> FindAsync(string token, CancellationToken cancellationToken)
        => db.FeedbackLinks.IgnoreQueryFilters().AsNoTracking().Include(l => l.CareProgram)
            .FirstOrDefaultAsync(l => l.Token == token && !l.CareProgram!.Archived && l.CareProgram.TenantId == Tenant.DefaultTenantId, cancellationToken);

    public async Task<PublicFeedbackDto?> OpenAsync(string token, CancellationToken cancellationToken = default)
        => await FindAsync(token, cancellationToken) is { CareProgram: { } program } link
            ? new PublicFeedbackDto(program.Name, program.TargetCommunity, program.StartDate, program.EndDate, link.IsOpen)
            : null;

    public async Task<SendFeedbackResult?> SendAsync(string token, SendFeedbackRequest request, CancellationToken cancellationToken = default)
    {
        if (await FindAsync(token, cancellationToken) is not { } link)
        {
            return null;
        }

        var responses = db.FeedbackResponses.IgnoreQueryFilters().AsNoTracking();
        if (request.Id != Guid.Empty && await responses.AnyAsync(r => r.Id == request.Id, cancellationToken))
        {
            return new("sent", []);
        }

        if (!link.IsOpen)
        {
            return new("closed", []);
        }

        var (answers, missing) = FeedbackQuestions.Clean(request.Answers);
        if (missing.Count > 0)
        {
            return new("incomplete", missing);
        }

        var number = request.PatientNumber?.Trim().ToUpperInvariant();
        number = string.IsNullOrEmpty(number) ? null : number[..Math.Min(number.Length, FeedbackQuestions.MaxNumber)];
        if (number is not null && await responses.AnyAsync(r => r.CareProgramId == link.CareProgramId && r.PatientNumber == number, cancellationToken))
        {
            return new("already", []);
        }

        var response = new FeedbackResponse
        {
            Id = request.Id == Guid.Empty ? Guid.NewGuid() : request.Id,
            CareProgramId = link.CareProgramId,
            PatientNumber = number,
            Answers = answers,
            CreatedAtUtc = DateTime.UtcNow
        };
        db.FeedbackResponses.Add(response);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Tapped twice: the other one was saved first.
            if (!await responses.AnyAsync(r => r.Id == response.Id, cancellationToken))
            {
                throw;
            }
        }

        return new("sent", []);
    }

    // ----- For administrators and M&E officers -----

    public async Task<List<FeedbackOutreachDto>?> GetOutreachesAsync(CancellationToken cancellationToken = default)
    {
        if (!Applies)
        {
            return null;
        }

        var programs = await Outreaches.OrderByDescending(p => p.StartDate).ThenBy(p => p.Name)
            .Select(p => new
            {
                p.Id, p.Name, p.ProgramType, p.Status, p.TargetCommunity, p.StartDate, p.EndDate,
                Responses = db.FeedbackResponses.Count(r => r.CareProgramId == p.Id)
            })
            .ToListAsync(cancellationToken);
        return programs
            .Select(p => new FeedbackOutreachDto(
                p.Id, p.Name, p.ProgramType == CareProgramType.VisionFirstPlus ? "Vision First Plus (VF+)" : "Health-in-Motion (HIM)",
                p.Status == CareProgramStatus.Ended, p.TargetCommunity, p.StartDate, p.EndDate, p.Responses))
            .ToList();
    }

    public async Task<FeedbackLinkDto?> GetLinkAsync(Guid careProgramId, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is not { } program)
        {
            return null;
        }

        var link = await EnsureLinkAsync(careProgramId, cancellationToken);
        var responses = await db.FeedbackResponses.CountAsync(r => r.CareProgramId == careProgramId, cancellationToken);
        var sent = await db.FeedbackInvites.CountAsync(i => i.CareProgramId == careProgramId, cancellationToken);
        var waiting = await Waiting(careProgramId).Select(p => p.PhoneNumber).ToListAsync(cancellationToken);
        return new(careProgramId, program.Name, link.Token, link.IsOpen, email.IsSetUp && email.SignInUrl.Length > 0,
            await Patients(careProgramId).CountAsync(cancellationToken), sent, responses,
            waiting.Count(p => FeedbackQuestions.PhoneFor(p) is not null));
    }

    public async Task<FeedbackLinkDto?> SetOpenAsync(Guid careProgramId, bool open, string actor, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is null)
        {
            return null;
        }

        await EnsureLinkAsync(careProgramId, cancellationToken);
        var link = await db.FeedbackLinks.FirstAsync(l => l.CareProgramId == careProgramId, cancellationToken);
        link.IsOpen = open;
        link.UpdatedBy = actor;
        await db.SaveChangesAsync(cancellationToken);
        return await GetLinkAsync(careProgramId, cancellationToken);
    }

    public async Task<FeedbackPatientsDto?> GetPatientsAsync(
        Guid careProgramId, string? search, bool all, int page, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is null)
        {
            return null;
        }

        var patients = all ? Patients(careProgramId) : Waiting(careProgramId);
        if (search?.Trim() is { Length: > 0 } text)
        {
            patients = patients.Where(p => p.FullName.Contains(text) || p.ClientNumber.Contains(text) || p.PhoneNumber!.Contains(text));
        }

        var total = await patients.CountAsync(cancellationToken);
        var rows = await patients.OrderBy(p => p.FullName).ThenBy(p => p.ClientNumber)
            .Skip(Math.Max(0, page - 1) * PageSize).Take(PageSize)
            .Select(p => new
            {
                p.Id, p.ClientNumber, p.FullName, p.PhoneNumber,
                Sent = db.FeedbackInvites.Any(i => i.CareProgramId == careProgramId && i.PatientId == p.Id),
                Answered = db.FeedbackResponses.Any(r => r.CareProgramId == careProgramId && r.PatientNumber == p.ClientNumber)
            })
            .ToListAsync(cancellationToken);
        return new(total, rows
            .Select(p => new FeedbackPatientDto(p.Id, p.ClientNumber, p.FullName, FeedbackQuestions.PhoneFor(p.PhoneNumber), p.Sent, p.Answered))
            .ToList());
    }

    public async Task<FeedbackPhonesDto?> GetPhonesAsync(Guid careProgramId, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is null)
        {
            return null;
        }

        var now = DateTime.UtcNow;
        var phones = await Waiting(careProgramId).OrderBy(p => p.FullName).Select(p => p.PhoneNumber).ToListAsync(cancellationToken);
        return new(now, phones.Select(FeedbackQuestions.PhoneFor).OfType<string>().Distinct().ToList());
    }

    public async Task<bool> MarkSentAsync(Guid careProgramId, Guid patientId, string actor, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is null
            || !await Patients(careProgramId).AnyAsync(p => p.Id == patientId, cancellationToken))
        {
            return false;
        }

        if (!await db.FeedbackInvites.AnyAsync(i => i.CareProgramId == careProgramId && i.PatientId == patientId, cancellationToken))
        {
            db.FeedbackInvites.Add(new FeedbackInvite { CareProgramId = careProgramId, PatientId = patientId, SentAtUtc = DateTime.UtcNow, SentBy = actor });
            await db.SaveChangesAsync(cancellationToken);
        }

        return true;
    }

    /// <summary>After the numbers were copied: everybody who was on that list. People registered since then stay waiting.</summary>
    public async Task<int?> MarkAllSentAsync(Guid careProgramId, DateTime asOf, string actor, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is null)
        {
            return null;
        }

        var until = asOf.ToUniversalTime();
        var waiting = await Waiting(careProgramId).Where(p => p.CreatedDate == null || p.CreatedDate <= until)
            .Select(p => new { p.Id, p.PhoneNumber }).ToListAsync(cancellationToken);
        var now = DateTime.UtcNow;
        var invites = waiting.Where(p => FeedbackQuestions.PhoneFor(p.PhoneNumber) is not null)
            .Select(p => new FeedbackInvite { CareProgramId = careProgramId, PatientId = p.Id, SentAtUtc = now, SentBy = actor }).ToList();
        db.FeedbackInvites.AddRange(invites);
        await db.SaveChangesAsync(cancellationToken);
        return invites.Count;
    }

    public async Task<FeedbackEmailResult?> EmailAsync(Guid careProgramId, IReadOnlyList<string> addresses, CancellationToken cancellationToken = default)
    {
        if (await ProgramAsync(careProgramId, cancellationToken) is not { } program)
        {
            return null;
        }

        if (!email.IsSetUp || email.SignInUrl.Length == 0)
        {
            throw new InvalidOperationException("Email has not been set up on this server yet.");
        }

        var people = addresses.Select(StaffEmailService.Tidy).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (people.Count is 0 or > MaxEmails)
        {
            throw new InvalidOperationException(people.Count == 0 ? "Type at least one email address." : $"Send to at most {MaxEmails} addresses at a time.");
        }

        var link = await EnsureLinkAsync(careProgramId, cancellationToken);
        if (!link.IsOpen)
        {
            throw new InvalidOperationException("This form is closed. Open it first.");
        }

        var problems = new List<string>();
        foreach (var address in people)
        {
            if (await email.SendAsync(StaffEmailService.FeedbackRequest(address, program.Name, $"{email.SignInUrl}/feedback/{link.Token}"), cancellationToken) is { } problem)
            {
                problems.Add($"{address}: {problem}");
            }
        }

        return new(people.Count - problems.Count, problems);
    }

    public async Task<List<FeedbackAnswerRow>?> GetAnswersAsync(Guid? careProgramId, CancellationToken cancellationToken = default)
    {
        if (!Applies || (careProgramId is { } id && await ProgramAsync(id, cancellationToken) is null))
        {
            return null;
        }

        var rows = await db.FeedbackResponses.AsNoTracking()
            .Where(r => !r.CareProgram!.Archived && (careProgramId == null || r.CareProgramId == careProgramId))
            .OrderByDescending(r => r.CreatedAtUtc)
            .Select(r => new { r.CareProgram!.Name, r.CreatedAtUtc, r.PatientNumber, r.Answers })
            .ToListAsync(cancellationToken);
        return rows.Select(r => new FeedbackAnswerRow(r.Name, DateTime.SpecifyKind(r.CreatedAtUtc, DateTimeKind.Utc), r.PatientNumber, r.Answers)).ToList();
    }

    public async Task<FeedbackResultsDto?> GetResultsAsync(Guid? careProgramId, CancellationToken cancellationToken = default)
    {
        if (await GetAnswersAsync(careProgramId, cancellationToken) is not { } rows)
        {
            return null;
        }

        var outreaches = Outreaches;
        var registered = careProgramId is { } id
            ? await Patients(id).CountAsync(cancellationToken)
            : await db.Patients.CountAsync(p => !p.Archived && outreaches.Any(o => o.Id == p.CareProgramId), cancellationToken);
        var answers = rows.Select(r => r.Answers).ToList();
        var comments = FeedbackQuestions.Sections.SelectMany(s => s.Questions.Where(q => q.Kind == FeedbackKind.Text).Select(q =>
        {
            var written = rows.Where(r => r.Answers.ContainsKey(q.Key)).ToList();
            return new FeedbackCommentsDto(s.Letter + q.Number, q.Label, written.Count,
                written.Take(NewestComments).Select(r => new FeedbackCommentDto(r.Answers[q.Key], r.At, r.Outreach)).ToList());
        })).ToList();
        return new(rows.Count, registered, rows.Count == 0 ? null : rows[0].At, FeedbackScores.Kpis(answers), FeedbackScores.Questions(answers), comments);
    }

    private async Task<CareProgram?> ProgramAsync(Guid id, CancellationToken cancellationToken)
        => Applies ? await Outreaches.FirstOrDefaultAsync(p => p.Id == id, cancellationToken) : null;

    private IQueryable<Patient> Patients(Guid careProgramId)
        => db.Patients.AsNoTracking().Where(p => !p.Archived && p.CareProgramId == careProgramId);

    /// <summary>People with a phone number who have not been sent the form and have not answered it.</summary>
    private IQueryable<Patient> Waiting(Guid careProgramId)
        => Patients(careProgramId).Where(p => p.PhoneNumber != null && p.PhoneNumber != ""
            && !db.FeedbackInvites.Any(i => i.CareProgramId == careProgramId && i.PatientId == p.Id)
            && !db.FeedbackResponses.Any(r => r.CareProgramId == careProgramId && r.PatientNumber == p.ClientNumber));

    private async Task<FeedbackLink> EnsureLinkAsync(Guid careProgramId, CancellationToken cancellationToken)
    {
        var links = db.FeedbackLinks.AsNoTracking().Where(l => l.CareProgramId == careProgramId);
        if (await links.FirstOrDefaultAsync(cancellationToken) is { } link)
        {
            return link;
        }

        // Twelve letters and digits that cannot be mistaken for each other when read from paper.
        link = new FeedbackLink
        {
            CareProgramId = careProgramId,
            Token = RandomNumberGenerator.GetString("abcdefghjkmnpqrstuvwxyz23456789", 12),
            CreatedAtUtc = DateTime.UtcNow
        };
        db.FeedbackLinks.Add(link);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return link;
        }
        catch (DbUpdateException)
        {
            // Two people opened it at the same moment: use the one that was saved.
            return await links.FirstOrDefaultAsync(cancellationToken) ?? throw new InvalidOperationException("The link could not be made. Please try again.");
        }
    }
}

using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Api.Services;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Api.Middleware;

/// <summary>
/// Loads the signed-in user's outreaches before the request runs, so data queries can be limited to them.
/// Read fresh on every request: removing someone from an outreach takes effect immediately.
/// Also stops everything except signing in while the user still has to change their password.
/// </summary>
public class OutreachAccessMiddleware
{
    /// <summary>Sent by the web app with patient and queue requests: the programme the user is working on.</summary>
    public const string ProgrammeHeader = "X-Programme-Id";

    private readonly RequestDelegate _next;

    public OutreachAccessMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, RenaissanceDbContext db)
    {
        var raw = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (context.User.Identity?.IsAuthenticated == true && Guid.TryParse(raw, out var userId))
        {
            var user = await db.Users.AsNoTracking()
                .Include(u => u.Role)
                .ThenInclude(r => r!.ModuleAccess)
                .Include(u => u.ModuleAccess)
                .AsSplitQuery()
                .FirstOrDefaultAsync(u => u.Id == userId, context.RequestAborted);

            if (user is not null && PasswordRules.MustChangeFirst(user)
                && !context.Request.Path.StartsWithSegments("/api/auth")
                && context.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is null)
            {
                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("Change your password first. Sign in again and choose a new one.", context.RequestAborted);
                return;
            }

            context.Items[typeof(OutreachAccess)] = await LoadAsync(db, user, context.RequestAborted);

            if (Guid.TryParse(context.Request.Headers[ProgrammeHeader], out var programmeId))
            {
                context.Items[HttpTenantContext.OtherProgrammesKey] =
                    await OtherProgrammesAsync(db, programmeId, context.RequestAborted);
            }
        }

        await _next(context);
    }

    /// <summary>
    /// Every other running HIM or VF+ outreach, and past ones of the other programme. Patients of ended outreaches
    /// of the chosen programme, and patients without an outreach, stay visible. The sets used here are already limited
    /// to the user's organization, so another organization's id finds nothing and hides nothing.
    /// </summary>
    private static async Task<IReadOnlyList<Guid>> OtherProgrammesAsync(RenaissanceDbContext db, Guid programmeId, CancellationToken cancellationToken)
    {
        var type = await db.CarePrograms.AsNoTracking()
            .Where(p => p.Id == programmeId && p.ProgramType != CareProgramType.Secondary)
            .Select(p => (CareProgramType?)p.ProgramType)
            .FirstOrDefaultAsync(cancellationToken);

        return type is null
            ? []
            : await db.CarePrograms.AsNoTracking()
                .Where(p => p.ProgramType != CareProgramType.Secondary
                    && p.Id != programmeId
                    && (p.ProgramType != type || p.Status == CareProgramStatus.Active))
                .Select(p => p.Id)
                .ToListAsync(cancellationToken);
    }

    private static async Task<OutreachAccess> LoadAsync(RenaissanceDbContext db, AppUser? user, CancellationToken cancellationToken)
    {
        if (user is null || !OutreachAccess.IsRestricted(user))
        {
            return OutreachAccess.Unrestricted;
        }

        var assigned = await db.CareProgramStaff.AsNoTracking()
            .Where(s => s.UserId == user.Id && !s.CareProgram!.Archived && s.CareProgram.TenantId == user.TenantId)
            .Select(s => new { s.CareProgramId, s.CareProgram!.LinkedClinicalModule })
            .ToListAsync(cancellationToken);

        var ids = assigned.Select(a => a.CareProgramId).ToList();
        var visible = ids.ToList();

        // A clinic outreach (dental, eye) treats patients referred from the full programmes, so its staff see them.
        if (assigned.Any(a => a.LinkedClinicalModule != null))
        {
            visible.AddRange(await db.CarePrograms.AsNoTracking()
                .Where(p => !p.Archived && p.TenantId == user.TenantId && p.ProgramType != CareProgramType.Secondary)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken));
        }

        return new OutreachAccess(true, ids, visible.Distinct().ToList());
    }
}

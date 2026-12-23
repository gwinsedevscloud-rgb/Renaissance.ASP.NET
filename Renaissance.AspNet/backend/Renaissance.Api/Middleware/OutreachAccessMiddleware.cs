using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Api.Middleware;

/// <summary>
/// Loads the signed-in user's outreaches before the request runs, so data queries can be limited to them.
/// Read fresh on every request: removing someone from an outreach takes effect immediately.
/// </summary>
public class OutreachAccessMiddleware
{
    private readonly RequestDelegate _next;

    public OutreachAccessMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, RenaissanceDbContext db)
    {
        var raw = context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("sub");
        if (context.User.Identity?.IsAuthenticated == true && Guid.TryParse(raw, out var userId))
        {
            context.Items[typeof(OutreachAccess)] = await LoadAsync(db, userId, context.RequestAborted);
        }

        await _next(context);
    }

    private static async Task<OutreachAccess> LoadAsync(RenaissanceDbContext db, Guid userId, CancellationToken cancellationToken)
    {
        var user = await db.Users.AsNoTracking()
            .Include(u => u.Role)
            .ThenInclude(r => r!.ModuleAccess)
            .Include(u => u.ModuleAccess)
            .AsSplitQuery()
            .FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);

        if (user is null || !OutreachAccess.IsRestricted(user))
        {
            return OutreachAccess.Unrestricted;
        }

        var assigned = await db.CareProgramStaff.AsNoTracking()
            .Where(s => s.UserId == userId && !s.CareProgram!.Archived && s.CareProgram.TenantId == user.TenantId)
            .Select(s => new { s.CareProgramId, s.CareProgram!.LinkedClinicalModule })
            .ToListAsync(cancellationToken);

        var ids = assigned.Select(a => a.CareProgramId).ToList();
        var visible = ids.ToList();

        // A clinic outreach (dental, eye) treats patients referred from the primary outreach, so its staff see them.
        if (assigned.Any(a => a.LinkedClinicalModule != null))
        {
            visible.AddRange(await db.CarePrograms.AsNoTracking()
                .Where(p => !p.Archived && p.TenantId == user.TenantId && p.ProgramType == CareProgramType.Primary)
                .Select(p => p.Id)
                .ToListAsync(cancellationToken));
        }

        return new OutreachAccess(true, ids, visible.Distinct().ToList());
    }
}

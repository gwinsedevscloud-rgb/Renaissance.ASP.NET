using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;
using Renaissance.Domain.Enums;

namespace Renaissance.Application.Services;

/// <summary>The outreaches an outreach computer works for on its Wi-Fi. Tablets match them with the code in a username.</summary>
public static class LanOutreaches
{
    /// <summary>
    /// The one this computer was started for. Without that, the running offline outreaches; online ones belong to the
    /// internet server, so they are only offered when no outreach was set to offline.
    /// </summary>
    public static async Task<List<string>> CodesAsync(IApplicationDbContext db, DeploymentOptions deployment, CancellationToken cancellationToken)
    {
        // Nobody is signed in, so the organization is named here instead of by the usual filter.
        var running = await db.CarePrograms.IgnoreQueryFilters().AsNoTracking()
            .Where(p => p.TenantId == Tenant.DefaultTenantId && !p.Archived && p.Status == CareProgramStatus.Active && p.ProgramType != CareProgramType.Secondary)
            .Select(p => new { p.OutreachCode, p.WorksOffline })
            .ToListAsync(cancellationToken);

        var only = deployment.OutreachCode.Trim();
        if (only.Length > 0)
        {
            return running.Where(p => p.OutreachCode.Equals(only, StringComparison.OrdinalIgnoreCase)).Select(p => p.OutreachCode).ToList();
        }

        var offline = running.Where(p => p.WorksOffline).ToList();
        return (offline.Count > 0 ? offline : running).Select(p => p.OutreachCode).Order().ToList();
    }
}

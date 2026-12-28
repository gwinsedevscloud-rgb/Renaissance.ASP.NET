using Microsoft.AspNetCore.SignalR;
using Renaissance.Api.Hubs;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Api.Middleware;

/// <summary>
/// After a request has finished saving, tells the organization's admin, consultation, pharmacy, laboratory and
/// clinic screens to refresh their stock warnings. The message carries no data; each screen asks for its own.
/// </summary>
public class StockAlertMiddleware
{
    private static readonly AppModule[] Audience =
    [
        AppModule.Administration, AppModule.Consultations, AppModule.Pharmacy, AppModule.Laboratory,
        AppModule.Dental, AppModule.Optometrists, AppModule.Ancillary
    ];

    private readonly RequestDelegate _next;

    public StockAlertMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, RenaissanceDbContext db, ITenantContext tenant,
        IHubContext<ReferralHub> hub, ILogger<StockAlertMiddleware> logger)
    {
        await _next(context);

        if (!db.StockChanged || tenant.TenantId is not Guid tenantId)
        {
            return;
        }

        try
        {
            var groups = Audience.Select(module => ReferralHub.ModuleGroup(tenantId, module)).ToList();
            await hub.Clients.Groups(groups).SendAsync("StockChanged", CancellationToken.None);
        }
        catch (Exception ex)
        {
            // The work is already saved; a missed warning refresh must not turn it into an error.
            logger.LogWarning(ex, "Could not send the stock warning refresh.");
        }
    }
}

using Microsoft.AspNetCore.SignalR;
using Renaissance.Api.Hubs;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Application.DTOs;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Services;

/// <summary>
/// Notifications carry patient names, so they are only ever sent to the acting user's organization.
/// </summary>
public class SignalRReferralNotifier : IReferralNotifier
{
    private readonly IHubContext<ReferralHub> _hub;
    private readonly ITenantContext _tenant;

    public SignalRReferralNotifier(IHubContext<ReferralHub> hub, ITenantContext tenant)
    {
        _hub = hub;
        _tenant = tenant;
    }

    public Task NotifyReferralCreatedAsync(ReferralNotificationDto notification, CancellationToken cancellationToken = default)
    {
        return _tenant.TenantId is Guid tenantId
            ? _hub.Clients
                .Group(ReferralHub.ModuleGroup(tenantId, notification.TargetModule))
                .SendAsync("ReferralCreated", notification, cancellationToken)
            : Task.CompletedTask;
    }

    public Task NotifyReferralUpdatedAsync(AppModule targetModule, CancellationToken cancellationToken = default)
    {
        return _tenant.TenantId is Guid tenantId
            ? _hub.Clients
                .Group(ReferralHub.ModuleGroup(tenantId, targetModule))
                .SendAsync("ReferralUpdated", targetModule.ToString(), cancellationToken)
            : Task.CompletedTask;
    }

    public Task NotifyModuleCountsChangedAsync(IReadOnlyList<ModuleReferralCountDto> counts, CancellationToken cancellationToken = default)
    {
        return _tenant.TenantId is Guid tenantId
            ? _hub.Clients
                .Group(ReferralHub.TenantGroup(tenantId))
                .SendAsync("ModuleCountsChanged", counts, cancellationToken)
            : Task.CompletedTask;
    }
}

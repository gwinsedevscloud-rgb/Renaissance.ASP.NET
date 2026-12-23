using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Renaissance.Api.Services;
using Renaissance.Application.Services;
using Renaissance.Domain.Enums;

namespace Renaissance.Api.Hubs;

[Authorize]
public class ReferralHub : Hub
{
    private readonly IUserModuleAccessService _moduleAccess;

    public ReferralHub(IUserModuleAccessService moduleAccess)
    {
        _moduleAccess = moduleAccess;
    }

    public static string TenantGroup(Guid tenantId) => $"tenant:{tenantId}";

    public static string ModuleGroup(Guid tenantId, AppModule module) => $"{TenantGroup(tenantId)}:module:{module}";

    public override async Task OnConnectedAsync()
    {
        if (GetTenantId() is Guid tenantId)
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, TenantGroup(tenantId));
        }

        await base.OnConnectedAsync();
    }

    public async Task JoinModule(AppModule module)
    {
        if (GetTenantId() is not Guid tenantId || !await CanJoinModuleAsync(module))
        {
            return;
        }

        await Groups.AddToGroupAsync(Context.ConnectionId, ModuleGroup(tenantId, module));
    }

    public async Task LeaveModule(AppModule module)
    {
        if (GetTenantId() is Guid tenantId)
        {
            await Groups.RemoveFromGroupAsync(Context.ConnectionId, ModuleGroup(tenantId, module));
        }
    }

    public async Task JoinModules(IEnumerable<AppModule> modules)
    {
        foreach (var module in modules.Distinct())
        {
            await JoinModule(module);
        }
    }

    private async Task<bool> CanJoinModuleAsync(AppModule module)
    {
        var userId = GetUserId();
        return userId.HasValue && await _moduleAccess.HasModuleAccessAsync(userId.Value, module);
    }

    private Guid? GetTenantId()
        => Guid.TryParse(Context.User?.FindFirstValue(HttpTenantContext.TenantIdClaim), out var id) ? id : null;

    private Guid? GetUserId()
    {
        var userIdValue = Context.User?.FindFirstValue(ClaimTypes.NameIdentifier)
                          ?? Context.User?.FindFirstValue("sub");
        return Guid.TryParse(userIdValue, out var userId) ? userId : null;
    }
}

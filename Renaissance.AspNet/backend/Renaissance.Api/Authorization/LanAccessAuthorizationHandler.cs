using Microsoft.AspNetCore.Authorization;

namespace Renaissance.Api.Authorization;

public sealed class LanAccessAuthorizationHandler : AuthorizationHandler<LanAccessRequirement>
{
    public const string HeaderName = "X-Lan-Access";

    protected override Task HandleRequirementAsync(
        AuthorizationHandlerContext context,
        LanAccessRequirement requirement)
    {
        // LAN settings are available to any signed-in administrator.
        // The separate LAN page password has been removed.
        if (context.User.Identity?.IsAuthenticated == true)
        {
            context.Succeed(requirement);
        }

        return Task.CompletedTask;
    }
}

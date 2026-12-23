using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Enums;
using Renaissance.Infrastructure.Persistence;

namespace Renaissance.Api.Authorization;

/// <summary>
/// A backup holds every organization's records. The platform admin may always use backups; an organization
/// administrator may only while theirs is the sole organization on the server.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class RequireBackupAccessAttribute : Attribute, IAsyncAuthorizationFilter
{
    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var user = context.HttpContext.User;
        if (user.Identity?.IsAuthenticated != true)
        {
            return; // The fallback policy answers 401.
        }

        var services = context.HttpContext.RequestServices;
        var isPlatformAdmin = services.GetRequiredService<ITenantContext>().IsPlatformAdmin;
        var module = isPlatformAdmin ? AppModule.Tenants : AppModule.Administration;

        var authorization = services.GetRequiredService<IAuthorizationService>();
        if (!(await authorization.AuthorizeAsync(user, $"Module:{module}")).Succeeded)
        {
            context.Result = new ForbidResult();
            return;
        }

        if (!isPlatformAdmin && await services.GetRequiredService<RenaissanceDbContext>().Tenants.CountAsync() > 1)
        {
            context.Result = new ObjectResult(
                "Backups contain every organization's records. Sign in with organization code 'platform' to use them.")
            {
                StatusCode = StatusCodes.Status403Forbidden
            };
        }
    }
}

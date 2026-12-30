using System.Security.Claims;
using Renaissance.Application.Services;
using Renaissance.Domain.Entities;

namespace Renaissance.Api.Services;

/// <summary>
/// On the outreach computer: sends what is waiting to the online website about every minute, whenever there is internet.
/// Records the online website refused are tried again every quarter of an hour, in case the reason was solved there.
/// </summary>
public sealed class CloudSender(IServiceScopeFactory scopes, IHttpContextAccessor accessor, ILogger<CloudSender> logger) : BackgroundService
{
    private static readonly TimeSpan Every = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan RetryRefusedEvery = TimeSpan.FromMinutes(15);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Every);
        var retried = DateTime.UtcNow;
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            var retry = DateTime.UtcNow - retried >= RetryRefusedEvery;
            try
            {
                await SendOnceAsync(scopes, accessor, retry, stoppingToken);
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Records could not be sent to the online website. Trying again soon.");
            }

            if (retry)
            {
                retried = DateTime.UtcNow;
            }
        }
    }

    /// <summary>Works as MedReach, so the rules that keep organizations apart hold here as they do for a signed-in person.</summary>
    public static async Task SendOnceAsync(IServiceScopeFactory scopes, IHttpContextAccessor accessor, bool retryRefused, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        accessor.HttpContext = new DefaultHttpContext
        {
            RequestServices = scope.ServiceProvider,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(HttpTenantContext.TenantIdClaim, Tenant.DefaultTenantId.ToString())], nameof(CloudSender)))
        };
        try
        {
            await scope.ServiceProvider.GetRequiredService<IFieldForwardService>().SendWaitingAsync(retryRefused, cancellationToken);
        }
        finally
        {
            accessor.HttpContext = null;
        }
    }
}

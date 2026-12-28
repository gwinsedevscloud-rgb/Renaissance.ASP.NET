using Renaissance.Application.Common;
using Renaissance.Application.Common.Interfaces;

namespace Renaissance.Api.Services;

public class HttpTenantContext : ITenantContext
{
    public const string TenantIdClaim = "tenant_id";
    public const string PlatformClaim = "platform";

    private readonly IHttpContextAccessor _http;

    public HttpTenantContext(IHttpContextAccessor http)
    {
        _http = http;
    }

    public Guid? TenantId
    {
        get
        {
            var raw = _http.HttpContext?.User?.FindFirst(TenantIdClaim)?.Value;
            return Guid.TryParse(raw, out var id) ? id : null;
        }
    }

    public bool IsPlatformAdmin
        => string.Equals(
            _http.HttpContext?.User?.FindFirst(PlatformClaim)?.Value,
            "true",
            StringComparison.OrdinalIgnoreCase);

    public bool IsolationRequired => _http.HttpContext is not null;

    public string? UserName => _http.HttpContext?.User?.Identity?.Name;

    /// <summary>Set by <c>OutreachAccessMiddleware</c> once the user is known.</summary>
    private OutreachAccess Outreach
        => _http.HttpContext?.Items[typeof(OutreachAccess)] as OutreachAccess ?? OutreachAccess.Unrestricted;

    public bool OutreachRestricted => Outreach.Restricted;

    public IReadOnlyList<Guid> AssignedProgramIds => Outreach.Assigned;

    public IReadOnlyList<Guid> VisibleProgramIds => Outreach.Visible;

    /// <summary>Key in <c>HttpContext.Items</c>, set by <c>OutreachAccessMiddleware</c>.</summary>
    public const string OtherProgrammesKey = "OtherProgrammeIds";

    public IReadOnlyList<Guid> OtherProgrammeIds
        => _http.HttpContext?.Items[OtherProgrammesKey] as IReadOnlyList<Guid> ?? [];

    public Guid RequireTenantId()
        => TenantId ?? throw new InvalidOperationException(
            "This action requires an organization context. Sign in with an organization code (not platform).");
}

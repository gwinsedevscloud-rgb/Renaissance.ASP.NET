namespace Renaissance.Web.Services;

/// <summary>The signed-in organization's logo, as an address an img can use.</summary>
public class BrandLogoService
{
    public const int MaxBytes = 1024 * 1024;

    private const string DefaultOrganizationCode = "medreach";
    private const string DefaultLogo = "images/brand/renaissance.webp";

    private readonly AuthStateService _auth;
    private readonly RenaissanceApiClient _api;
    private Guid? _loadedFor;
    private string? _uploaded;

    public BrandLogoService(AuthStateService auth, RenaissanceApiClient api)
    {
        _auth = auth;
        _api = api;
    }

    /// <summary>Null when the organization has no logo.</summary>
    public string? Url => _auth.User is { TenantId: { } id } user
        ? (id == _loadedFor ? _uploaded : null) ?? BuiltIn(user.OrganizationCode)
        : null;

    /// <summary>True when the logo was uploaded, so its shape is not known in advance.</summary>
    public bool IsUploaded => _uploaded is not null && _auth.User?.TenantId is { } id && id == _loadedFor;

    public event Action? Changed;

    /// <summary>The MedReach company comes with the Renaissance logo; an uploaded one replaces it.</summary>
    public static string? BuiltIn(string? organizationCode)
        => string.Equals(organizationCode, DefaultOrganizationCode, StringComparison.OrdinalIgnoreCase) ? DefaultLogo : null;

    public async Task LoadAsync(bool force = false)
    {
        if (_auth.User?.TenantId is not { } id || (id == _loadedFor && !force))
        {
            return;
        }

        try
        {
            _uploaded = await _api.GetLogoAsync();
            _loadedFor = id;
            Changed?.Invoke();
        }
        catch
        {
            // The name is shown instead; the next sign-in or page load tries again.
        }
    }
}

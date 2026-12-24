using System.Text.Json;
using Microsoft.JSInterop;

namespace MedReach.Field.Services;

/// <summary>The signed-in organization's logo. A small copy stays on the tablet so it also shows offline.</summary>
public sealed class BrandLogoService
{
    private const string LogoKey = "mr.field.logo";

    /// <summary>Tablet storage is shared with the outreach catalog, so a logo may not take much of it.</summary>
    private const int MaxStoredLength = 300_000;

    private readonly IJSRuntime _js;
    private readonly FieldApiClient _api;
    private readonly AuthSessionService _auth;
    private readonly ConnectivityService _connectivity;
    private StoredLogo? _logo;
    private string? _refreshedFor;
    private bool _busy;

    public BrandLogoService(IJSRuntime js, FieldApiClient api, AuthSessionService auth, ConnectivityService connectivity)
    {
        _js = js;
        _api = api;
        _auth = auth;
        _connectivity = connectivity;
    }

    private string? Organization => _auth.IsAuthenticated ? _auth.User?.OrganizationCode?.ToLowerInvariant() : null;

    /// <summary>Null when the organization has no logo. The MedReach company comes with the Renaissance one.</summary>
    public string? Url => Organization is not { } organization
        ? null
        : (_logo?.Organization == organization ? _logo.Url : null)
            ?? (organization == "medreach" ? "images/brand/renaissance.png" : null);

    public event Action? Changed;

    /// <summary>Shows the saved copy, then checks for a newer logo once per organization while online.</summary>
    public async Task LoadAsync()
    {
        if (_busy || Organization is not { } organization || _refreshedFor == organization)
        {
            return;
        }

        _busy = true;
        try
        {
            if (_logo is null && await _js.InvokeAsync<string?>("localStorage.getItem", LogoKey) is { Length: > 0 } saved)
            {
                _logo = JsonSerializer.Deserialize<StoredLogo>(saved, JsonOptions.Default);
                Changed?.Invoke();
            }

            if (!_connectivity.IsOnline)
            {
                return;
            }

            var latest = await _api.GetLogoAsync();
            if (Organization != organization)
            {
                return;
            }

            _refreshedFor = organization;
            if (latest is null)
            {
                _logo = null;
                await _js.InvokeVoidAsync("localStorage.removeItem", LogoKey);
            }
            else
            {
                _logo = new StoredLogo(organization, await _js.InvokeAsync<string>("medreachShrinkLogo", latest));
                if (_logo.Url.Length <= MaxStoredLength)
                {
                    await _js.InvokeVoidAsync("localStorage.setItem", LogoKey, JsonSerializer.Serialize(_logo, JsonOptions.Default));
                }
            }

            Changed?.Invoke();
        }
        catch
        {
            // Never stand in the way of capturing patients: keep what is shown and try again later.
        }
        finally
        {
            _busy = false;
        }
    }

    private sealed record StoredLogo(string Organization, string Url);
}

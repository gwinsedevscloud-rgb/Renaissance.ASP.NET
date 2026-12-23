using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.JSInterop;

namespace MedReach.Field.Services;

/// <summary>
/// Stores the LAN laptop API address on the tablet so Field can reconnect when the Wi‑Fi IP changes.
/// </summary>
public sealed class ServerConnectionService
{
    private const string StorageKey = "mr.field.apiBaseUrl";
    private readonly HttpClient _http;
    private readonly ApiAddressHandler _address;
    private readonly IJSRuntime _js;
    private readonly string _suggestedFromPageHost;
    private readonly string? _pinnedApiBase;

    /// <param name="pinnedApiBase">
    /// Absolute API URL baked into the build (for example the cloud build). When set, the LAN setup screen is skipped.
    /// Leave null for LAN builds that resolve the laptop host at runtime.
    /// </param>
    public ServerConnectionService(HttpClient http, ApiAddressHandler address, IJSRuntime js, string suggestedFromPageHost, string? pinnedApiBase = null)
    {
        _http = http;
        _address = address;
        _js = js;
        _suggestedFromPageHost = suggestedFromPageHost;
        _pinnedApiBase = string.IsNullOrWhiteSpace(pinnedApiBase) ? null : pinnedApiBase.Trim();
    }

    public bool IsPinned => _pinnedApiBase is not null;

    public string ApiBaseUrl { get; private set; } = string.Empty;
    public string DisplayHost { get; private set; } = string.Empty;
    public bool IsConfigured { get; private set; }
    public string SuggestedHost => PreferLanHint(_suggestedFromPageHost);

    public event Action? Changed;

    public Task InitializeAsync()
    {
        if (_pinnedApiBase is not null)
        {
            // Cloud/pinned build: the API address is fixed, so never send the tablet to the LAN setup screen.
            var pinned = _pinnedApiBase.EndsWith('/') ? _pinnedApiBase : _pinnedApiBase + "/";
            Apply(pinned, configured: true);
            return Task.CompletedTask;
        }

        return InitializeLanAsync();
    }

    private async Task InitializeLanAsync()
    {
        string? saved = null;
        try
        {
            saved = await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
        }
        catch
        {
            // localStorage may be unavailable during prerender; treat as unset.
        }

        if (!string.IsNullOrWhiteSpace(saved) && TryNormalize(saved, out var normalized))
        {
            Apply(normalized, configured: true);
            return;
        }

        if (TryNormalize(SuggestedHost, out var suggested))
        {
            Apply(suggested, configured: false);
            return;
        }

        Apply("http://127.0.0.1:5280/", configured: false);
    }

    public async Task SaveAsync(string hostOrUrl)
    {
        if (!TryNormalize(hostOrUrl, out var normalized))
        {
            throw new InvalidOperationException(
                "Enter the laptop IP or address, for example 192.168.1.20 or http://192.168.1.20:5280");
        }

        Apply(normalized, configured: true);
        await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, normalized);
        Changed?.Invoke();
    }

    public async Task ClearAsync()
    {
        IsConfigured = false;
        await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        if (TryNormalize(SuggestedHost, out var suggested))
        {
            Apply(suggested, configured: false);
        }

        Changed?.Invoke();
    }

    public async Task<(bool Ok, string Message)> TestConnectionAsync(CancellationToken ct = default)
    {
        try
        {
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await _http.GetAsync("api/settings/public", cts.Token);
            if (!response.IsSuccessStatusCode)
            {
                return (false, $"Server responded with HTTP {(int)response.StatusCode}. Check the IP and that LAN is running.");
            }

            var json = await response.Content.ReadFromJsonAsync<JsonElement>(cancellationToken: cts.Token);
            var facility = json.TryGetProperty("facilityName", out var name) ? name.GetString() : null;
            return string.IsNullOrWhiteSpace(facility)
                ? (true, "Connected to MedReach API.")
                : (true, $"Connected to {facility}.");
        }
        catch (OperationCanceledException)
        {
            return (false, "Timed out. Confirm the laptop IP, Wi‑Fi, and that start-lan is running.");
        }
        catch (Exception ex)
        {
            return (false, $"Cannot reach the laptop API: {ex.Message}");
        }
    }

    public static bool TryNormalize(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input))
        {
            return false;
        }

        var raw = input.Trim();

        // Bare IP / hostname, optional port.
        if (!raw.Contains("://", StringComparison.Ordinal))
        {
            if (Regex.IsMatch(raw, @"^[\w.-]+$"))
            {
                raw = $"http://{raw}:5280/";
            }
            else if (Regex.IsMatch(raw, @"^[\w.-]+:\d+$"))
            {
                raw = $"http://{raw}/";
            }
            else
            {
                return false;
            }
        }

        if (!Uri.TryCreate(raw, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || string.IsNullOrWhiteSpace(uri.Host))
        {
            return false;
        }

        var builder = new UriBuilder(uri)
        {
            Path = "/",
            Query = string.Empty,
            Fragment = string.Empty
        };
        if (uri.IsDefaultPort && uri.Scheme == Uri.UriSchemeHttp)
        {
            builder.Port = 5280;
        }

        normalized = builder.Uri.ToString();
        if (!normalized.EndsWith('/'))
        {
            normalized += "/";
        }

        return true;
    }

    private void Apply(string apiBaseUrl, bool configured)
    {
        ApiBaseUrl = apiBaseUrl;
        IsConfigured = configured;
        var target = new Uri(apiBaseUrl);
        _address.Target = target;
        DisplayHost = target.IsDefaultPort ? target.Host : $"{target.Host}:{target.Port}";
    }

    private static string PreferLanHint(string host)
    {
        if (string.IsNullOrWhiteSpace(host)
            || string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || host is "127.0.0.1" or "::1")
        {
            return string.Empty;
        }

        return host;
    }
}

using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.JSInterop;

namespace MedReach.Field.Services;

/// <summary>
/// Which server the tablet talks to: the online one, or the outreach computer on the Wi-Fi, which is found at sign-in
/// and remembered on the tablet.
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

    /// <summary>True while the tablet works with the outreach computer and not the online server.</summary>
    public bool IsLocal => _pinnedApiBase is null || ApiBaseUrl != WithSlash(_pinnedApiBase);

    public string ApiBaseUrl { get; private set; } = string.Empty;
    public string DisplayHost { get; private set; } = string.Empty;
    public bool IsConfigured { get; private set; }
    public string SuggestedHost => PreferLanHint(_suggestedFromPageHost);

    public event Action? Changed;

    public async Task InitializeAsync()
    {
        var saved = await ReadSavedAsync();
        if (saved is not null)
        {
            Apply(saved, configured: true);
        }
        else if (_pinnedApiBase is not null)
        {
            Apply(WithSlash(_pinnedApiBase), configured: true);
        }
        else
        {
            Apply(TryNormalize(SuggestedHost, out var suggested) ? suggested : "http://127.0.0.1:5280/", configured: false);
        }
    }

    private async Task<string?> ReadSavedAsync()
    {
        try
        {
            return TryNormalize(await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey), out var saved) ? saved : null;
        }
        catch (JSException)
        {
            return null;
        }
    }

    private static string WithSlash(string url) => url.EndsWith('/') ? url : url + "/";

    /// <summary>
    /// Chooses the server for a sign-in: the online one when it answers, else the outreach computer that runs the
    /// outreach with this code. Returns false when neither can be found.
    /// </summary>
    /// <param name="code">What the person typed after the @ in their username, if anything.</param>
    public async Task<bool> FindAsync(string? code, Action<string> tell)
    {
        if (_pinnedApiBase is not null && await AnswersAsync(WithSlash(_pinnedApiBase) + "api/settings/public", 6))
        {
            Apply(WithSlash(_pinnedApiBase), configured: true);
            await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
            Changed?.Invoke();
            return true;
        }

        tell("Looking for the outreach computer on this Wi-Fi…");
        if (await FindLocalAsync(code) is not { } found)
        {
            return false;
        }

        Apply(found, configured: true);
        await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, found);
        Changed?.Invoke();
        return true;
    }

    private async Task<string?> FindLocalAsync(string? code)
    {
        var saved = await ReadSavedAsync();
        var named = string.IsNullOrWhiteSpace(code) ? null : $"medreach-{code.Trim().ToLowerInvariant()}.local";

        // Where it was last time, the names it announces, the page's own host, and the address of a Windows hotspot.
        var likely = new[] { saved, named, "medreach.local", _suggestedFromPageHost, _pinnedApiBase is null ? ApiBaseUrl : null, "192.168.137.1" };
        var (match, other) = await AskAsync(likely, code, seconds: 7);
        if (match is not null)
        {
            return match;
        }

        // Some Wi-Fi routers block names, so go through the addresses near the last one, then the usual ranges.
        var ranges = new[] { saved, _suggestedFromPageHost }
            .Select(NetworkOf).OfType<string>()
            .Concat(["192.168.1.", "192.168.0.", "192.168.43.", "192.168.8."])
            .Distinct();
        foreach (var range in other is null ? ranges : [])
        {
            foreach (var part in Enumerable.Range(1, 254).Select(n => $"{range}{n}").Chunk(127))
            {
                (match, other) = await AskAsync(part, code, seconds: 2);
                if ((match ?? other) is { } found)
                {
                    return found;
                }
            }
        }

        // One without this outreach still answers the sign-in, and says what is wrong.
        return other;
    }

    /// <summary>Asks all addresses at once. Gives the first with the outreach, else the first MedReach computer.</summary>
    private async Task<(string? Match, string? Other)> AskAsync(IEnumerable<string?> hosts, string? code, int seconds)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var asking = hosts.Select(h => TryNormalize(h, out var url) ? url : null).OfType<string>().Distinct()
            .Select(url => HelloAsync(url, code, stop.Token)).ToList();
        string? other = null;
        while (asking.Count > 0)
        {
            var done = await Task.WhenAny(asking);
            asking.Remove(done);
            var (url, isMedReach, hasOutreach) = await done;
            if (isMedReach && (hasOutreach || string.IsNullOrWhiteSpace(code)))
            {
                await stop.CancelAsync();
                return (url, null);
            }

            other ??= isMedReach ? url : null;
        }

        return (null, other);
    }

    private async Task<(string Url, bool IsMedReach, bool HasOutreach)> HelloAsync(string url, string? code, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync($"{url}api/lan/hello?code={Uri.EscapeDataString(code ?? string.Empty)}", ct);
            if (!response.IsSuccessStatusCode)
            {
                return (url, false, false);
            }

            var hello = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return (url,
                hello.TryGetProperty("app", out var app) && app.GetString() == "medreach",
                hello.TryGetProperty("hasOutreach", out var has) && has.GetBoolean());
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or JSException)
        {
            return (url, false, false);
        }
    }

    private async Task<bool> AnswersAsync(string url, int seconds)
    {
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
            using var response = await _http.GetAsync(url, stop.Token);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return false;
        }
    }

    /// <summary>"192.168.5." for an address on a local network, else null.</summary>
    private static string? NetworkOf(string? hostOrUrl)
    {
        if (!TryNormalize(hostOrUrl, out var url) || new Uri(url) is not { HostNameType: UriHostNameType.Dns or UriHostNameType.IPv4 } uri)
        {
            return null;
        }

        var match = Regex.Match(uri.Host, @"^((?:10|192\.168|172\.(?:1[6-9]|2\d|3[01]))\.(?:\d+\.)*)\d+$");
        return match.Success ? match.Groups[1].Value : null;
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

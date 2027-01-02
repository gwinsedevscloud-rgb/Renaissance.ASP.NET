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

        await StayOnWifiAsync(IsLocal);
    }

    /// <summary>In the Android app: keeps to the Wi-Fi of the outreach computer, also when that has no internet.</summary>
    private async Task StayOnWifiAsync(bool value) => await _js.InvokeVoidAsync("medreachDevice.stayOnWifi", value);

    /// <summary>What the Android app sees on the Wi-Fi: likely addresses, and the ranges the tablet is in. Empty in a browser.</summary>
    private sealed record Nearby(List<string> Hosts, List<string> Networks);

    private async Task<string?> ReadSavedAsync()
    {
        try
        {
            // Earlier versions could keep the website's own address here as if it were an outreach computer.
            return TryNormalize(await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey), out var saved) && !IsOnlineHost(saved) ? saved : null;
        }
        catch (JSException)
        {
            return null;
        }
    }

    private static string WithSlash(string url) => url.EndsWith('/') ? url : url + "/";

    /// <summary>
    /// Chooses the server for a sign-in. An online outreach uses the online server. An offline one uses the outreach
    /// computer on the Wi-Fi that announces the same code, and so does any outreach while there is no internet.
    /// Returns null when the server is ready, else what to tell the person.
    /// </summary>
    /// <param name="code">The outreach code the person typed after the @ in their username, if any.</param>
    public async Task<string?> FindAsync(string? code, Action<string> tell)
    {
        var offline = false;
        if (_pinnedApiBase is not null)
        {
            await StayOnWifiAsync(false);
            switch (await AskOnlineAsync(code))
            {
                case false:
                    Apply(WithSlash(_pinnedApiBase), configured: true);
                    await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
                    Changed?.Invoke();
                    return null;
                case true:
                    offline = true;
                    break;
            }
        }

        tell(code is null ? "Looking for the outreach computer on this Wi-Fi…" : $"Looking for the {code} computer on this Wi-Fi…");
        await StayOnWifiAsync(true);
        var (match, other) = await FindLocalAsync(code);
        if (match is not null)
        {
            Apply(match, configured: true);
            await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, match);
            Changed?.Invoke();
            return null;
        }

        await StayOnWifiAsync(IsLocal);
        if (other is not null)
        {
            return other.Outreaches.Count > 0
                ? $"This Wi-Fi's outreach computer is for {string.Join(" and ", other.Outreaches)}, not {code}. Join the Wi-Fi of {code}, or check what you typed after the @."
                : $"This Wi-Fi's outreach computer is not running {code}. Join the Wi-Fi of {code}, or check what you typed after the @.";
        }

        return offline
            ? $"{code} is an offline outreach, and its computer was not found on this Wi-Fi. Join the outreach Wi-Fi, check that the computer is on, and try again."
            : "No server was found. Join the outreach Wi-Fi, check that the outreach computer is on, and try again.";
    }

    /// <summary>A MedReach computer on the Wi-Fi, and the codes of the outreaches it works for.</summary>
    private sealed record Computer(string Url, bool HasOutreach, List<string> Outreaches);

    private async Task<(string? Match, Computer? Other)> FindLocalAsync(string? code)
    {
        var saved = await ReadSavedAsync();
        var named = code is null ? null : $"medreach-{code.ToLowerInvariant()}.local";
        var near = await _js.InvokeAsync<Nearby>("medreachDevice.near", code);

        // Where it was last time, the names it announces, the page's own host, and the address of a Windows hotspot.
        var likely = new[] { saved, named, "medreach.local", _suggestedFromPageHost, _pinnedApiBase is null ? ApiBaseUrl : null, "192.168.137.1" }.Concat(near.Hosts);
        var (match, other) = await AskAsync(likely, code, seconds: 7);
        if (match is not null)
        {
            return (match, null);
        }

        // Some Wi-Fi routers block names, so go through the addresses near the last one, then the usual ranges.
        // Where names do work, a computer with this code would have answered to its own name already.
        IEnumerable<string?> ranges = other is null
            ? near.Networks.Concat(new[] { saved, _suggestedFromPageHost }.Select(NetworkOf)).Concat(["192.168.1.", "192.168.0.", "192.168.43.", "192.168.8."])
            : [NetworkOf(other.Url)];
        foreach (var range in ranges.OfType<string>().Distinct())
        {
            foreach (var part in Enumerable.Range(1, 254).Select(n => $"{range}{n}").Chunk(127))
            {
                (match, var another) = await AskAsync(part, code, seconds: 2);
                if (match is not null)
                {
                    return (match, null);
                }

                other ??= another;
            }

            if (other is not null)
            {
                break;
            }
        }

        return (null, other);
    }

    /// <summary>Asks all addresses at once. Gives the first that works for the outreach, else a MedReach computer that does not.</summary>
    private async Task<(string? Match, Computer? Other)> AskAsync(IEnumerable<string?> hosts, string? code, int seconds)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(seconds));
        var asking = hosts.Select(h => TryNormalize(h, out var url) ? url : null).OfType<string>().Distinct()
            .Select(url => HelloAsync(url, code, stop.Token)).ToList();
        Computer? other = null;
        while (asking.Count > 0)
        {
            var done = await Task.WhenAny(asking);
            asking.Remove(done);
            if (await done is not { } computer)
            {
                continue;
            }

            if (computer.HasOutreach || code is null)
            {
                await stop.CancelAsync();
                return (computer.Url, null);
            }

            other ??= computer;
        }

        return (null, other);
    }

    private async Task<Computer?> HelloAsync(string url, string? code, CancellationToken ct)
        => await ReadAsync($"{url}api/lan/hello?code={Uri.EscapeDataString(code ?? string.Empty)}", ct) is not { } hello ? null : new Computer(
            url,
            hello.TryGetProperty("hasOutreach", out var has) && has.ValueKind == JsonValueKind.True,
            hello.TryGetProperty("outreaches", out var codes) && codes.ValueKind == JsonValueKind.Array
                ? codes.EnumerateArray().Select(c => c.ToString()).ToList()
                : []);

    /// <summary>Whether the outreach is an offline one, or null when the online server cannot be reached.</summary>
    private async Task<bool?> AskOnlineAsync(string? code)
    {
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(6));
        return await ReadAsync($"{WithSlash(_pinnedApiBase!)}api/lan/where?code={Uri.EscapeDataString(code ?? string.Empty)}", stop.Token) is { } answer
            ? answer.TryGetProperty("offline", out var offline) && offline.ValueKind == JsonValueKind.True
            : null;
    }

    /// <summary>The answer of a MedReach server, or null from anything else, such as a Wi-Fi's own welcome page.</summary>
    private async Task<JsonElement?> ReadAsync(string url, CancellationToken ct)
    {
        try
        {
            using var response = await _http.GetAsync(url, ct);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            var answer = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
            return answer.ValueKind == JsonValueKind.Object && answer.TryGetProperty("app", out var app) && app.GetString() == "medreach" ? answer : null;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or NotSupportedException or JSException)
        {
            return null;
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

    /// <summary>Whether this build also knows the online website.</summary>
    public bool KnowsOnline => _pinnedApiBase is not null;

    /// <summary>Goes back to the online website. Returns null when it answers, else what to tell the person.</summary>
    public async Task<string?> UseOnlineAsync()
    {
        await _js.InvokeVoidAsync("localStorage.removeItem", StorageKey);
        Apply(WithSlash(_pinnedApiBase!), configured: true);
        await StayOnWifiAsync(false);
        Changed?.Invoke();
        return await AskOnlineAsync(null) is null
            ? "The online website did not answer. Check that this tablet has internet, and try again."
            : null;
    }

    /// <summary>
    /// Uses a typed address, and keeps it only when MedReach answers there. The website's own address means the online
    /// website. Returns null when it answers, else what to tell the person.
    /// </summary>
    public async Task<string?> UseAddressAsync(string hostOrUrl)
    {
        if (IsOnlineHost(hostOrUrl))
        {
            return await UseOnlineAsync();
        }

        if (!TryNormalize(hostOrUrl, out var normalized))
        {
            return "Enter the address of the outreach computer, for example 192.168.1.20";
        }

        await StayOnWifiAsync(true);
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(8));
        if (await HelloAsync(normalized, null, stop.Token) is null)
        {
            await StayOnWifiAsync(IsLocal);
            return $"No outreach computer answered at {new Uri(normalized).Authority}. Check the address, that this tablet is on the computer's Wi-Fi, and that the computer is on.";
        }

        Apply(normalized, configured: true);
        await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, normalized);
        Changed?.Invoke();
        return null;
    }

    private bool IsOnlineHost(string? typed)
    {
        // Only a name can mean the website; a number is always a computer on the Wi-Fi.
        if (_pinnedApiBase is null || string.IsNullOrWhiteSpace(typed) || new Uri(_pinnedApiBase).HostNameType != UriHostNameType.Dns)
        {
            return false;
        }

        var host = Regex.Replace(typed.Trim(), @"^\w+://", string.Empty).Split('/', ':', '?')[0];
        var online = new Uri(_pinnedApiBase).Host;
        return host.Equals(online, StringComparison.OrdinalIgnoreCase) || host.Equals($"www.{online}", StringComparison.OrdinalIgnoreCase);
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

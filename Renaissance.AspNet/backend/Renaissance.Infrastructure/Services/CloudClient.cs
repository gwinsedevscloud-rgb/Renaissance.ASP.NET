using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Renaissance.Application.Common.Interfaces;
using Renaissance.Domain.Entities;

namespace Renaissance.Infrastructure.Services;

/// <summary>Talks to the online server, either with a person's sign-in or with this computer's own key.</summary>
public class CloudClient(IHttpClientFactory httpClientFactory, ISecretProtector secrets)
{
    public const string ComputerHeader = "X-Computer-Id";
    public const string KeyHeader = "X-Computer-Key";

    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public string Protect(string key) => secrets.Protect(key);

    /// <summary>Null when the key was made by another Windows account or computer, for example after moving the database.</summary>
    public HttpClient? WithKey(CloudConnection connection)
    {
        if (secrets.Unprotect(connection.ProtectedKey) is not { } key)
        {
            return null;
        }

        var http = Create(connection.CloudAddress);
        http.DefaultRequestHeaders.Add(ComputerHeader, connection.ComputerId);
        http.DefaultRequestHeaders.Add(KeyHeader, key);
        return http;
    }

    /// <summary>
    /// The address people know ends in "/api/", which is the folder the online API runs in; its own addresses start with "api/" again.
    /// On a server without that folder the same address already is the API. Both are tried.
    /// </summary>
    public async Task<HttpClient> SignInAsync(string baseUrl, string organizationCode, string userName, string password, CancellationToken cancellationToken)
    {
        var root = baseUrl.EndsWith("/api/", StringComparison.OrdinalIgnoreCase) ? baseUrl[..^4] : null;
        var http = Create(baseUrl);
        try
        {
            var answer = await PostLoginAsync(http);
            if (root is not null && answer.Status is HttpStatusCode.NotFound or HttpStatusCode.Unauthorized && string.IsNullOrWhiteSpace(answer.Body))
            {
                http.Dispose();
                http = Create(root!);
                answer = await PostLoginAsync(http);
            }

            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ReadToken(answer.Status, answer.Body));
            return http;
        }
        catch
        {
            http.Dispose();
            throw;
        }

        async Task<(HttpStatusCode Status, string Body)> PostLoginAsync(HttpClient client)
        {
            using var response = await client.PostAsJsonAsync("api/auth/login", new
            {
                organizationCode = organizationCode.Trim(),
                userName = userName.Trim(),
                password
            }, Json, cancellationToken);
            return (response.StatusCode, await response.Content.ReadAsStringAsync(cancellationToken));
        }
    }

    private HttpClient Create(string address)
    {
        var client = httpClientFactory.CreateClient("CloudMedReach");
        client.BaseAddress = new Uri(address, UriKind.Absolute);
        client.Timeout = TimeSpan.FromMinutes(2);
        return client;
    }

    private static string ReadToken(HttpStatusCode status, string body)
    {
        if ((int)status is < 200 or > 299)
        {
            var detail = string.IsNullOrWhiteSpace(body)
                ? (status == HttpStatusCode.Unauthorized
                    ? "Invalid organization code, username or password on the cloud."
                    : $"HTTP {(int)status}")
                : TrimError(body);
            throw new InvalidOperationException($"Cloud login failed: {detail}");
        }

        using var doc = JsonDocument.Parse(body);
        if (!doc.RootElement.TryGetProperty("token", out var tokenElement)
            || tokenElement.ValueKind != JsonValueKind.String
            || string.IsNullOrWhiteSpace(tokenElement.GetString()))
        {
            throw new InvalidOperationException("Cloud login did not return a token.");
        }

        if (doc.RootElement.TryGetProperty("user", out var user)
            && user.ValueKind == JsonValueKind.Object
            && user.TryGetProperty("mustChangePassword", out var mustChange)
            && mustChange.ValueKind == JsonValueKind.True)
        {
            throw new InvalidOperationException(
                "This online account must change its password first. Sign in to the online website, choose a new password, then upload again.");
        }

        return tokenElement.GetString()!;
    }

    public static string NormalizeBaseUrl(string? url)
    {
        var value = (url ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(value))
        {
            value = "https://medreach.ecews.org/api/";
        }

        if (!value.EndsWith('/'))
        {
            value += "/";
        }

        if (!value.EndsWith("/api/", StringComparison.OrdinalIgnoreCase)
            && value.Contains("medreach.ecews.org", StringComparison.OrdinalIgnoreCase)
            && !value.Contains("/api", StringComparison.OrdinalIgnoreCase))
        {
            value = value.TrimEnd('/') + "/api/";
        }

        return value;
    }

    public static string TrimError(string? message)
    {
        var text = (message ?? string.Empty).Trim();
        if (text.Length > 900)
        {
            text = text[..900] + "…";
        }
        return string.IsNullOrWhiteSpace(text) ? "Unknown error." : text;
    }
}

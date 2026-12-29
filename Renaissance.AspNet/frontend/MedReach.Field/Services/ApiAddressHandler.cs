using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace MedReach.Field.Services;

/// <summary>
/// Sends every API request to the server in use. HttpClient cannot change its address after the first request,
/// and the server can change: online, or the outreach computer on the Wi-Fi.
/// </summary>
public sealed class ApiAddressHandler : DelegatingHandler
{
    public static readonly Uri Placeholder = new("http://api.medreach.invalid/");

    public ApiAddressHandler() : base(new HttpClientHandler())
    {
    }

    public Uri Target { get; set; } = Placeholder;

    /// <summary>True when the app itself was opened over https.</summary>
    public bool PageIsSecure { get; set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri && uri.Host == Placeholder.Host)
        {
            request.RequestUri = new Uri(Target, uri.PathAndQuery.TrimStart('/'));
        }

        // The outreach computer has no https certificate. Browsers allow that from a secure page only when the request
        // says it is for a device nearby; the person is asked once to allow it.
        if (PageIsSecure && request.RequestUri?.Scheme == Uri.UriSchemeHttp)
        {
            request.SetBrowserRequestOption("targetAddressSpace", "local");
        }

        return base.SendAsync(request, cancellationToken);
    }
}

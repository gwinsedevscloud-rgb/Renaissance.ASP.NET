namespace MedReach.Field.Services;

/// <summary>
/// HttpClient.BaseAddress cannot change once a request has been sent, so requests are built against a
/// placeholder address and pointed at the current API address here.
/// </summary>
public sealed class ApiAddressHandler : DelegatingHandler
{
    public static readonly Uri Placeholder = new("http://api.medreach.invalid/");

    public ApiAddressHandler() : base(new HttpClientHandler())
    {
    }

    public Uri Target { get; set; } = Placeholder;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (request.RequestUri is { } uri && uri.Host == Placeholder.Host)
        {
            request.RequestUri = new Uri(Target, uri.PathAndQuery.TrimStart('/'));
        }

        return base.SendAsync(request, cancellationToken);
    }
}

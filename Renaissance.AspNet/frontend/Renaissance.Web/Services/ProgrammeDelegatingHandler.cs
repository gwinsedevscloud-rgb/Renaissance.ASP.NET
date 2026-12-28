namespace Renaissance.Web.Services;

/// <summary>Tells the server which programme the user is working on, so patients and queues of the other one are left out.</summary>
public class ProgrammeDelegatingHandler : DelegatingHandler
{
    public const string HeaderName = "X-Programme-Id";

    // Only patient care. Administration, stock, exports and backups always cover every programme.
    private static readonly string[] CarePaths =
    [
        "patients", "triage", "laboratory", "consultations", "pharmacy", "dental-consultations",
        "ancillary-services", "optometrists", "ophthalmologists", "referrals", "client-dashboard"
    ];

    private readonly OutreachStateService _outreach;

    public ProgrammeDelegatingHandler(OutreachStateService outreach) => _outreach = outreach;

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (_outreach.Chosen is { } chosen && IsCare(request.RequestUri))
        {
            request.Headers.TryAddWithoutValidation(HeaderName, chosen.Program.Id.ToString());
        }

        return base.SendAsync(request, cancellationToken);
    }

    private static bool IsCare(Uri? uri)
    {
        var path = uri?.AbsolutePath ?? string.Empty;
        var start = path.IndexOf("/api/", StringComparison.OrdinalIgnoreCase);
        return start >= 0 && CarePaths.Contains(path[(start + 5)..].Split('/')[0], StringComparer.OrdinalIgnoreCase);
    }
}

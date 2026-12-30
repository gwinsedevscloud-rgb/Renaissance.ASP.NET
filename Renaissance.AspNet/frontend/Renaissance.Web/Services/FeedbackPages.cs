using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using QRCoder;
using Renaissance.Application.Common;
using Renaissance.Application.DTOs;
using Renaissance.Web.Components.Feedback;

namespace Renaissance.Web.Services;

/// <summary>
/// The feedback form for people outside the team. These are plain pages, not part of the live app, so that they open fast,
/// need no sign-in and survive a weak phone connection.
/// </summary>
public static class FeedbackPages
{
    /// <param name="View">form, thanks, already, closed, missing, trouble or poster.</param>
    public sealed record Model(string View, string Token, PublicFeedbackDto? Form = null)
    {
        public Guid Id { get; init; }
        public string? Number { get; init; }
        public string? Link { get; init; }
        public string? Error { get; init; }
        public Dictionary<string, string> Answers { get; init; } = [];
        public List<string> Missing { get; init; } = [];
    }

    private const string Prefix = "q-";

    public static string FieldName(string key) => Prefix + key;

    public static void MapFeedbackPages(this WebApplication app)
    {
        app.MapGet("/feedback/{token}", async (string token, string? no, HttpContext http, RenaissanceApiClient api) =>
            await OpenAsync(token, api) is var (form, problem) && problem is not null
                ? Page(http, problem)
                : Page(http, new("form", token, form) { Id = Guid.NewGuid(), Number = no is { Length: <= FeedbackQuestions.MaxNumber } ? no : null }));

        app.MapGet("/feedback/{token}/thanks", async (string token, HttpContext http, RenaissanceApiClient api) =>
            await OpenAsync(token, api) is var (form, problem) && problem is not null && problem.View != "closed"
                ? Page(http, problem)
                : Page(http, new("thanks", token, form)));

        app.MapGet("/feedback/{token}/poster", async (string token, HttpContext http, RenaissanceApiClient api) =>
            await OpenAsync(token, api) is var (form, problem) && problem is not null
                ? Page(http, problem)
                : Page(http, new("poster", token, form) { Link = $"{http.Request.Scheme}://{http.Request.Host}{http.Request.PathBase}/feedback/{token}" }));

        // Nobody is signed in here and nothing depends on a cookie, so there is no session another site could misuse.
        app.MapPost("/feedback/{token}", SendAsync).DisableAntiforgery().WithMetadata(new RequestSizeLimitAttribute(128 * 1024));
    }

    /// <summary>The form, or else the page that says why it cannot be filled in.</summary>
    private static async Task<(PublicFeedbackDto? Form, Model? Problem)> OpenAsync(string token, RenaissanceApiClient api)
    {
        try
        {
            var form = await api.OpenFeedbackFormAsync(token);
            return (form, form is null ? new Model("missing", token) : form.Open ? null : new Model("closed", token, form));
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return (null, new Model("trouble", token));
        }
    }

    private static async Task<IResult> SendAsync(string token, HttpContext http, RenaissanceApiClient api)
    {
        if (!http.Request.HasFormContentType)
        {
            return Results.Redirect($"/feedback/{Uri.EscapeDataString(token)}");
        }

        var posted = await http.Request.ReadFormAsync(http.RequestAborted);
        var thanks = $"/feedback/{Uri.EscapeDataString(token)}/thanks";
        // People do not see this box; only programs that fill in every box do.
        if (!string.IsNullOrEmpty(posted["website"]))
        {
            return Results.Redirect(thanks);
        }

        var (form, problem) = await OpenAsync(token, api);
        if (problem is { View: not "trouble" })
        {
            return Page(http, problem);
        }

        var answers = posted.Where(f => f.Key.StartsWith(Prefix, StringComparison.Ordinal))
            .ToDictionary(f => f.Key[Prefix.Length..], f => string.Join(FeedbackQuestions.Separator, f.Value.ToArray()));
        var model = new Model("form", token, form)
        {
            Id = Guid.TryParse(posted["id"], out var id) ? id : Guid.NewGuid(),
            Number = posted["no"],
            Answers = answers
        };
        const string trouble = "Your answers could not be sent just now. Please check your connection and press Send again. Nothing you filled in is lost.";
        if (form is null)
        {
            return Page(http, model with { Error = trouble });
        }

        try
        {
            var result = await api.SendFeedbackAsync(token, new SendFeedbackRequest(model.Id, model.Number, answers));
            return result.Result switch
            {
                "sent" => Results.Redirect(thanks),
                "incomplete" => Page(http, model with { Missing = result.Missing, Error = result.Missing.Count == 1 ? "One question still needs an answer." : $"{result.Missing.Count} questions still need an answer." }),
                "already" => Page(http, new Model("already", token, form)),
                _ => Page(http, new Model("closed", token, form))
            };
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return Page(http, model with { Error = trouble });
        }
    }

    private static RazorComponentResult<FeedbackPage> Page(HttpContext http, Model model)
    {
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers["X-Robots-Tag"] = "noindex";
        return new RazorComponentResult<FeedbackPage>(new { Model = model })
        {
            StatusCode = model.View switch { "missing" => 404, "trouble" => 503, _ => 200 }
        };
    }

    /// <summary>The address as a QR code picture that an img can show.</summary>
    public static string QrImage(string link)
    {
        using var data = QRCodeGenerator.GenerateQrCode(link, QRCodeGenerator.ECCLevel.M);
        return $"data:image/png;base64,{Convert.ToBase64String(new PngByteQRCode(data).GetGraphic(12))}";
    }
}

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace MedReach.Desktop;

/// <summary>Hands the tablet app to the tablets on the Wi-Fi. It is only files; the tablets talk to the API themselves.</summary>
internal sealed class FieldHost(WebApplication app) : IAsyncDisposable
{
    public static async Task<FieldHost> StartAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(Places.Program, "field");
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = folder, EnvironmentName = "Production" });
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls($"http://0.0.0.0:{Places.FieldPort}");
        var app = builder.Build();

        var types = new FileExtensionContentTypeProvider();
        types.Mappings[".dat"] = types.Mappings[".blat"] = "application/octet-stream";
        types.Mappings[".webmanifest"] = "application/manifest+json";
        var files = new PhysicalFileProvider(folder);

        app.Run(async context =>
        {
            var path = context.Request.Path.Value ?? "/";
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            var file = files.GetFileInfo(path);
            if (!file.Exists || file.IsDirectory)
            {
                // A missing file is missing; anything else is a page of the app, which finds its own way.
                if (Path.HasExtension(path))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                path = "/index.html";
                file = files.GetFileInfo(path);
            }

            var headers = context.Response.Headers;
            headers.CacheControl = path.StartsWith("/_framework/", StringComparison.Ordinal) ? "public, max-age=604800" : "no-cache";
            headers["X-Content-Type-Options"] = "nosniff";
            context.Response.ContentType = types.TryGetContentType(path, out var type) ? type : "application/octet-stream";
            var tag = $"\"{file.LastModified.ToFileTime():x}-{file.Length:x}\"";
            headers.ETag = tag;
            if (context.Request.Headers.IfNoneMatch == tag)
            {
                context.Response.StatusCode = StatusCodes.Status304NotModified;
                return;
            }

            // The smaller copy made at publishing. The first opening on a tablet is then about three times faster.
            if (context.Request.Headers.AcceptEncoding.ToString().Contains("gzip") && files.GetFileInfo(path + ".gz") is { Exists: true } small)
            {
                headers.ContentEncoding = "gzip";
                headers.Vary = "Accept-Encoding";
                file = small;
            }

            context.Response.ContentLength = file.Length;
            if (HttpMethods.IsGet(context.Request.Method))
            {
                await context.Response.SendFileAsync(file, context.RequestAborted);
            }
        });

        await app.StartAsync(cancellationToken);
        return new FieldHost(app);
    }

    public async ValueTask DisposeAsync()
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
        try
        {
            await app.StopAsync(limit.Token);
        }
        catch (OperationCanceledException)
        {
        }

        await app.DisposeAsync();
    }
}

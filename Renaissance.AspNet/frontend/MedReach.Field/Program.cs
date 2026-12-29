using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using Microsoft.JSInterop;
using MedReach.Field;
using MedReach.Field.Services;

var builder = WebAssemblyHostBuilder.CreateDefault(args);
builder.RootComponents.Add<App>("#app");
builder.RootComponents.Add<HeadOutlet>("head::after");

// Hint from wherever the tablet loaded Field (e.g. http://192.168.x.x:5121 → that host).
// Sign-in looks for the outreach computer by itself; the /server screen is only for typing an address by hand.
var pageHost = new Uri(builder.HostEnvironment.BaseAddress).Host;

var pageIsSecure = builder.HostEnvironment.BaseAddress.StartsWith("https", StringComparison.OrdinalIgnoreCase);
builder.Services.AddScoped(_ => new ApiAddressHandler { PageIsSecure = pageIsSecure });
builder.Services.AddScoped(sp => new HttpClient(sp.GetRequiredService<ApiAddressHandler>())
{
    BaseAddress = ApiAddressHandler.Placeholder
});
// Cloud builds pin ApiBaseUrl (appsettings.Production.json). LAN builds use "{host}", which keeps the laptop setup screen.
var configuredApiBase = builder.Configuration["ApiBaseUrl"];
var pinnedApiBase = !string.IsNullOrWhiteSpace(configuredApiBase)
    && !configuredApiBase.Contains("{host}", StringComparison.OrdinalIgnoreCase)
        ? configuredApiBase
        : null;

builder.Services.AddScoped(sp =>
{
    var http = sp.GetRequiredService<HttpClient>();
    var js = sp.GetRequiredService<IJSRuntime>();
    return new ServerConnectionService(http, sp.GetRequiredService<ApiAddressHandler>(), js, pageHost, pinnedApiBase);
});
builder.Services.AddScoped<AuthSessionService>();
builder.Services.AddScoped<DeviceIdentityService>();
builder.Services.AddScoped<ConnectivityService>();
builder.Services.AddScoped<FieldApiClient>();
builder.Services.AddScoped<BrandLogoService>();
builder.Services.AddScoped<OutreachCacheService>();
builder.Services.AddScoped<FieldQueueService>();
builder.Services.AddScoped<WaitingListService>();
builder.Services.AddScoped<FieldStockService>();
builder.Services.AddScoped<SyncOrchestrator>();
builder.Services.AddScoped<BackgroundSyncWorker>();
builder.Services.AddScoped<NotificationService>();

await builder.Build().RunAsync();

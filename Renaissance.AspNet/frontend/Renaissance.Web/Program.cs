using Renaissance.Web.Components;
using Renaissance.Web.Middleware;
using Renaissance.Web.Services;

var builder = WebApplication.CreateBuilder(args);

// LAN mode runs straight from the build output (dotnet run), which only serves static web assets in Development by default.
if (builder.Environment.IsEnvironment("Lan"))
{
    builder.WebHost.UseStaticWebAssets();
}

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

var apiBaseUrl = builder.Configuration["ApiSettings:BaseUrl"]
    ?? throw new InvalidOperationException("ApiSettings:BaseUrl is not configured.");

// Everyone shares one set of open connections to the API, so a click never waits for a new one to be made.
// No cookies: each request carries its own user's sign-in.
var apiConnections = new SocketsHttpHandler
{
    UseCookies = false,
    PooledConnectionIdleTimeout = TimeSpan.FromMinutes(10),
    PooledConnectionLifetime = TimeSpan.FromMinutes(30)
};

builder.Services.AddScoped<AuthStateService>();
builder.Services.AddScoped<LanAccessStateService>();
builder.Services.AddScoped(sp =>
{
    var auth = sp.GetRequiredService<AuthStateService>();
    var lan = sp.GetRequiredService<LanAccessStateService>();
    var handler = new AuthDelegatingHandler(auth)
    {
        InnerHandler = new LanAccessDelegatingHandler(lan)
        {
            InnerHandler = new ProgrammeDelegatingHandler(sp.GetRequiredService<OutreachStateService>())
            {
                InnerHandler = apiConnections
            }
        }
    };
    var http = new HttpClient(handler, disposeHandler: false)
    {
        BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/"),
        // Getting an outreach from the cloud over a slow connection takes a while.
        Timeout = builder.Environment.IsEnvironment("Lan") ? TimeSpan.FromMinutes(10) : TimeSpan.FromSeconds(100)
    };
    return new RenaissanceApiClient(http);
});

builder.Services.AddScoped<BrandLogoService>();
builder.Services.AddScoped<NotificationService>();
builder.Services.AddScoped<ReferralRealtimeService>();
builder.Services.AddScoped<HospitalModuleStateService>();
builder.Services.AddScoped<OutreachStateService>();
builder.Services.AddScoped<StockStateService>();
builder.Services.AddScoped<StaffDirectoryService>();

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseHttpsRedirection();
app.UseAntiforgery();
app.MapStaticAssets();
app.MapFeedbackPages();

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

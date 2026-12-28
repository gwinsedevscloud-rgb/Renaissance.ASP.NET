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
                InnerHandler = new HttpClientHandler()
            }
        }
    };
    var http = new HttpClient(handler)
    {
        BaseAddress = new Uri(apiBaseUrl.TrimEnd('/') + "/")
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

app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();

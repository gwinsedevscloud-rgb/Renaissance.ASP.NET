using Renaissance.Application.Common;
using Renaissance.Web.Models;

namespace Renaissance.Web.Services;

/// <summary>Current outreach stock for this browser session: warnings, and what can no longer be given out.</summary>
public sealed class StockStateService
{
    private static readonly AppModule[] Audience =
    [
        AppModule.Administration, AppModule.Consultations, AppModule.Pharmacy, AppModule.Laboratory,
        AppModule.Dental, AppModule.Optometrists
    ];

    private readonly RenaissanceApiClient _api;
    private readonly AuthStateService _auth;
    private readonly OutreachStateService _outreach;

    public StockStateService(RenaissanceApiClient api, AuthStateService auth, OutreachStateService outreach)
    {
        _outreach = outreach;
        _api = api;
        _auth = auth;
    }

    public event Action? Changed;

    public IReadOnlyList<StockItem> Levels { get; private set; } = [];
    public IReadOnlyList<StockItem> Alerts { get; private set; } = [];

    public bool AppliesToUser => Audience.Any(_auth.HasModule);

    public StockItem? Find(string? name)
        => Find(Levels, name);

    // The drug list has one name for nets, whatever the stock calls them.
    public StockItem? Find(IReadOnlyList<StockItem> levels, string? name)
        => levels.FirstOrDefault(i => string.Equals(i.Name.Trim(), name?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? (!_outreach.ChoosesProgramme ? null
                : Medicines.Same(name, Medicines.NetName) ? levels.FirstOrDefault(i => i.Category == StockCategory.Net)
                : ServiceForms.IsCondom(name) ? levels.FirstOrDefault(i => ServiceForms.IsCondom(i.Name))
                : null);

    /// <summary>None left at all, or none left for today.</summary>
    public bool CannotGive(string? name) => Find(name) is { CannotGive: true };

    /// <summary>The insecticide-treated nets on the running outreaches, if any are tracked.</summary>
    public StockItem? Net => Levels.Where(i => i.Category == StockCategory.Net).OrderByDescending(i => i.QuantityOnHand).FirstOrDefault();

    public async Task RefreshAsync()
    {
        if (!_auth.IsAuthenticated || !AppliesToUser)
        {
            return;
        }

        try
        {
            var levels = _api.GetStockLevelsAsync(programId: _outreach.Chosen?.Program.Id);
            var alerts = _api.GetStockAlertsAsync();
            await Task.WhenAll(levels, alerts);
            Levels = await levels;
            Alerts = await alerts;
        }
        catch (Exception ex) when (ex is HttpRequestException or InvalidOperationException or TaskCanceledException)
        {
            // Keep the last known figures; the server still refuses anything that is out of stock.
            return;
        }

        Changed?.Invoke();
    }
}

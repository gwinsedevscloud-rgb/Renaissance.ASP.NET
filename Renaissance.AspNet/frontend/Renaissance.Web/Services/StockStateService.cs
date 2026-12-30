using Microsoft.JSInterop;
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

    // MedReach: only these are told what is running out. The figures themselves still reach every service point that gives items.
    private static readonly AppModule[] MedReachAudience = [AppModule.Administration, AppModule.Consultations, AppModule.Pharmacy];

    private const string NoticeKey = "medreach.stock-notice";

    private readonly RenaissanceApiClient _api;
    private readonly AuthStateService _auth;
    private readonly OutreachStateService _outreach;
    private readonly IJSRuntime _js;
    private Guid? _noticeUser;
    private DateTime? _noticeSince;

    public StockStateService(RenaissanceApiClient api, AuthStateService auth, OutreachStateService outreach, IJSRuntime js)
    {
        _js = js;
        _outreach = outreach;
        _api = api;
        _auth = auth;
    }

    public event Action? Changed;

    /// <summary>The message opened or folded.</summary>
    public event Action? NoticeChanged;

    public void NotifyNotice() => NoticeChanged?.Invoke();

    public IReadOnlyList<StockItem> Levels { get; private set; } = [];
    public IReadOnlyList<StockItem> Alerts { get; private set; } = [];

    public bool AppliesToUser => Audience.Any(_auth.HasModule);

    /// <summary>Something is running out, and this person is one of those who should know.</summary>
    public bool Warns => Alerts.Count > 0 && (_outreach.ChoosesProgramme ? MedReachAudience.Any(_auth.HasModule) : AppliesToUser);

    /// <summary>The full message is open. In MedReach it folds into an icon after a few minutes and opens again every hour.</summary>
    public bool NoticeOpen { get; private set; }

    /// <summary>The message is folded, so the icon stands in for it.</summary>
    public bool NoticeFolded => Warns && !NoticeOpen && _outreach.ChoosesProgramme;

    /// <summary>Opens or folds the message when it is time. Returns how long until the next change, if there is one.</summary>
    public async Task<TimeSpan?> UpdateNoticeAsync()
    {
        if (!_outreach.ChoosesProgramme || !Warns)
        {
            // Restocked: the next thing to run out is announced straight away.
            NoticeOpen = Warns;
            if (_noticeSince is not null && Alerts.Count == 0)
            {
                _noticeSince = null;
                await StoreAsync("localStorage.removeItem", NoticeKey);
            }

            return null;
        }

        var user = _auth.User?.Id;
        if (_noticeSince is null || _noticeUser != user)
        {
            _noticeUser = user;
            try
            {
                _noticeSince = StockNoticeClock.Read(await _js.InvokeAsync<string?>("localStorage.getItem", NoticeKey), user);
            }
            catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
            {
                _noticeSince = null;
            }
        }

        var (open, since, next) = StockNoticeClock.At(_noticeSince, DateTime.UtcNow);
        NoticeOpen = open;
        if (since != _noticeSince)
        {
            _noticeSince = since;
            await StoreAsync("localStorage.setItem", NoticeKey, StockNoticeClock.Save(user, since));
        }

        return next;
    }

    /// <summary>Folds the message now. It opens again after the usual hour.</summary>
    public async Task CloseNoticeAsync()
    {
        _noticeUser = _auth.User?.Id;
        _noticeSince = StockNoticeClock.Closed(DateTime.UtcNow);
        await StoreAsync("localStorage.setItem", NoticeKey, StockNoticeClock.Save(_noticeUser, _noticeSince.Value));
    }

    private async Task StoreAsync(string function, params object?[] values)
    {
        try
        {
            await _js.InvokeVoidAsync(function, values);
        }
        catch (Exception ex) when (ex is JSException or JSDisconnectedException or InvalidOperationException or TaskCanceledException)
        {
            // Only means the message may open again sooner after a refresh.
        }
    }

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

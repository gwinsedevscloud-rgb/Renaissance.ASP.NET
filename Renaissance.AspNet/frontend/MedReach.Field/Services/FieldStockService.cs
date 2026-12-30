using System.Text.Json;
using MedReach.Field.Models;
using Microsoft.JSInterop;
using Renaissance.Application.Common;

namespace MedReach.Field.Services;

/// <summary>
/// Outreach stock as this tablet sees it: the last figures from the server,
/// less what has been recorded here and not yet synced.
/// </summary>
public sealed class FieldStockService
{
    private readonly FieldApiClient _api;
    private readonly OutreachCacheService _cache;
    private readonly FieldQueueService _queue;
    private readonly ConnectivityService _connectivity;
    private readonly AuthSessionService _auth;
    private const string NoticeKey = "medreach.stock-notice";

    private readonly IJSRuntime _js;
    private Guid? _noticeUser;
    private DateTime? _noticeSince;
    private Dictionary<string, int> _unsent = new(StringComparer.OrdinalIgnoreCase);

    public FieldStockService(
        FieldApiClient api,
        OutreachCacheService cache,
        FieldQueueService queue,
        ConnectivityService connectivity,
        AuthSessionService auth,
        IJSRuntime js)
    {
        _js = js;
        _api = api;
        _cache = cache;
        _queue = queue;
        _connectivity = connectivity;
        _auth = auth;
    }

    public event Action? Changed;

    public IReadOnlyList<FieldStockDto> Items => _cache.Cached?.StockLevels ?? [];

    /// <summary>What is running out, finished items first.</summary>
    public List<FieldStockDto> Alerts => Items
        .Where(i => OnShelf(i) <= i.LowStockLevel)
        .OrderBy(OnShelf)
        .ThenBy(i => i.Name)
        .ToList();

    /// <summary>Whether this person is told what is running out. In MedReach: administrators, M&amp;E, clinicians and pharmacists.</summary>
    public bool Warns => _auth.IsAuthenticated && Alerts.Count > 0
        && (_cache.UsesDrugList
            ? _auth.HasAnyModule("Administration", "Consultations", "Pharmacy")
            : _auth.HasAnyModule("Administration", "Consultations", "Pharmacy", "Laboratory", "Dental", "Ancillary", "Optometrists", "Ophthalmologists"));

    /// <summary>The full message is open. In MedReach it folds into the icon at the top after a few minutes and opens again every hour.</summary>
    public bool NoticeOpen { get; private set; }

    /// <summary>Opens or folds the message when it is time. Returns how long until the next change, if there is one.</summary>
    public async Task<TimeSpan?> UpdateNoticeAsync()
    {
        if (!_cache.UsesDrugList || !Warns)
        {
            NoticeOpen = Warns;
            if (_noticeSince is not null && Alerts.Count == 0)
            {
                _noticeSince = null;
                await _js.InvokeVoidAsync("localStorage.removeItem", NoticeKey);
            }

            return null;
        }

        var user = _auth.User?.Id;
        if (_noticeSince is null || _noticeUser != user)
        {
            _noticeUser = user;
            _noticeSince = StockNoticeClock.Read(await _js.InvokeAsync<string?>("localStorage.getItem", NoticeKey), user);
        }

        var (open, since, next) = StockNoticeClock.At(_noticeSince, DateTime.UtcNow);
        NoticeOpen = open;
        if (since != _noticeSince)
        {
            _noticeSince = since;
            await _js.InvokeVoidAsync("localStorage.setItem", NoticeKey, StockNoticeClock.Save(user, since));
        }

        return next;
    }

    /// <summary>Folds the message now. It opens again after the usual hour.</summary>
    public async Task CloseNoticeAsync()
    {
        _noticeUser = _auth.User?.Id;
        _noticeSince = StockNoticeClock.Closed(DateTime.UtcNow);
        await _js.InvokeVoidAsync("localStorage.setItem", NoticeKey, StockNoticeClock.Save(_noticeUser, _noticeSince.Value));
    }

    /// <summary>All that is on the shelf.</summary>
    public int OnShelf(FieldStockDto item) => Math.Max(0, item.QuantityOnHand - _unsent.GetValueOrDefault(item.Name));

    /// <summary>What can be given now. Less than what is on the shelf while some is kept for later days.</summary>
    public int Left(FieldStockDto item) => DaySplit.LeftToday(OnShelf(item), item.Days, NigeriaTime.Today);

    public string LeftText(FieldStockDto item)
        => OnShelf(item) == 0 ? "Out of stock"
            : Left(item) == 0 ? "Finished for today"
            : Left(item) < OnShelf(item) ? $"{Left(item)} left today"
            : $"{Left(item)} left";

    public FieldStockDto? Find(string? name)
        => Items.FirstOrDefault(i => string.Equals(i.Name, name?.Trim(), StringComparison.OrdinalIgnoreCase))
            // The drug list has one name for nets, whatever the stock calls them.
            ?? (!_cache.UsesDrugList ? null
                : Medicines.Same(name, Medicines.NetName) ? Net
                : ServiceForms.IsCondom(name) ? Items.FirstOrDefault(i => ServiceForms.IsCondom(i.Name))
                : null);

    public FieldStockDto? Net => Items.FirstOrDefault(i => i.Category == FieldStockCategory.Net);

    /// <summary>None left at all, or none left for today.</summary>
    public bool IsOut(string? name) => Find(name) is { } item && Left(item) == 0;

    public bool IsLow(string? name) => Find(name) is { } item && Left(item) is > 0 and var left && left <= item.LowStockLevel;

    public string Note(string name) => Find(name) is not { } item ? string.Empty
        : Left(item) <= item.LowStockLevel ? $" ({LeftText(item).ToLowerInvariant()})"
        : string.Empty;

    /// <summary>Recounts from this tablet's queue and, when asked and online, fetches the server's figures.</summary>
    public async Task LoadAsync(bool fetch = true)
    {
        if (_cache.Cached is null)
        {
            await _cache.LoadAsync();
        }

        await CountUnsentAsync();
        Changed?.Invoke();

        if (!fetch || !_auth.IsAuthenticated || !_connectivity.IsOnline)
        {
            return;
        }

        try
        {
            var programId = _cache.Chosen?.Program.Id;
            if (await _api.GetStockLevelsAsync(programId) is { } levels && _cache.Chosen?.Program.Id == programId)
            {
                await _cache.SaveStockAsync(levels);
                Changed?.Invoke();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            // The server cannot be reached; keep the last known figures.
        }
    }

    private async Task CountUnsentAsync()
    {
        var unsent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        void Add(string? name, int quantity = 1)
        {
            if (!string.IsNullOrWhiteSpace(name))
            {
                name = Find(name)?.Name ?? name;
                unsent[name.Trim()] = unsent.GetValueOrDefault(name.Trim()) + quantity;
            }
        }

        var perRegistration = Items.Where(i => i.GivePerRegistration).Select(i => i.Name).ToList();
        var pending = (await _queue.GetProgrammeItemsAsync())
            .Where(x => string.Equals(x.Status, "pending", StringComparison.OrdinalIgnoreCase));

        foreach (var item in pending)
        {
            if (item.Patient is not null || item.Secondary is not null)
            {
                perRegistration.ForEach(name => Add(name));
            }

            if (item.Pharmacy is { MarkDispensed: true } pharmacy)
            {
                Add(pharmacy.Substituted ? pharmacy.SubstituteDrug : pharmacy.DrugName, pharmacy.QuantityDispensed ?? 1);
            }

            Add(item.Laboratory?.TestName);
            item.Dental?.DispensedItems.ForEach(name => Add(name));
            item.Eye?.Medications.ForEach(name => Add(name));
            if (item.Eye?.GlassesDispensed == true)
            {
                Add("Glasses");
            }

            if (item.Service is { Module: ServiceForms.AncillaryModule } given)
            {
                if (int.TryParse(given.Answers.GetValueOrDefault(ServiceForms.Condoms), out var condoms))
                {
                    Add(Items.FirstOrDefault(i => ServiceForms.IsCondom(i.Name))?.Name, condoms);
                }

                if (given.Answers.GetValueOrDefault(ServiceForms.Dewormed) == ServiceForms.Yes)
                {
                    Add(Items.FirstOrDefault(i => ServiceForms.IsDewormer(i.Name))?.Name);
                }

                if (given.Answers.GetValueOrDefault(ServiceForms.NetGiven) == ServiceForms.Yes)
                {
                    Add(Net?.Name);
                }
            }
        }

        _unsent = unsent;
    }
}

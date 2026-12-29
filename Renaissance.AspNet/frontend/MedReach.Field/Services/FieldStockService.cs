using System.Text.Json;
using MedReach.Field.Models;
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
    private Dictionary<string, int> _unsent = new(StringComparer.OrdinalIgnoreCase);

    public FieldStockService(
        FieldApiClient api,
        OutreachCacheService cache,
        FieldQueueService queue,
        ConnectivityService connectivity,
        AuthSessionService auth)
    {
        _api = api;
        _cache = cache;
        _queue = queue;
        _connectivity = connectivity;
        _auth = auth;
    }

    public event Action? Changed;

    public IReadOnlyList<FieldStockDto> Items => _cache.Cached?.StockLevels ?? [];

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

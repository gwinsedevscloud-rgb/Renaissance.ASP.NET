using MedReach.Field.Models;

namespace MedReach.Field.Services;

/// <summary>
/// Quietly refreshes JWT and pushes the offline queue when connectivity returns
/// and on a periodic timer — without opening the Sync page.
/// </summary>
public sealed class BackgroundSyncWorker : IAsyncDisposable
{
    private readonly SyncOrchestrator _sync;
    private readonly FieldApiClient _api;
    private readonly AuthSessionService _auth;
    private readonly ConnectivityService _connectivity;
    private readonly FieldQueueService _queue;
    private readonly NotificationService _notifications;
    private readonly OutreachCacheService _cache;
    private CancellationTokenSource? _loopCts;
    private Task? _loop;
    private int _busy;
    private int _sendSoon;

    public BackgroundSyncWorker(
        SyncOrchestrator sync,
        FieldApiClient api,
        AuthSessionService auth,
        ConnectivityService connectivity,
        FieldQueueService queue,
        NotificationService notifications,
        OutreachCacheService cache)
    {
        _cache = cache;
        _sync = sync;
        _api = api;
        _auth = auth;
        _connectivity = connectivity;
        _queue = queue;
        _notifications = notifications;
    }

    public string? LastStatus { get; private set; }
    public DateTime? LastRunUtc { get; private set; }
    public event Action? Changed;

    public void Start()
    {
        if (_loop is not null)
        {
            return;
        }

        _connectivity.Changed += OnConnectivity;
        _queue.Saved += OnSaved;
        _loopCts = new CancellationTokenSource();
        _loop = RunLoopAsync(_loopCts.Token);
    }

    private void OnConnectivity()
    {
        if (_connectivity.IsOnline)
        {
            _ = TickAsync();
        }
    }

    // MedReach: what was just saved goes to the server at once, so the next service point and the office see it.
    private void OnSaved()
    {
        if (_cache.UsesDrugList && Interlocked.Exchange(ref _sendSoon, 1) == 0)
        {
            _ = SendSoonAsync();
        }
    }

    private async Task SendSoonAsync()
    {
        // One form can save several records; they go together.
        await Task.Delay(TimeSpan.FromSeconds(1));
        Interlocked.Exchange(ref _sendSoon, 0);
        while (Volatile.Read(ref _busy) == 1)
        {
            await Task.Delay(TimeSpan.FromSeconds(1));
        }

        await TickAsync(quiet: true);
    }

    private async Task RunLoopAsync(CancellationToken ct)
    {
        // Initial delay so login/layout can settle
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(8), ct);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            await TickAsync();
            try
            {
                await Task.Delay(TimeSpan.FromMinutes(2), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <param name="quiet">Say nothing when all went well: the person was just told that the record is saved.</param>
    public async Task TickAsync(bool quiet = false)
    {
        if (Interlocked.Exchange(ref _busy, 1) == 1)
        {
            return;
        }

        try
        {
            if (!_auth.IsAuthenticated || !_connectivity.IsOnline)
            {
                return;
            }

            if (!await _api.EnsureFreshTokenAsync())
            {
                SetStatus("Session expired — sign in again to sync.");
                return;
            }

            var pending = (await _queue.GetAllAsync())
                .Count(x => string.Equals(x.Status, "pending", StringComparison.OrdinalIgnoreCase));
            if (pending == 0)
            {
                // Still refresh token quietly when online
                SetStatus($"Background idle · token OK · {DateTime.Now:t}");
                return;
            }

            var result = await _sync.PushQueueAsync();
            SetStatus(result.Message == ServerReach.Message ? result.Message : $"Background sync: {result.Message}");
            if (result.Accepted > 0 && !quiet)
            {
                _notifications.ToastSuccess("Background sync", result.Message);
            }
            else if (result.Failed > 0 && result.Message != ServerReach.Message)
            {
                _notifications.ToastWarning("Sync needs attention", result.Message);
            }
        }
        catch (Exception ex) when (ServerReach.IsUnreachable(ex))
        {
            // Same as being offline: the next run tries again.
            SetStatus(ServerReach.Message);
        }
        catch (Exception ex)
        {
            SetStatus($"Background sync error: {ex.Message}");
            _notifications.ToastError("Background sync failed", ex.Message);
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    private void SetStatus(string status)
    {
        LastStatus = status;
        LastRunUtc = DateTime.UtcNow;
        Changed?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _connectivity.Changed -= OnConnectivity;
        _queue.Saved -= OnSaved;
        if (_loopCts is not null)
        {
            await _loopCts.CancelAsync();
            _loopCts.Dispose();
            _loopCts = null;
        }

        if (_loop is not null)
        {
            try { await _loop; } catch { /* ignore */ }
            _loop = null;
        }
    }
}

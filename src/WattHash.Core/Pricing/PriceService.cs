using WattHash.Core.Logging;

namespace WattHash.Core.Pricing;

public sealed record PriceStatus(string? LastProvider, DateTimeOffset? LastSuccessUtc, bool AllProvidersFailed, bool SourcesDisagree, CrossCheckResult? LastCrossCheck);

public interface IPriceSource
{
    /// <summary>A copy of the cached series.</summary>
    PriceSeries Prices { get; }

    PriceStatus Status { get; }

    /// <summary>Raised after every fetch attempt, success or failure: prices and/or status may have changed.</summary>
    event Action? PricesChanged;

    /// <summary>The current slot has no price: fetch now, at most once per <see cref="FetchPlanner.MissingSlotMinInterval"/>.</summary>
    void RequestFetchForMissingSlot();
}

/// <summary>
/// Keeps data/prices.json current: fetches today and tomorrow when <see cref="FetchPlanner"/> says so,
/// using one one-shot timer (no polling), and cross-checks a second source once a day.
/// </summary>
public sealed class PriceService : IPriceSource, IDisposable
{
    private readonly PriceFetcher _fetcher;
    private readonly PriceCacheStore _store;
    private readonly TimeProvider _time;
    private readonly Func<TimeSpan> _jitterSource;
    private readonly ILog _log;
    private readonly SemaphoreSlim _fetchGate = new(1, 1);
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lock = new();

    private PriceSeries _series = new();
    private PriceStatus _status = new(null, null, false, false, null);
    private DateTimeOffset? _lastAttemptUtc;
    private DateOnly? _lastCrossCheckDate;
    private DateOnly? _jitterDate;
    private TimeSpan _jitter;
    private ITimer? _timer;
    private bool _disposed;

    public PriceService(PriceFetcher fetcher, PriceCacheStore store, TimeProvider time, Func<TimeSpan> jitter, ILog log)
    {
        _fetcher = fetcher;
        _store = store;
        _time = time;
        _jitterSource = jitter;
        _log = log;
    }

    public event Action? PricesChanged;

    public PriceSeries Prices
    {
        get { lock (_lock) return _series.Clone(); }
    }

    public PriceStatus Status
    {
        get { lock (_lock) return _status; }
    }

    /// <summary>Loads the cache and its source, then fetches now if due, otherwise arms the timer.</summary>
    public void Start()
    {
        var cached = _store.LoadCache();
        lock (_lock)
        {
            _series = cached.Series;
            if (cached.FetchedUtc is not null)
                _status = _status with { LastProvider = cached.Provider, LastSuccessUtc = cached.FetchedUtc };
        }
        Rearm();
    }

    /// <summary>Recomputes the next fetch time, e.g. after resume or a clock change.</summary>
    public void Rearm()
    {
        DateTimeOffset next;
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            if (_disposed) return;
            next = FetchPlanner.NextFetchUtc(now, _series, _lastAttemptUtc, JitterFor(FinnishTime.LocalDate(now)));
            _timer?.Dispose();
            _timer = null;
            if (next > now)
            {
                _timer = _time.CreateTimer(_ => FireAndForget(), null, next - now, Timeout.InfiniteTimeSpan);
                return;
            }
        }
        FireAndForget();
    }

    public void RequestFetchForMissingSlot()
    {
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            if (_lastAttemptUtc is { } last && now - last < FetchPlanner.MissingSlotMinInterval) return;
        }
        FireAndForget();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_disposed) return;
            _disposed = true;
            _timer?.Dispose();
            _timer = null;
        }
        _stopping.Cancel();
    }

    private void FireAndForget() => _ = Task.Run(FetchAndRearmAsync);

    private async Task FetchAndRearmAsync()
    {
        var ct = _stopping.Token;
        try
        {
            await _fetchGate.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            await FetchOnceAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return;
        }
        catch (Exception ex)
        {
            _log.Error("Price fetch failed unexpectedly", ex);
        }
        finally
        {
            _fetchGate.Release();
        }

        try
        {
            PricesChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Error("PricesChanged handler failed", ex);
        }
        Rearm();
    }

    private async Task FetchOnceAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        var today = FinnishTime.LocalDate(now);
        var tomorrow = today.AddDays(1);
        lock (_lock)
        {
            // Re-check under the gate: a request queued behind a fetch that just ran is not needed.
            if (_lastAttemptUtc is { } last && now - last < FetchPlanner.MissingSlotMinInterval
                && FetchPlanner.NextFetchUtc(now, _series, last, JitterFor(today)) > now)
                return;
            _lastAttemptUtc = now;
        }

        var result = await _fetcher.FetchAsync(today, tomorrow, ct).ConfigureAwait(false);
        if (result is null)
        {
            lock (_lock) _status = _status with { AllProvidersFailed = true };
            return;
        }

        PriceSeries snapshot;
        lock (_lock)
        {
            _series.Merge(result.SpotExVat);
            _series.PruneBefore(FinnishTime.DayStartUtc(today.AddDays(-2)));
            snapshot = _series.Clone();
            _status = _status with { LastProvider = result.ProviderName, LastSuccessUtc = result.FetchedUtc, AllProvidersFailed = false };
        }
        _store.Save(snapshot, result.ProviderName, result.FetchedUtc);

        if (!snapshot.IsDayComplete(tomorrow) || _lastCrossCheckDate == today) return;

        var check = await _fetcher.CrossCheckAsync(result, today, tomorrow, ct).ConfigureAwait(false);
        if (check is null) return;
        _lastCrossCheckDate = today;
        var disagree = check is { ComparedSlots: > 0, Agrees: false };
        if (disagree)
            _log.Warn($"Price sources disagree: max diff {check.MaxDifference:0.###} c/kWh at {check.WorstSlotUtc:u}");
        lock (_lock) _status = _status with { SourcesDisagree = disagree, LastCrossCheck = check };
    }

    /// <summary>One random delay per Finnish day, so every rearm that day agrees on the daily fetch time.</summary>
    private TimeSpan JitterFor(DateOnly today)
    {
        if (_jitterDate != today)
        {
            _jitter = _jitterSource();
            _jitterDate = today;
        }
        return _jitter;
    }
}

namespace WattHash;

/// <summary>
/// One WattHash per user session: a named mutex (not persistent) plus an event that a second launch sets
/// to bring the first window to the front (spec §7.9).
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\WattHash.SingleInstance";
    private const string ActivateEventName = @"Local\WattHash.Activate";

    private readonly Mutex _mutex;
    private readonly EventWaitHandle _activate;
    private RegisteredWaitHandle? _wait;

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, MutexName, out var createdNew);
        IsFirst = createdNew;
        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
    }

    public bool IsFirst { get; }

    /// <summary>Called by a second launch before it exits.</summary>
    public void ActivateFirst() => _activate.Set();

    /// <summary>Runs <paramref name="callback"/> on a pool thread each time a second launch signals.</summary>
    public void OnActivateRequest(Action callback) =>
        _wait = ThreadPool.RegisterWaitForSingleObject(_activate, (_, _) => callback(), null, Timeout.Infinite, executeOnlyOnce: false);

    public void Dispose()
    {
        _wait?.Unregister(null);
        _activate.Dispose();
        if (IsFirst) _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}

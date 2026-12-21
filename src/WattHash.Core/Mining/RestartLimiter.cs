namespace WattHash.Core.Mining;

/// <summary>Stops crash-restart loops: the third crash within 10 minutes means "do not restart".</summary>
public sealed class RestartLimiter(TimeProvider time)
{
    public const int MaxCrashes = 3;
    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly Queue<DateTimeOffset> _crashes = new();
    private readonly Lock _lock = new();

    /// <summary>Records a crash now. False when it is the third within <see cref="Window"/>.</summary>
    public bool RecordCrashAndCanRestart()
    {
        var now = time.GetUtcNow();
        lock (_lock)
        {
            while (_crashes.Count > 0 && now - _crashes.Peek() >= Window) _crashes.Dequeue();
            _crashes.Enqueue(now);
            return _crashes.Count < MaxCrashes;
        }
    }

    public void Reset()
    {
        lock (_lock) _crashes.Clear();
    }
}

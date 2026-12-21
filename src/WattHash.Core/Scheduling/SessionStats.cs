namespace WattHash.Core.Scheduling;

/// <summary>Mining time and idle time since WattHash started (the session starts at construction).</summary>
public sealed class SessionStats(TimeProvider time)
{
    private readonly DateTimeOffset _sessionStart = time.GetUtcNow();
    private readonly Lock _lock = new();
    private TimeSpan _finishedRuns;
    private DateTimeOffset? _runStart;

    public void MinerStarted()
    {
        lock (_lock) _runStart ??= time.GetUtcNow();
    }

    public void MinerStopped()
    {
        lock (_lock)
        {
            if (_runStart is not { } start) return;
            _finishedRuns += time.GetUtcNow() - start;
            _runStart = null;
        }
    }

    public TimeSpan Runtime
    {
        get
        {
            lock (_lock) return _finishedRuns + (_runStart is { } start ? time.GetUtcNow() - start : TimeSpan.Zero);
        }
    }

    public TimeSpan Downtime => time.GetUtcNow() - _sessionStart - Runtime;
}

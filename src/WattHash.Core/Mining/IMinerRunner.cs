namespace WattHash.Core.Mining;

public enum MinerWindowMode { Normal, Minimized, Hidden }

public sealed record MinerLaunchSpec(string ExePath, string Flags, string WorkingDirectory, MinerWindowMode WindowMode);

public enum StopOutcome { NotRunning, Clean, Forced }

public sealed record MinerExit(int? RootExitCode, bool StopRequested, DateTimeOffset AtUtc);

public sealed class MinerStartException(string message, Exception? inner = null) : Exception(message, inner);

public interface IMinerRunner
{
    /// <summary>The miner's job still has live processes (the root or any child it started).</summary>
    bool IsRunning { get; }

    int? RootProcessId { get; }

    /// <summary>The process belongs to the miner WattHash started.</summary>
    bool IsOwnProcess(int processId);

    /// <exception cref="MinerStartException">Missing exe, a miner already running, or CreateProcess failure.</exception>
    void Start(MinerLaunchSpec spec);

    Task<StopOutcome> StopAsync(TimeSpan cleanTimeout, CancellationToken ct = default);

    /// <summary>Raised once per launch, on a background thread, when the last process of the miner's job has exited.</summary>
    event Action<MinerExit>? Exited;
}

using WattHash.Core.Logging;
using WattHash.Core.Settings;

namespace WattHash.Core.Gpu;

public enum RestoreMode { ToSnapshot, ToDriverDefaults }

public enum GpuSequence { FullRestore, Release, PrepareForMining }

public sealed record RestoreStep(string Name, bool Ok, string Message);

public sealed record RestoreReport(GpuSequence Sequence, DateTimeOffset AtUtc, IReadOnlyList<RestoreStep> Steps)
{
    public bool AllOk => Steps.All(s => s.Ok);
}

public interface IRestoreService
{
    /// <summary>The full restore: Stop, Exit, the leftover recovery at launch (spec §7.8).</summary>
    Task<RestoreReport> RestoreAsync(RestoreMode mode, CancellationToken ct = default);

    /// <summary>
    /// The release on entering Waiting or Failed: locks reset, power limit and graphics offset back to the snapshot,
    /// no restore command (spec §7.8).
    /// </summary>
    Task<RestoreReport> ReleaseAsync(CancellationToken ct = default);

    /// <summary>Right before a miner start: the same NVML steps as the release, without the wait.</summary>
    Task<RestoreReport> PrepareForMiningAsync(CancellationToken ct = default);
}

/// <summary>
/// The three GPU sequences of spec §7.8. Every step is recorded and a failing step never stops the later ones.
/// The power limit and the graphics offset are written only when they differ from the target; the memory offset
/// is never written. A GPU missing from the snapshot gets its driver defaults, with a warning step.
/// </summary>
public sealed class RestoreService(
    IGpuControl gpu, IProcessLauncher launcher, SnapshotStore store, Func<RestoreCommandSettings> restore, TimeProvider time, ILog log)
    : IRestoreService
{
    /// <summary>After the miner's job is empty, so the miner's own reset on exit can't overwrite what follows.</summary>
    private static readonly TimeSpan SettleDelay = TimeSpan.FromSeconds(2);

    private bool _noNvmlLogged;

    public async Task<RestoreReport> RestoreAsync(RestoreMode mode, CancellationToken ct = default)
    {
        await Task.Delay(SettleDelay, time, ct).ConfigureAwait(false);

        var steps = new StepLog(log, "GPU restore", quiet: false);
        if (NvmlAvailable(steps))
        {
            var snapshot = store.Load();
            foreach (var g in gpu.ReadPower())
            {
                steps.Add($"Reset locked clocks ({g.Name})", gpu.ResetLockedClocks(g.Uuid));
                ApplyTarget(g, TargetFor(g, snapshot, mode, steps), steps);
            }
        }

        RunRestoreCommand(steps);
        store.SetRestorePending(false);
        return steps.Report(GpuSequence.FullRestore, time.GetUtcNow());
    }

    public async Task<RestoreReport> ReleaseAsync(CancellationToken ct = default)
    {
        store.SetRestorePending(true);   // before any GPU write, so a crash after it is still restored at launch
        await Task.Delay(SettleDelay, time, ct).ConfigureAwait(false);
        return ToSnapshotWithoutCommand("GPU release", GpuSequence.Release);
    }

    public Task<RestoreReport> PrepareForMiningAsync(CancellationToken ct = default)
    {
        store.SetRestorePending(true);
        return Task.FromResult(ToSnapshotWithoutCommand("GPU prepare for mining", GpuSequence.PrepareForMining));
    }

    /// <summary>Reset the locks, then the power limit and graphics offset back to the snapshot; no restore command.</summary>
    private RestoreReport ToSnapshotWithoutCommand(string name, GpuSequence sequence)
    {
        var steps = new StepLog(log, name, quiet: false);
        if (NvmlAvailable(steps))
        {
            var snapshot = store.Load();
            foreach (var g in gpu.ReadPower())
            {
                steps.Add($"Reset locked clocks ({g.Name})", gpu.ResetLockedClocks(g.Uuid));
                ApplyTarget(g, TargetFor(g, snapshot, RestoreMode.ToSnapshot, steps), steps);
            }
        }

        return steps.Report(sequence, time.GetUtcNow());
    }

    private static (uint PowerLimitMw, int? OffsetMhz) TargetFor(GpuPowerInfo g, GpuSnapshotFile snapshot, RestoreMode mode, StepLog steps)
    {
        if (mode == RestoreMode.ToDriverDefaults) return (g.DefaultPowerLimitMw, 0);

        var saved = snapshot.Gpus.FirstOrDefault(s => string.Equals(s.Uuid, g.Uuid, StringComparison.OrdinalIgnoreCase));
        if (saved is not null) return (saved.PowerLimitMw, saved.GraphicsOffsetMhz);

        steps.Add($"Snapshot ({g.Name})", false, $"GPU {g.Name} not in snapshot — driver defaults used");
        return (g.DefaultPowerLimitMw, 0);
    }

    private void ApplyTarget(GpuPowerInfo g, (uint PowerLimitMw, int? OffsetMhz) target, StepLog steps)
    {
        // A null target (offset unknown at capture) or an unreadable current offset: nothing to compare, nothing written.
        if (target.OffsetMhz is { } wanted && gpu.ReadGraphicsOffsetMhz(g.Uuid) is { } current && current != wanted)
            steps.Add($"Graphics offset ({g.Name})", gpu.SetGraphicsOffset(g.Uuid, wanted));

        if (g.PowerLimitMw != target.PowerLimitMw)
            steps.Add($"Power limit ({g.Name})", gpu.SetPowerLimit(g.Uuid, target.PowerLimitMw));
    }

    private void RunRestoreCommand(StepLog steps)
    {
        var command = restore();
        if (!command.Enabled || string.IsNullOrWhiteSpace(command.ExePath)) return;

        var arguments = command.Arguments ?? "";
        var ok = launcher.TryLaunch(command.ExePath, arguments, out var error);
        steps.Add("Restore command", ok, ok
            ? $"Started {Path.GetFileName(command.ExePath)} {arguments}".TrimEnd()
            : $"Could not start {command.ExePath}: {error}");
    }

    private bool NvmlAvailable(StepLog steps)
    {
        if (gpu.IsAvailable) return true;

        steps.Add("NVML", true, "NVML not available: GPU steps skipped", writeLog: false);
        if (!_noNvmlLogged)
        {
            log.Info("NVIDIA driver (NVML) not available: GPU release and restore steps are skipped");
            _noNvmlLogged = true;
        }
        return false;
    }

    private sealed class StepLog(ILog log, string sequence, bool quiet)
    {
        private readonly List<RestoreStep> _steps = [];

        public void Add(string name, GpuOpResult result) => Add(name, result.Ok, result.Message);

        public void Add(string name, bool ok, string message, bool writeLog = true)
        {
            _steps.Add(new RestoreStep(name, ok, message));
            if (!writeLog) return;
            if (!ok) log.Warn($"{sequence}: {name}: {message}");
            else if (!quiet) log.Info($"{sequence}: {name}: {message}");
        }

        public RestoreReport Report(GpuSequence sequence, DateTimeOffset atUtc) => new(sequence, atUtc, _steps.ToList());
    }
}

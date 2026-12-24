using WattHash.Core.Logging;
using WattHash.Core.Settings;

namespace WattHash.Core.Gpu;

public enum RestoreMode { ToSnapshot, ToDriverDefaults }

public enum GpuSequence { FullRestore, Release, PrepareForMining }

public sealed record RestoreStep(string Name, bool Ok, string Message);

public sealed record RestoreReport(GpuSequence Sequence, DateTimeOffset AtUtc, IReadOnlyList<RestoreStep> Steps)
{
    public bool AllOk => Steps.All(s => s.Ok);

    /// <summary>The restore command was started (a release starts it only when RunOnPause is on).</summary>
    public bool CommandStarted => Steps.Any(s => s.Ok && s.Name == RestoreService.RestoreCommandStep);
}

public interface IRestoreService
{
    /// <summary>The full restore: Stop, Exit, the leftover recovery at launch (spec §7.8).</summary>
    Task<RestoreReport> RestoreAsync(RestoreMode mode, CancellationToken ct = default);

    /// <summary>
    /// The release on entering Waiting or Failed: locks reset, power limit and graphics offset back to the snapshot,
    /// then the restore command only if its RunOnPause option is on (spec §7.8).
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

    public const string RestoreCommandStep = "Restore command";

    private bool _noNvmlLogged;

    public async Task<RestoreReport> RestoreAsync(RestoreMode mode, CancellationToken ct = default)
    {
        await Task.Delay(SettleDelay, time, ct).ConfigureAwait(false);

        var steps = new StepLog(log, "GPU restore", quiet: false);
        var putBack = RestoreGpus(mode, steps);
        RunRestoreCommand(steps);
        // A card the driver couldn't reach or write was not put back: the marker is set, so the next launch restores
        // again and never takes what the miner left as the new snapshot.
        store.SetRestorePending(!putBack);
        return steps.Report(GpuSequence.FullRestore, time.GetUtcNow());
    }

    public async Task<RestoreReport> ReleaseAsync(CancellationToken ct = default)
    {
        store.SetRestorePending(true);   // before any GPU write, so a crash after it is still restored at launch
        await Task.Delay(SettleDelay, time, ct).ConfigureAwait(false);
        return ToSnapshot("GPU release", GpuSequence.Release, runCommand: restore().RunOnPause);
    }

    public Task<RestoreReport> PrepareForMiningAsync(CancellationToken ct = default)
    {
        store.SetRestorePending(true);
        return Task.FromResult(ToSnapshot("GPU prepare for mining", GpuSequence.PrepareForMining, runCommand: false));
    }

    /// <summary>Reset the locks, then the power limit and graphics offset back to the snapshot; then the restore command if asked.</summary>
    private RestoreReport ToSnapshot(string name, GpuSequence sequence, bool runCommand)
    {
        var steps = new StepLog(log, name, quiet: false);
        RestoreGpus(RestoreMode.ToSnapshot, steps);
        if (runCommand) RunRestoreCommand(steps);
        return steps.Report(sequence, time.GetUtcNow());
    }

    /// <summary>
    /// The NVML steps on every card. False when the driver is there but didn't start, couldn't read every card, or
    /// refused a power limit or offset. Those are written only when something changed them, so a refusal is not for ever;
    /// the clock reset is always sent and holds no value of the user's, so its failure is only reported.
    /// </summary>
    private bool RestoreGpus(RestoreMode mode, StepLog steps)
    {
        var nvml = Nvml(steps);
        if (nvml != NvmlState.Available) return nvml == NvmlState.NotInstalled;

        var snapshot = store.Load();
        var gpus = gpu.ReadPower(out var complete);
        var written = true;
        foreach (var g in gpus)
        {
            steps.Add($"Reset locked clocks ({g.Name})", gpu.ResetLockedClocks(g.Uuid));
            written &= ApplyTarget(g, TargetFor(g, snapshot, mode, steps), steps);
        }

        if (!complete)
        {
            steps.Add("NVML", false, "The NVIDIA driver (NVML) could not read every GPU: some GPU steps skipped");
            return false;
        }

        // The driver answered and doesn't have the card, so it was probably taken out: said, but not retried for ever.
        foreach (var gone in snapshot.Gpus.Where(s => !gpus.Any(g => string.Equals(g.Uuid, s.Uuid, StringComparison.OrdinalIgnoreCase))))
            steps.Add($"Snapshot ({gone.Name})", false, $"GPU {gone.Name} is in the snapshot, but the driver no longer lists it — not restored. If you took it out: Settings, GPU restore, Re-capture current GPU settings");
        return written;
    }

    private static (uint PowerLimitMw, int? OffsetMhz) TargetFor(GpuPowerInfo g, GpuSnapshotFile snapshot, RestoreMode mode, StepLog steps)
    {
        if (mode == RestoreMode.ToDriverDefaults) return (g.DefaultPowerLimitMw, 0);

        var saved = snapshot.Gpus.FirstOrDefault(s => string.Equals(s.Uuid, g.Uuid, StringComparison.OrdinalIgnoreCase));
        if (saved is not null) return (saved.PowerLimitMw, saved.GraphicsOffsetMhz);

        steps.Add($"Snapshot ({g.Name})", false, $"GPU {g.Name} not in snapshot — driver defaults used");
        return (g.DefaultPowerLimitMw, 0);
    }

    /// <summary>False when a write failed.</summary>
    private bool ApplyTarget(GpuPowerInfo g, (uint PowerLimitMw, int? OffsetMhz) target, StepLog steps)
    {
        var ok = true;
        // A null target (offset unknown at capture) or an unreadable current offset: nothing to compare, nothing written.
        if (target.OffsetMhz is { } wanted && gpu.ReadGraphicsOffsetMhz(g.Uuid) is { } current && current != wanted)
            ok &= steps.Add($"Graphics offset ({g.Name})", gpu.SetGraphicsOffset(g.Uuid, wanted));

        if (g.PowerLimitMw != target.PowerLimitMw)
            ok &= steps.Add($"Power limit ({g.Name})", gpu.SetPowerLimit(g.Uuid, target.PowerLimitMw));
        return ok;
    }

    private void RunRestoreCommand(StepLog steps)
    {
        var command = restore();
        if (!command.Enabled || string.IsNullOrWhiteSpace(command.ExePath)) return;

        var arguments = command.Arguments ?? "";
        var ok = launcher.TryLaunch(command.ExePath, arguments, out var error);
        steps.Add(RestoreCommandStep, ok, ok
            ? $"Started {Path.GetFileName(command.ExePath)} {arguments}".TrimEnd()
            : $"Could not start {command.ExePath}: {error}");
    }

    /// <summary>No NVIDIA driver is fine (nothing to manage); a driver that won't start is a failed step.</summary>
    private NvmlState Nvml(StepLog steps)
    {
        var state = gpu.State;
        switch (state)
        {
            case NvmlState.Available:
                break;
            case NvmlState.InitFailed:
                steps.Add("NVML", false, "The NVIDIA driver (NVML) did not respond: GPU steps skipped");
                break;
            default:
                steps.Add("NVML", true, "NVML not available: GPU steps skipped", writeLog: false);
                if (!_noNvmlLogged)
                {
                    log.Info("NVIDIA driver (NVML) not available: GPU release and restore steps are skipped");
                    _noNvmlLogged = true;
                }
                break;
        }
        return state;
    }

    private sealed class StepLog(ILog log, string sequence, bool quiet)
    {
        private readonly List<RestoreStep> _steps = [];

        /// <summary>Returns whether the step succeeded.</summary>
        public bool Add(string name, GpuOpResult result)
        {
            Add(name, result.Ok, result.Message);
            return result.Ok;
        }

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

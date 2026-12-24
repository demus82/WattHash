using WattHash.Core.Logging;

namespace WattHash.Core.Gpu;

public interface ISnapshotService
{
    bool HasSnapshot { get; }
    bool RestorePending { get; }
    /// <summary>False when nothing was saved: a restore is pending, or the driver didn't answer.</summary>
    bool Capture();
    void MarkRestorePending();
}

/// <summary>Takes the snapshot of the System state (spec §7.8). Reads the store on every call, because RestoreService clears the marker there.</summary>
public sealed class SnapshotService(IGpuControl gpu, SnapshotStore store, TimeProvider time, ILog log) : ISnapshotService
{
    public bool HasSnapshot => store.Exists;

    public bool RestorePending => store.Load().RestorePending;

    /// <summary>Never while a restore is pending: the GPU may still hold the miner's values.</summary>
    public bool Capture()
    {
        if (store.Load().RestorePending)
        {
            log.Warn("GPU snapshot not taken: a GPU restore is still pending");
            return false;
        }

        if (gpu.State == NvmlState.InitFailed)
        {
            // An empty list now would read as "no NVIDIA GPU" and send every later step to the driver defaults.
            log.Warn("GPU snapshot not taken: the NVIDIA driver (NVML) did not respond");
            return false;
        }

        var read = gpu.ReadPower(out var complete);
        if (!complete)
        {
            log.Warn("GPU snapshot not taken: the NVIDIA driver (NVML) could not read every GPU");
            return false;
        }

        var gpus = read
            .Select(g => new GpuPowerSnapshot(g.Uuid, g.Name, g.PowerLimitMw, gpu.ReadGraphicsOffsetMhz(g.Uuid)))
            .ToList();
        store.Save(new GpuSnapshotFile { TakenUtc = time.GetUtcNow(), Gpus = gpus, RestorePending = false });
        log.Info(gpus.Count == 0
            ? "GPU snapshot taken: no NVIDIA GPU found"
            : "GPU snapshot taken: " + string.Join("; ", gpus.Select(g =>
                $"{g.Name} power limit {g.PowerLimitMw / 1000.0:0.#} W, graphics offset {(g.GraphicsOffsetMhz is { } o ? $"{o:+0;-0;0} MHz" : "unknown")}")));
        return true;
    }

    public void MarkRestorePending() => store.SetRestorePending(true);
}

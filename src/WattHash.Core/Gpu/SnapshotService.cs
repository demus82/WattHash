using WattHash.Core.Logging;

namespace WattHash.Core.Gpu;

public interface ISnapshotService
{
    bool HasSnapshot { get; }
    bool RestorePending { get; }
    void Capture();
    void MarkRestorePending();
}

/// <summary>Takes the snapshot of the System state (spec §7.8). Reads the store on every call, because RestoreService clears the marker there.</summary>
public sealed class SnapshotService(IGpuControl gpu, SnapshotStore store, TimeProvider time, ILog log) : ISnapshotService
{
    public bool HasSnapshot => store.Exists;

    public bool RestorePending => store.Load().RestorePending;

    /// <summary>Never while a restore is pending: the GPU may still hold the miner's values.</summary>
    public void Capture()
    {
        if (store.Load().RestorePending)
        {
            log.Warn("GPU snapshot not taken: a GPU restore is still pending");
            return;
        }

        var gpus = gpu.ReadPower()
            .Select(g => new GpuPowerSnapshot(g.Uuid, g.Name, g.PowerLimitMw, gpu.ReadGraphicsOffsetMhz(g.Uuid)))
            .ToList();
        store.Save(new GpuSnapshotFile { TakenUtc = time.GetUtcNow(), Gpus = gpus, RestorePending = false });
        log.Info(gpus.Count == 0
            ? "GPU snapshot taken: no NVIDIA GPU found"
            : "GPU snapshot taken: " + string.Join("; ", gpus.Select(g =>
                $"{g.Name} power limit {g.PowerLimitMw / 1000.0:0.#} W, graphics offset {(g.GraphicsOffsetMhz is { } o ? $"{o:+0;-0;0} MHz" : "unknown")}")));
    }

    public void MarkRestorePending() => store.SetRestorePending(true);
}

namespace WattHash.Core.Gpu;

/// <summary>One GPU's settings before WattHash changed anything (spec §7.8). The offset is null where NVML can't read it.</summary>
public sealed record GpuPowerSnapshot(string Uuid, string Name, uint PowerLimitMw, int? GraphicsOffsetMhz);

/// <summary>data/gpu-snapshot.json: the snapshot plus the restore-pending marker.</summary>
public sealed class GpuSnapshotFile
{
    /// <summary>Null until a snapshot has been taken; a file holding only the marker has no capture time.</summary>
    public DateTimeOffset? TakenUtc { get; set; }

    public List<GpuPowerSnapshot> Gpus { get; set; } = [];

    /// <summary>Set before WattHash's first GPU change; cleared only after a full restore (spec §7.8).</summary>
    public bool RestorePending { get; set; }
}

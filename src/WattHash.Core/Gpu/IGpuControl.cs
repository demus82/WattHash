namespace WattHash.Core.Gpu;

public sealed record GpuPowerInfo(string Uuid, string Name, uint PowerLimitMw, uint DefaultPowerLimitMw);

public sealed record GpuOpResult(bool Ok, string Message);

/// <summary>The card's own lowest values. Used only by the Probe tool since the release replaced power saving (2026-12-21).</summary>
public sealed record GpuSavingValues(uint MinPowerLimitMw, uint MemoryClockMhz, uint GraphicsClockMhz);

/// <summary>Whether NVML can be used right now.</summary>
public enum NvmlState
{
    /// <summary>nvml.dll loads and nvmlInit_v2 succeeds.</summary>
    Available,

    /// <summary>nvml.dll is not there: no NVIDIA driver, so there is nothing to manage.</summary>
    NotInstalled,

    /// <summary>nvml.dll is there but nvmlInit_v2 fails, e.g. while the driver recovers from a crash: nothing can be read or written.</summary>
    InitFailed,
}

public interface IGpuControl
{
    NvmlState State { get; }

    /// <summary>
    /// The cards the driver could read; empty without a driver. <paramref name="complete"/> is false when there is a
    /// driver but it didn't start or couldn't read every card: a missing card then doesn't mean it is gone.
    /// </summary>
    IReadOnlyList<GpuPowerInfo> ReadPower(out bool complete);

    /// <summary>nvmlDeviceResetGpuLockedClocks + nvmlDeviceResetMemoryLockedClocks.</summary>
    GpuOpResult ResetLockedClocks(string uuid);

    GpuOpResult SetPowerLimit(string uuid, uint milliwatts);

    /// <summary>
    /// The minimum power limit, the lowest supported memory clock, and the lowest supported graphics clock at that
    /// memory clock. Null when the GPU isn't found or any of them can't be read.
    /// </summary>
    GpuSavingValues? ReadSavingValues(string uuid);

    /// <summary>The P0 graphics clock offset as NVML sees it; null when not supported or the GPU isn't found.</summary>
    int? ReadGraphicsOffsetMhz(string uuid);

    /// <summary>Sets the P0 graphics clock offset. There is deliberately no memory-offset write (spec §7.8).</summary>
    GpuOpResult SetGraphicsOffset(string uuid, int mhz);

    /// <summary>Locks the memory clock, then the graphics clock, each to a single value.</summary>
    GpuOpResult LockClocks(string uuid, uint memoryMhz, uint graphicsMhz);
}

using WattHash.Core.Gpu;
using WattHash.Core.Pricing;
using WattHash.Core.Scheduling;

namespace WattHash.Core.Control;

/// <summary>
/// What the main window shows. <paramref name="GpuSinceUtc"/> is when the GPU entered its current state: the release,
/// the miner start, or the full restore.
/// </summary>
public sealed record ControllerState(
    Mode Mode,
    bool Failed,
    bool MinerRunning,
    GpuMode Gpu,
    DateTimeOffset? GpuSinceUtc,
    string StatusText,
    string? InfoText,
    IReadOnlyList<UiWarning> Warnings,
    DashboardData? Dashboard,
    PriceStatus PriceStatus,
    RestoreReport? LastGpuReport,
    TimeSpan Runtime,
    TimeSpan Downtime,
    bool CanRecapture,
    bool CanRetryRestore);

using WattHash.Core.Logging;
using static WattHash.Core.Gpu.NvmlNative;

namespace WattHash.Core.Gpu;

/// <summary>
/// Each public call runs nvmlInit_v2, the operation, then nvmlShutdown, so NVML stays unloaded between calls.
/// GPUs are found by UUID, because indexes can change between boots.
/// </summary>
public sealed unsafe class NvmlGpuControl : IGpuControl
{
    private readonly ILog _log;
    private readonly Lock _gate = new();

    public NvmlGpuControl(ILog log) => _log = log;

    public bool IsAvailable => Session(() => true, fallback: false);

    public IReadOnlyList<GpuPowerInfo> ReadPower() => Session(() =>
    {
        var list = new List<GpuPowerInfo>();
        foreach (var device in Devices())
        {
            var uuid = ReadString(device, uuid: true);
            if (uuid.Length == 0) continue;
            nvmlDeviceGetPowerManagementLimit(device, out var limit);
            nvmlDeviceGetPowerManagementDefaultLimit(device, out var defaultLimit);
            list.Add(new GpuPowerInfo(uuid, ReadString(device, uuid: false), limit, defaultLimit));
        }
        return (IReadOnlyList<GpuPowerInfo>)list;
    }, fallback: []);

    public GpuOpResult ResetLockedClocks(string uuid) => OnDevice(uuid, device =>
    {
        var gpu = nvmlDeviceResetGpuLockedClocks(device);
        var mem = nvmlDeviceResetMemoryLockedClocks(device);
        // NotSupported just means there was nothing to reset on this GPU or driver.
        var ok = gpu is Success or NotSupported && mem is Success or NotSupported;
        return new GpuOpResult(ok, ok ? "Locked clocks reset" : $"Reset locked clocks: graphics {ErrorText(gpu)}, memory {ErrorText(mem)}");
    });

    public GpuOpResult SetPowerLimit(string uuid, uint milliwatts) => OnDevice(uuid, device =>
    {
        var rc = nvmlDeviceSetPowerManagementLimit(device, milliwatts);
        return rc == Success
            ? new GpuOpResult(true, $"Power limit set to {milliwatts / 1000.0:0.#} W")
            : new GpuOpResult(false, $"Set power limit: {ErrorText(rc)}");
    });

    public GpuSavingValues? ReadSavingValues(string uuid) => OnDevice(uuid, device =>
    {
        if (nvmlDeviceGetPowerManagementLimitConstraints(device, out var minLimit, out _) != Success) return null;

        var memoryClocks = ReadClockList((ref uint count, uint* clocks) => nvmlDeviceGetSupportedMemoryClocks(device, ref count, clocks));
        if (memoryClocks is null) return null;
        var memory = memoryClocks.Min();

        var graphicsClocks = ReadClockList((ref uint count, uint* clocks) => nvmlDeviceGetSupportedGraphicsClocks(device, memory, ref count, clocks));
        return graphicsClocks is null ? null : new GpuSavingValues(minLimit, memory, graphicsClocks.Min());
    }, notFound: (GpuSavingValues?)null, unavailable: null);

    public int? ReadGraphicsOffsetMhz(string uuid) => OnDevice(uuid, device =>
    {
        var info = new NvmlClockOffset { Version = NvmlClockOffset.CurrentVersion, Type = ClockGraphics, Pstate = 0 };
        return nvmlDeviceGetClockOffsets(device, ref info) == Success ? info.ClockOffsetMHz : (int?)null;
    }, notFound: null, unavailable: null);

    public GpuOpResult SetGraphicsOffset(string uuid, int mhz) => OnDevice(uuid, device =>
    {
        var info = new NvmlClockOffset { Version = NvmlClockOffset.CurrentVersion, Type = ClockGraphics, Pstate = 0, ClockOffsetMHz = mhz };
        var rc = nvmlDeviceSetClockOffsets(device, ref info);
        return rc == Success
            ? new GpuOpResult(true, $"Graphics clock offset set to {mhz:+0;-0;0} MHz")
            : new GpuOpResult(false, $"Set graphics clock offset: {ErrorText(rc)}");
    });

    public GpuOpResult LockClocks(string uuid, uint memoryMhz, uint graphicsMhz) => OnDevice(uuid, device =>
    {
        // Both are attempted even if the first fails; the result names each one.
        var memory = nvmlDeviceSetMemoryLockedClocks(device, memoryMhz, memoryMhz);
        var graphics = nvmlDeviceSetGpuLockedClocks(device, graphicsMhz, graphicsMhz);
        var ok = memory == Success && graphics == Success;
        return new GpuOpResult(ok, ok
            ? $"Clocks locked: memory {memoryMhz} MHz, graphics {graphicsMhz} MHz"
            : $"Lock clocks: memory {ErrorText(memory)}, graphics {ErrorText(graphics)}");
    });

    private unsafe delegate int ClockListCall(ref uint count, uint* clocks);

    /// <summary>NVML clock lists: start with 128 entries, grow once if NVML asks for more.</summary>
    private static unsafe uint[]? ReadClockList(ClockListCall call)
    {
        var capacity = 128u;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var clocks = new uint[capacity];
            var count = capacity;
            int rc;
            fixed (uint* p = clocks) rc = call(ref count, p);
            if (rc == InsufficientSize && count > capacity && count <= 4096)
            {
                capacity = count;
                continue;
            }
            return rc == Success && count > 0 ? clocks[..(int)Math.Min(count, capacity)] : null;
        }
        return null;
    }

    private GpuOpResult OnDevice(string uuid, Func<nint, GpuOpResult> op) =>
        OnDevice(uuid, op, notFound: new GpuOpResult(false, $"GPU {uuid} not found"), unavailable: new GpuOpResult(false, "NVIDIA driver (NVML) not available"));

    private T OnDevice<T>(string uuid, Func<nint, T> op, T notFound, T unavailable) => Session(() =>
    {
        foreach (var device in Devices())
        {
            if (string.Equals(ReadString(device, uuid: true), uuid, StringComparison.OrdinalIgnoreCase))
                return op(device);
        }
        return notFound;
    }, fallback: unavailable);

    private static IEnumerable<nint> Devices()
    {
        if (nvmlDeviceGetCount_v2(out var count) != Success) yield break;
        for (uint i = 0; i < count; i++)
        {
            if (nvmlDeviceGetHandleByIndex_v2(i, out var device) == Success)
                yield return device;
        }
    }

    private T Session<T>(Func<T> body, T fallback)
    {
        lock (_gate)
        {
            int init;
            try
            {
                init = nvmlInit_v2();
            }
            catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
            {
                return fallback;
            }

            if (init != Success)
            {
                _log.Warn($"NVML init failed: {ErrorText(init)}");
                return fallback;
            }

            try
            {
                return body();
            }
            finally
            {
                nvmlShutdown();
            }
        }
    }
}

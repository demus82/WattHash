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

    public NvmlState State
    {
        get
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
                    return NvmlState.NotInstalled;
                }

                if (init != Success)
                {
                    _log.Warn($"NVML init failed: {ErrorText(init)}");
                    return NvmlState.InitFailed;
                }
                nvmlShutdown();
                return NvmlState.Available;
            }
        }
    }

    public bool IsAvailable => State == NvmlState.Available;

    public IReadOnlyList<GpuPowerInfo> ReadPower() => ReadPower(out _);

    public IReadOnlyList<GpuPowerInfo> ReadPower(out bool complete)
    {
        // The fallback is "not complete"; only a PC with no NVIDIA driver at all counts as a complete, empty answer.
        var (list, all) = Session(() =>
        {
            var read = new List<GpuPowerInfo>();
            var devices = Devices(out var allRead);
            foreach (var device in devices)
            {
                var uuid = ReadString(device, uuid: true);
                var rc = nvmlDeviceGetPowerManagementLimit(device, out var limit);
                // NotSupported is an answer (some laptop cards have no power limit); any other error is not.
                if (uuid.Length == 0 || rc is not (Success or NotSupported))
                {
                    _log.Warn($"NVML could not read a GPU: {(uuid.Length == 0 ? "no UUID" : ErrorText(rc))}");
                    allRead = false;
                    continue;
                }
                nvmlDeviceGetPowerManagementDefaultLimit(device, out var defaultLimit);
                read.Add(new GpuPowerInfo(uuid, ReadString(device, uuid: false), limit, defaultLimit));
            }
            return ((IReadOnlyList<GpuPowerInfo>)read, allRead);
        }, fallback: ([], false));

        complete = all || (list.Count == 0 && State == NvmlState.NotInstalled);
        return list;
    }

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
        foreach (var device in Devices(out _))
        {
            if (string.Equals(ReadString(device, uuid: true), uuid, StringComparison.OrdinalIgnoreCase))
                return op(device);
        }
        return notFound;
    }, fallback: unavailable);

    /// <summary>The cards NVML hands out; <paramref name="complete"/> is false when it couldn't count them or open one (e.g. a lost GPU).</summary>
    private List<nint> Devices(out bool complete)
    {
        var devices = new List<nint>();
        var rc = nvmlDeviceGetCount_v2(out var count);
        complete = rc == Success;
        if (!complete)
        {
            _log.Warn($"NVML could not list the GPUs: {ErrorText(rc)}");
            return devices;
        }

        for (uint i = 0; i < count; i++)
        {
            rc = nvmlDeviceGetHandleByIndex_v2(i, out var device);
            if (rc == Success)
            {
                devices.Add(device);
                continue;
            }
            _log.Warn($"NVML could not open GPU {i}: {ErrorText(rc)}");
            complete = false;
        }
        return devices;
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

using System.Runtime.InteropServices;

namespace WattHash.Core.Gpu;

[StructLayout(LayoutKind.Sequential)]
public struct NvmlClockOffset
{
    public uint Version;
    public int Type;            // 0 = graphics, 2 = memory (nvmlClockType_t)
    public int Pstate;          // 0 = P0
    public int ClockOffsetMHz;
    public int MinClockOffsetMHz;
    public int MaxClockOffsetMHz;

    public static unsafe uint CurrentVersion => (uint)sizeof(NvmlClockOffset) | (1u << 24);
}

/// <summary>Public NVML API only, loaded from System32 (the driver installs nvml.dll there). Every function returns 0 on success.</summary>
public static unsafe partial class NvmlNative
{
    public const int Success = 0;
    public const int NotSupported = 3;
    public const int NoPermission = 4;
    public const int InsufficientSize = 7;

    /// <summary>nvmlClockType_t values for <see cref="NvmlClockOffset.Type"/>.</summary>
    public const int ClockGraphics = 0;
    public const int ClockMemory = 2;
    public const uint StringLength = 96;

    private const string Dll = "nvml.dll";

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlInit_v2();

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlShutdown();

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial nint nvmlErrorString(int result);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetCount_v2(out uint count);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetHandleByIndex_v2(uint index, out nint device);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetUUID(nint device, byte* uuid, uint length);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetName(nint device, byte* name, uint length);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetPowerManagementLimit(nint device, out uint limitMw);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetPowerManagementDefaultLimit(nint device, out uint defaultLimitMw);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceSetPowerManagementLimit(nint device, uint limitMw);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceResetGpuLockedClocks(nint device);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceResetMemoryLockedClocks(nint device);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetClockOffsets(nint device, ref NvmlClockOffset info);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceSetClockOffsets(nint device, ref NvmlClockOffset info);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetPowerManagementLimitConstraints(nint device, out uint minLimitMw, out uint maxLimitMw);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetSupportedMemoryClocks(nint device, ref uint count, uint* clocksMhz);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceGetSupportedGraphicsClocks(nint device, uint memoryClockMhz, ref uint count, uint* clocksMhz);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceSetMemoryLockedClocks(nint device, uint minMhz, uint maxMhz);

    [LibraryImport(Dll)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    public static partial int nvmlDeviceSetGpuLockedClocks(nint device, uint minMhz, uint maxMhz);

    public static string ErrorText(int result)
    {
        try
        {
            var p = nvmlErrorString(result);
            return p == 0 ? $"NVML error {result}" : $"{Marshal.PtrToStringAnsi(p)} ({result})";
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return $"NVML error {result}";
        }
    }

    public static string ReadString(nint device, bool uuid)
    {
        var buffer = stackalloc byte[(int)StringLength];
        var rc = uuid ? nvmlDeviceGetUUID(device, buffer, StringLength) : nvmlDeviceGetName(device, buffer, StringLength);
        return rc == Success ? Marshal.PtrToStringAnsi((nint)buffer) ?? "" : "";
    }
}

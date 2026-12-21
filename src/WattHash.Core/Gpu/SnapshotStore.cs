using System.Text.Json;
using WattHash.Core.Logging;
using WattHash.Core.Settings;

namespace WattHash.Core.Gpu;

/// <summary>
/// data/gpu-snapshot.json. A corrupt or unreadable file loads as "restore pending, no snapshot" (Review Focus 5),
/// so the next launch takes the driver-defaults restore instead of trusting values it can't read.
/// </summary>
public sealed class SnapshotStore(AppPaths paths, ILog log)
{
    private bool _corruptLogged;

    /// <summary>A snapshot was taken: the file reads and has a capture time. A marker-only or corrupt file is not one.</summary>
    public bool Exists => TryRead(out var file) && file?.TakenUtc is not null;

    public GpuSnapshotFile Load()
    {
        if (!TryRead(out var file)) return new GpuSnapshotFile { RestorePending = true };
        return file ?? new GpuSnapshotFile();
    }

    public void Save(GpuSnapshotFile f) =>
        AtomicFile.WriteAllText(paths.SnapshotFile, JsonSerializer.Serialize(f, WattHashJsonContext.Default.GpuSnapshotFile));

    /// <summary>Sets or clears the marker, keeping the snapshot. Writes only when the value changes.</summary>
    public void SetRestorePending(bool pending)
    {
        var file = Load();
        if (file.RestorePending == pending && File.Exists(paths.SnapshotFile)) return;
        file.RestorePending = pending;
        Save(file);
    }

    /// <summary>False when the file exists but can't be read; true with a null file when there is no file.</summary>
    private bool TryRead(out GpuSnapshotFile? file)
    {
        file = null;
        if (!File.Exists(paths.SnapshotFile)) return true;
        try
        {
            file = JsonSerializer.Deserialize(File.ReadAllText(paths.SnapshotFile), WattHashJsonContext.Default.GpuSnapshotFile);
            if (file is null) return Corrupt(null);
            file.Gpus = (file.Gpus ?? []).Where(g => g is not null && !string.IsNullOrEmpty(g.Uuid)).ToList();
            return true;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            file = null;
            return Corrupt(ex);
        }
    }

    private bool Corrupt(Exception? ex)
    {
        if (!_corruptLogged)
        {
            log.Error("The GPU snapshot file can't be read; treating it as \"restore pending, no snapshot\"", ex);
            _corruptLogged = true;
        }
        return false;
    }
}

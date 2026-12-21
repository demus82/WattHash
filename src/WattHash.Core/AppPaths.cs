namespace WattHash.Core;

/// <summary>
/// Every file WattHash writes lives under the folder that holds WattHash.exe,
/// so deleting that folder removes the program completely.
/// </summary>
public sealed class AppPaths
{
    public AppPaths(string root)
    {
        Root = root;
        DataDir = Path.Combine(root, "data");
        LogsDir = Path.Combine(root, "logs");
        SettingsFile = Path.Combine(DataDir, "settings.json");
        PricesFile = Path.Combine(DataDir, "prices.json");
        SnapshotFile = Path.Combine(DataDir, "gpu-snapshot.json");
    }

    public static AppPaths ForExeFolder() => new(AppContext.BaseDirectory);

    public string Root { get; }
    public string DataDir { get; }
    public string LogsDir { get; }
    public string SettingsFile { get; }
    public string PricesFile { get; }
    public string SnapshotFile { get; }

    /// <summary>Creates data/ and logs/ and proves the folder is writable. Throws IOException or UnauthorizedAccessException.</summary>
    public void EnsureWritable()
    {
        Directory.CreateDirectory(DataDir);
        Directory.CreateDirectory(LogsDir);
        var probe = Path.Combine(DataDir, $".write-probe-{Environment.ProcessId}");
        File.WriteAllText(probe, "ok");
        File.Delete(probe);
    }
}

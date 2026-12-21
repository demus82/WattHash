using Microsoft.Win32;

namespace WattHash.Core.Gpu;

/// <summary>Finds MSI Afterburner for the default restore command. Reads the registry only; never writes it.</summary>
public static class AfterburnerLocator
{
    /// <summary><c>-m</c> starts Afterburner minimised, so applying Profile 1 opens no window (spec §8.1 check 8).</summary>
    public const string DefaultArguments = "-m -Profile1";

    private const string ExeName = "MSIAfterburner.exe";
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    public static string? Find() => Find(
        ReadUninstallEntries(),
        [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles)],
        File.Exists);

    /// <summary>The uninstall entry's folder first, then the default install folders in the order given.</summary>
    internal static string? Find(
        IEnumerable<(string? DisplayName, string? UninstallString)> uninstallEntries, IEnumerable<string?> programFilesDirs, Func<string, bool> fileExists)
    {
        foreach (var (displayName, uninstallString) in uninstallEntries)
        {
            if (displayName is null || !displayName.StartsWith("MSI Afterburner", StringComparison.OrdinalIgnoreCase)) continue;
            if (FolderOf(uninstallString) is not { } folder) continue;
            var exe = Path.Combine(folder, ExeName);
            if (fileExists(exe)) return exe;
        }

        foreach (var root in programFilesDirs)
        {
            if (string.IsNullOrEmpty(root)) continue;
            var exe = Path.Combine(root, "MSI Afterburner", ExeName);
            if (fileExists(exe)) return exe;
        }

        return null;
    }

    /// <summary>The folder of an uninstall command such as <c>"C:\x\uninstall.exe" /S</c> or <c>C:\x\uninstall.exe</c>.</summary>
    private static string? FolderOf(string? uninstallString)
    {
        if (string.IsNullOrWhiteSpace(uninstallString)) return null;

        var s = uninstallString.Trim();
        string path;
        if (s.StartsWith('"'))
        {
            var end = s.IndexOf('"', 1);
            path = end > 1 ? s[1..end] : s.Trim('"');
        }
        else
        {
            var exeEnd = s.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
            path = exeEnd >= 0 ? s[..(exeEnd + 4)] : s;
        }

        try
        {
            var folder = Path.GetDirectoryName(path);
            return string.IsNullOrEmpty(folder) ? null : folder;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static List<(string?, string?)> ReadUninstallEntries()
    {
        var entries = new List<(string?, string?)>();
        foreach (var view in new[] { RegistryView.Registry64, RegistryView.Registry32 })
        {
            try
            {
                using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view);
                using var uninstall = root.OpenSubKey(UninstallKey);
                if (uninstall is null) continue;
                foreach (var name in uninstall.GetSubKeyNames())
                {
                    using var key = uninstall.OpenSubKey(name);
                    entries.Add((key?.GetValue("DisplayName") as string, key?.GetValue("UninstallString") as string));
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
            {
                // An unreadable view just contributes nothing; the default install folders are still tried.
            }
        }
        return entries;
    }
}

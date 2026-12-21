using System.ComponentModel;
using System.Diagnostics;

namespace WattHash.Core.Gpu;

public interface IProcessLauncher
{
    bool TryLaunch(string exePath, string arguments, out string error);
}

/// <summary>
/// Starts the restore command the way it was tested with Afterburner on 2026-12-19 (spec §8.1 check 8): ShellExecute,
/// a normal window, the program's own folder. Fire and forget: never waits for the program or its process tree,
/// because Afterburner keeps running.
/// </summary>
public sealed class ProcessLauncher : IProcessLauncher
{
    public bool TryLaunch(string exePath, string arguments, out string error)
    {
        error = "";
        if (!File.Exists(exePath))
        {
            error = $"{exePath} not found";
            return false;
        }

        try
        {
            // Null when ShellExecute handed the command to a process that was already running; that still counts.
            using var process = Process.Start(new ProcessStartInfo(exePath, arguments)
            {
                UseShellExecute = true,
                WindowStyle = ProcessWindowStyle.Normal,
                WorkingDirectory = Path.GetDirectoryName(exePath) ?? "",
            });
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            error = ex.Message;
            return false;
        }
    }
}

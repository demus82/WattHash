using System.Diagnostics;

namespace WattHash;

/// <summary>
/// Opens a web link or a folder through Explorer (spec §7.9). WattHash runs elevated; Explorer hands the request to the
/// signed-in user's own shell, so the browser doesn't run as administrator.
/// </summary>
internal static class ShellOpen
{
    public static ProcessStartInfo StartInfo(string target)
    {
        // By full path: an elevated process must not pick up an explorer.exe from the app folder.
        var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"))
        {
            UseShellExecute = false,
        };
        info.ArgumentList.Add(target);
        return info;
    }

    public static void Open(string target)
    {
        using var process = Process.Start(StartInfo(target));
    }
}

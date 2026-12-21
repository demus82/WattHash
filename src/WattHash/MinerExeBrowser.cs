using WattHash.Core.Settings;

namespace WattHash;

/// <summary>
/// "Select the program" dialog (spec §7.6): opens in the nearest folder that still exists, because miners update into
/// new version folders, filters *.exe and pre-fills the old file name. Returns only the new path; flags are never touched.
/// </summary>
internal static class MinerExeBrowser
{
    public static string? Browse(IWin32Window owner, string currentPath) => Browse(owner, currentPath, "Select the miner program");

    public static string? Browse(IWin32Window owner, string currentPath, string title)
    {
        using var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = "Programs (*.exe)|*.exe",
            CheckFileExists = true,
            RestoreDirectory = true,
        };

        if (PathHelper.NearestExistingDirectory(currentPath, Directory.Exists) is { } folder) dialog.InitialDirectory = folder;
        try
        {
            var name = Path.GetFileName(currentPath);
            if (!string.IsNullOrEmpty(name)) dialog.FileName = name;
        }
        catch (ArgumentException)
        {
            // a hand-edited path with invalid characters: open without a file name
        }

        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.FileName : null;
    }

    /// <summary>A folder picker for the optional working folder.</summary>
    public static string? BrowseFolder(IWin32Window owner, string currentFolder)
    {
        using var dialog = new FolderBrowserDialog { Description = "Select the working folder", UseDescriptionForTitle = true };
        if (PathHelper.NearestExistingDirectory(currentFolder, Directory.Exists) is { } folder) dialog.InitialDirectory = folder;
        return dialog.ShowDialog(owner) == DialogResult.OK ? dialog.SelectedPath : null;
    }
}

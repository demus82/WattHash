namespace WattHash.Core.Settings;

public static class PathHelper
{
    /// <summary>
    /// The closest folder that still exists on the way up from <paramref name="path"/>: where the
    /// "select the miner" dialog opens after an update moved the miner to a new folder.
    /// </summary>
    public static string? NearestExistingDirectory(string path, Func<string, bool> dirExists)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        string? dir;
        try
        {
            dir = dirExists(path) ? path : Path.GetDirectoryName(path);
            while (!string.IsNullOrEmpty(dir))
            {
                if (dirExists(dir)) return dir;
                dir = Path.GetDirectoryName(dir);
            }
        }
        catch (ArgumentException)
        {
            // invalid characters in a hand-edited path
        }
        return null;
    }
}

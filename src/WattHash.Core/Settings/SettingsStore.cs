using System.Text.Json;
using WattHash.Core.Logging;

namespace WattHash.Core.Settings;

/// <summary>data/settings.json. A corrupt file is kept as settings.json.bad-&lt;local time&gt; and defaults are used.</summary>
public sealed class SettingsStore(AppPaths paths, TimeProvider time, ILog log)
{
    public AppSettings Load()
    {
        if (!File.Exists(paths.SettingsFile)) return new AppSettings();

        AppSettings? settings;
        try
        {
            settings = JsonSerializer.Deserialize(File.ReadAllText(paths.SettingsFile), WattHashJsonContext.Default.AppSettings);
        }
        catch (JsonException ex)
        {
            var bad = $"{paths.SettingsFile}.bad-{time.GetLocalNow():yyyyMMddHHmmss}";
            log.Error($"Settings file is corrupt; kept as {Path.GetFileName(bad)} and using defaults", ex);
            try { File.Move(paths.SettingsFile, bad, overwrite: true); }
            catch (IOException moveEx) { log.Error("Could not rename the corrupt settings file", moveEx); }
            return new AppSettings();
        }

        return Normalize(settings ?? new AppSettings());
    }

    public void Save(AppSettings settings) =>
        AtomicFile.WriteAllText(paths.SettingsFile, JsonSerializer.Serialize(settings, WattHashJsonContext.Default.AppSettings));

    /// <summary>JSON can null out any section; restore defaults there and clamp ranges.</summary>
    private static AppSettings Normalize(AppSettings s)
    {
        s.Costs ??= new CostSettings();
        s.Costs.Country ??= "FI";
        s.Restore ??= new RestoreCommandSettings();
        s.Restore.Arguments ??= "";
        s.Profiles = (s.Profiles ?? []).Where(p => p is not null).ToList();
        foreach (var p in s.Profiles)
        {
            p.Name ??= "";
            p.ExePath ??= "";
            p.Flags ??= "";
        }
        s.Costs.MinCheapRunMinutes = CostSettings.NormalizeMinCheapRunMinutes(s.Costs.MinCheapRunMinutes);
        s.StopTimeoutSeconds = Math.Clamp(s.StopTimeoutSeconds, AppSettings.MinStopTimeoutSeconds, AppSettings.MaxStopTimeoutSeconds);
        return s;
    }
}

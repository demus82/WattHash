using System.Text.Json;
using System.Text.Json.Serialization;
using WattHash.Core.Mining;

namespace WattHash.Core.Settings;

public sealed class AppSettings
{
    public const int MinStopTimeoutSeconds = 5;
    public const int MaxStopTimeoutSeconds = 120;

    public CostSettings Costs { get; set; } = new();
    public List<MinerProfile> Profiles { get; set; } = [];
    public Guid? ActiveProfileId { get; set; }
    public MinerWindowMode MinerWindow { get; set; } = MinerWindowMode.Minimized;

    /// <summary>How long a clean Ctrl+C stop may take before the miner is terminated. Clamped to 5..120 on load.</summary>
    public int StopTimeoutSeconds { get; set; } = 20;

    public RestoreCommandSettings Restore { get; set; } = new();

    /// <summary>True once the first-run Afterburner detection has run, so it is asked only once.</summary>
    public bool RestoreDetected { get; set; }

    [JsonIgnore]
    public MinerProfile? ActiveProfile => Profiles.FirstOrDefault(p => p.Id == ActiveProfileId);

    /// <summary>An independent copy (JSON round trip): a dialog edits the copy, and OK replaces the instance in use.</summary>
    public AppSettings DeepCopy() =>
        JsonSerializer.Deserialize(JsonSerializer.Serialize(this, WattHashJsonContext.Default.AppSettings), WattHashJsonContext.Default.AppSettings)
        ?? new AppSettings();
}

using System.Text.Json.Serialization;

namespace WattHash.Core.Settings;

public sealed class MinerProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public string ExePath { get; set; } = "";

    /// <summary>Passed to the miner verbatim. Never rewritten without the user's action.</summary>
    public string Flags { get; set; } = "";

    /// <summary>Empty means the exe's own folder.</summary>
    public string? WorkingDirectory { get; set; }

    [JsonIgnore]
    public string EffectiveWorkingDirectory =>
        string.IsNullOrWhiteSpace(WorkingDirectory) ? Path.GetDirectoryName(ExePath) ?? "" : WorkingDirectory;
}

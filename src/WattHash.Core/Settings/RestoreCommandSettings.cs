namespace WattHash.Core.Settings;

/// <summary>A program run on Stop and Exit to re-apply the user's GPU tuning, e.g. MSIAfterburner.exe -m -Profile1 (spec §7.8).</summary>
public sealed class RestoreCommandSettings
{
    public bool Enabled { get; set; }
    public string? ExePath { get; set; }
    public string Arguments { get; set; } = Gpu.AfterburnerLocator.DefaultArguments;

    /// <summary>Also run the command after each release, when mining pauses (owner's option, spec §7.8). Off by default.</summary>
    public bool RunOnPause { get; set; }
}

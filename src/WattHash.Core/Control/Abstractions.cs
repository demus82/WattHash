using WattHash.Core.Costs;
using WattHash.Core.Gpu;
using WattHash.Core.Logging;
using WattHash.Core.Mining;
using WattHash.Core.Pricing;
using WattHash.Core.Settings;

namespace WattHash.Core.Control;

public enum Mode { Stopped, Auto, Override }

public enum UiWarningKind
{
    ThresholdNotSet,
    MinerMissing,
    MinerStartFailed,
    ForeignMinerRunning,
    RestorePending,
    MinerFailing,
    NoPriceData,
    PriceSourcesDisagree,
    RestoreFailed,
}

public sealed record UiWarning(UiWarningKind Kind, string Text);

public enum ForeignMinerChoice { StopMiner, Cancel }

/// <summary>Questions the controller asks the user. The UI shows them on its own thread.</summary>
public interface IUserPrompt
{
    Task<ForeignMinerChoice> AskStopForeignMinerAsync(ForeignMiner miner);
    Task<bool> AskRestartWithNewProfileAsync(string profileName);
}

/// <summary>Tray notifications. The controller calls it once per warning kind until that warning clears.</summary>
public interface INotifier
{
    void Notify(UiWarning warning);
}

public enum GpuMode { System, Mining, Released }

public sealed record ControllerDependencies(
    TimeProvider Time,
    IMinerRunner Miner,
    IRestoreService Restore,
    ISnapshotService Snapshots,
    IForeignMinerDetector Foreign,
    IUserPrompt Prompt,
    INotifier Notifier,
    IPriceSource Prices,
    Func<AppSettings> Settings,
    ICountryCostModel CostModel,
    Func<string, bool> FileExists,
    ILog Log);

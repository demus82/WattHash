using WattHash.Core;
using WattHash.Core.Control;
using WattHash.Core.Costs;
using WattHash.Core.Gpu;
using WattHash.Core.Logging;
using WattHash.Core.Mining;
using WattHash.Core.Pricing;
using WattHash.Core.Pricing.Providers;
using WattHash.Core.Settings;

namespace WattHash;

/// <summary>The settings in use. The controller reads <see cref="Current"/> on every check; the Settings dialog replaces it on OK.</summary>
internal sealed class SettingsHolder(AppSettings current)
{
    private AppSettings _current = current;

    public AppSettings Current
    {
        get => Volatile.Read(ref _current);
        set => Volatile.Write(ref _current, value);
    }
}

internal sealed class AppServices : IDisposable
{
    public required AppPaths Paths { get; init; }
    public required FileLog Log { get; init; }
    public required SettingsStore Store { get; init; }
    public required SettingsHolder Settings { get; init; }
    public required PriceService Prices { get; init; }
    public required SnapshotStore Snapshots { get; init; }
    public required MiningController Controller { get; init; }
    public required HttpClient Http { get; init; }

    public void Dispose()
    {
        Controller.Dispose();
        Prices.Dispose();
        Http.Dispose();
    }
}

internal static class CompositionRoot
{
    /// <summary>Request timeout per provider call (spec §7.2).</summary>
    private static readonly TimeSpan HttpTimeout = TimeSpan.FromSeconds(15);

    /// <summary>The daily fetch is spread over 0–5 minutes so a public app's users don't all call the free APIs at once.</summary>
    private const int MaxJitterSeconds = 5 * 60;

    public static AppServices Build(AppPaths paths, IUserPrompt prompt, INotifier notifier)
    {
        var time = TimeProvider.System;
        var log = new FileLog(paths.LogsDir, time);
        var store = new SettingsStore(paths, time, log);
        var settings = new SettingsHolder(store.Load());

        var http = new HttpClient { Timeout = HttpTimeout };
        http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", AppInfo.UserAgent);
        IPriceProvider[] providers = [new PorssisahkoProvider(http), new SpotHintaProvider(http), new EleringProvider(http)];
        var prices = new PriceService(
            new PriceFetcher(providers, time, log), new PriceCacheStore(paths, log), time,
            () => TimeSpan.FromSeconds(Random.Shared.Next(0, MaxJitterSeconds + 1)), log);

        var gpu = new NvmlGpuControl(log);
        var snapshots = new SnapshotStore(paths, log);
        var miner = new MinerRunner(time, log);
        var controller = new MiningController(new ControllerDependencies(
            time,
            miner,
            new RestoreService(gpu, new ProcessLauncher(), snapshots, () => settings.Current.Restore, time, log),
            new SnapshotService(gpu, snapshots, time, log),
            new ForeignMinerDetector(miner, time, log),
            prompt,
            notifier,
            prices,
            () => settings.Current,
            new FinlandCostModel(),
            File.Exists,
            log));

        return new AppServices
        {
            Paths = paths, Log = log, Store = store, Settings = settings, Prices = prices, Snapshots = snapshots, Controller = controller, Http = http,
        };
    }
}

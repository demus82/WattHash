using System.Globalization;
using WattHash.Core.Gpu;
using WattHash.Core.Mining;
using WattHash.Core.Pricing;
using WattHash.Core.Scheduling;
using WattHash.Core.Settings;

namespace WattHash.Core.Control;

/// <summary>
/// Modes, the run rule and the GPU sequences (spec §7.4–§7.8). Every public method, timer callback and miner exit runs
/// under one gate, one at a time; <see cref="StateChanged"/> is raised after the gate is released. Every operation ends
/// in <see cref="SettleAsync"/>, which releases the GPU while Auto has no miner and runs the full restore once
/// Stopped, so no path can leave the miner's settings behind.
/// </summary>
public sealed class MiningController : IDisposable
{
    private static readonly TimeSpan SlotTimerLag = TimeSpan.FromSeconds(2);

    /// <summary>The wait before restarting a miner that exited unexpectedly (spec §7.7).</summary>
    public static readonly TimeSpan RestartDelay = TimeSpan.FromSeconds(10);

    /// <summary>Warnings that also raise a tray notification (spec §7.9, §7.7).</summary>
    private static readonly HashSet<UiWarningKind> NotifiedKinds =
        [UiWarningKind.MinerFailing, UiWarningKind.NoPriceData, UiWarningKind.MinerMissing, UiWarningKind.ForeignMinerRunning];

    private readonly ControllerDependencies _d;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SessionStats _stats;
    private readonly RestartLimiter _limiter;
    private readonly SortedDictionary<UiWarningKind, string> _warnings = [];
    private readonly Lock _backgroundLock = new();
    private Task _background = Task.CompletedTask;

    private Mode _mode = Mode.Stopped;
    private bool _failed;
    private bool _restoreLeftPending;
    private bool _captureAtStart;        // the driver didn't answer when the snapshot was due, and no foreign miner was seen since

    /// <summary>The controller's belief that its miner runs; cleared by whichever sees the exit first.</summary>
    private bool _minerRunning;

    private GpuMode _gpu = GpuMode.System;
    private DateTimeOffset? _gpuSinceUtc;
    private RestoreReport? _lastReport;
    private string? _infoText;
    private IReadOnlyList<ForeignMiner> _foreign = [];
    private ITimer? _slotTimer;
    private ITimer? _restartTimer;
    private bool _initialized;
    private bool _closed;
    private ControllerState _state;

    public MiningController(ControllerDependencies d)
    {
        _d = d;
        _stats = new SessionStats(d.Time);
        _limiter = new RestartLimiter(d.Time);
        _state = BuildState();
        d.Miner.Exited += OnMinerExited;
    }

    /// <summary>The last state, with runtime and downtime as of now.</summary>
    public ControllerState State
    {
        get
        {
            var s = Volatile.Read(ref _state);
            return s with { Runtime = _stats.Runtime, Downtime = _stats.Downtime };
        }
    }

    public event Action? StateChanged;

    public Task InitializeAsync() => RunGatedAsync(InitializeCoreAsync);

    public Task StartAutoAsync() => RunGatedAsync(StartAutoCoreAsync);

    public Task StopAsync() => RunGatedAsync(StopCoreAsync);

    public Task OverrideAsync() => RunGatedAsync(OverrideCoreAsync);

    /// <summary>Slot boundary, prices arrived, settings saved, resume from sleep, clock change.</summary>
    public Task RecheckAsync() => RunGatedAsync(RecheckCoreAsync);

    public Task ActiveProfileChangedAsync() => RunGatedAsync(ActiveProfileChangedCoreAsync);

    /// <summary>Clean stop, then the full restore only if WattHash changed the GPU since the last one. Then nothing runs any more.</summary>
    public Task ExitAsync() => RunGatedAsync(() => ExitCoreAsync("Exit"));

    /// <summary>The same as <see cref="ExitAsync"/>; the UI caps it at 20 s.</summary>
    public Task ShutdownAsync() => RunGatedAsync(() => ExitCoreAsync("Windows shutdown or log-off"));

    /// <summary>Only in Stopped mode, with no miner running, no restore pending and no foreign miner running.</summary>
    public async Task<bool> RecaptureSnapshotAsync()
    {
        var captured = false;
        await RunGatedAsync(() =>
        {
            if (CanRecapture(FindForeign()))
            {
                captured = _d.Snapshots.Capture();
            }
            else
            {
                _d.Log.Info("Snapshot re-capture refused: only in Stopped mode with no miner running and no restore pending");
            }
            return Task.CompletedTask;
        }).ConfigureAwait(false);
        return captured;
    }

    /// <summary>Completes when the timer, price and miner-exit work queued so far has finished.</summary>
    internal Task WhenIdleAsync()
    {
        lock (_backgroundLock) return _background;
    }

    public void Dispose()
    {
        _closed = true;
        _d.Miner.Exited -= OnMinerExited;
        _d.Prices.PricesChanged -= OnPricesChanged;
        _slotTimer?.Dispose();
        _restartTimer?.Dispose();
    }

    // ---- operations (all under the gate) ----

    /// <summary>The foreign-miner check, the leftover recovery and the snapshot (spec §7.8), then the first check.</summary>
    private async Task InitializeCoreAsync()
    {
        if (_initialized) return;
        _initialized = true;

        var foreignStopped = false;
        var cancelled = false;
        var foreign = FindForeign();
        if (foreign.Count > 0)
        {
            if (await AskAndStopForeignAsync(foreign).ConfigureAwait(false)) foreignStopped = true;
            else cancelled = true;
        }

        if (cancelled)
        {
            // Never restore over a live miner: the marker stays set and the restore waits until it is gone.
            if (_d.Snapshots.RestorePending) SetWarning(UiWarningKind.RestorePending, RestorePendingText);
        }
        else if (_d.Snapshots.RestorePending || foreignStopped)
        {
            var leftover = _d.Snapshots.RestorePending;
            await FullRestoreAsync().ConfigureAwait(false);
            // A restore that kept the marker (the NVIDIA driver didn't start) put nothing back: its warning says so.
            if (leftover && !_d.Snapshots.RestorePending) _infoText = "Restored GPU settings left over from the last session";
        }
        else
        {
            _captureAtStart = !_d.Snapshots.Capture();
        }

        _d.Prices.PricesChanged += OnPricesChanged;
        await RecheckCoreAsync().ConfigureAwait(false);
    }

    private async Task StartAutoCoreAsync()
    {
        _infoText = null;
        _d.Log.Info("Start pressed: automatic mode");
        if (!await UserForeignCheckAsync().ConfigureAwait(false))
        {
            await RecheckCoreAsync().ConfigureAwait(false);
            return;
        }

        _mode = Mode.Auto;
        _failed = false;
        _limiter.Reset();
        ClearWarning(UiWarningKind.MinerFailing);
        if (_restartTimer is not null && RunRule.ShouldStop(Now, Table())) CancelRestart();
        await RecheckCoreAsync().ConfigureAwait(false);
    }

    private async Task OverrideCoreAsync()
    {
        _infoText = null;
        _d.Log.Info("Override pressed: mining whatever the price");
        if (!await UserForeignCheckAsync().ConfigureAwait(false))
        {
            await RecheckCoreAsync().ConfigureAwait(false);
            return;
        }

        _mode = Mode.Override;
        _failed = false;
        _limiter.Reset();
        ClearWarning(UiWarningKind.MinerFailing);
        CancelRestart();   // start now rather than after the restart delay
        await RecheckCoreAsync().ConfigureAwait(false);
    }

    private async Task StopCoreAsync()
    {
        _infoText = null;
        _mode = Mode.Stopped;
        _failed = false;
        ClearWarning(UiWarningKind.MinerFailing);
        ClearWarning(UiWarningKind.MinerStartFailed);
        CancelRestart();
        _restoreLeftPending = false;
        _d.Log.Info("Stop pressed");
        await StopMinerAsync().ConfigureAwait(false);
        await RecheckCoreAsync().ConfigureAwait(false);
    }

    private async Task ExitCoreAsync(string why)
    {
        _d.Log.Info($"{why}: stopping");
        CancelRestart();
        _slotTimer?.Dispose();
        _slotTimer = null;
        _d.Prices.PricesChanged -= OnPricesChanged;

        await StopMinerAsync().ConfigureAwait(false);
        _mode = Mode.Stopped;
        _failed = false;

        if (_d.Snapshots.RestorePending)
        {
            if (FindForeign().Count == 0) await FullRestoreAsync().ConfigureAwait(false);
            else _d.Log.Warn("GPU restore left pending: another miner is running; the next launch restores the GPU");
        }
        _closed = true;
    }

    /// <summary>
    /// Start and Override ask about a foreign miner before the run rule, whatever the price (spec §7.7). Cancel → Stopped.
    /// With no snapshot yet, a stopped foreign miner is followed by the driver-defaults restore and the first snapshot.
    /// </summary>
    private async Task<bool> UserForeignCheckAsync()
    {
        if (_minerRunning) return true;
        var foreign = FindForeign();
        if (foreign.Count == 0) return true;

        if (!await AskAndStopForeignAsync(foreign).ConfigureAwait(false))
        {
            _mode = Mode.Stopped;
            _failed = false;
            _restoreLeftPending = false;   // a restore left over now waits only for that miner to go
            CancelRestart();
            return false;
        }

        if (!_d.Snapshots.HasSnapshot) await FullRestoreAsync().ConfigureAwait(false);
        return true;
    }

    /// <summary>The dialog for the first miner found; Stop miner stops every one found. False on Cancel or when one still runs.</summary>
    private async Task<bool> AskAndStopForeignAsync(IReadOnlyList<ForeignMiner> foreign)
    {
        var choice = await _d.Prompt.AskStopForeignMinerAsync(foreign[0]).ConfigureAwait(false);
        if (choice == ForeignMinerChoice.StopMiner)
        {
            foreach (var miner in foreign)
            {
                var outcome = await _d.Foreign.StopAsync(miner, StopTimeout()).ConfigureAwait(false);
                _d.Log.Info($"Foreign miner {miner.ExePath} (pid {miner.ProcessId}): {outcome}");
            }
            if (FindForeign().Count == 0)
            {
                ClearWarning(UiWarningKind.ForeignMinerRunning);
                ClearWarning(UiWarningKind.RestorePending);
                return true;
            }
        }

        _d.Log.Info("Foreign miner left running: WattHash stays stopped");
        SetWarning(UiWarningKind.ForeignMinerRunning, ForeignText(_foreign), notify: false);
        return false;
    }

    private async Task RecheckCoreAsync()
    {
        try
        {
            // Safety check: the miner is gone but no exit notice came.
            if (_minerRunning && !_d.Miner.IsRunning) await OnMinerGoneAsync(exitCode: null).ConfigureAwait(false);

            var now = Now;
            var table = Table();
            RefreshWarnings(now, table);
            CaptureIfLaunchCouldNot();

            switch (_mode)
            {
                case Mode.Auto when _minerRunning:
                    if (RunRule.ShouldStop(now, table))
                    {
                        _d.Log.Info($"Run rule: stopping, the current slot is {Describe(table.Total(Slot.Floor(now)))} (threshold {table.Threshold:0.###})");
                        await StopMinerAsync().ConfigureAwait(false);
                    }
                    break;
                case Mode.Auto:
                    if (_restartTimer is null && !_failed && table.ThresholdSet && RunRule.CanStart(now, table)) await TryStartMinerAsync().ConfigureAwait(false);
                    break;
                case Mode.Override when !_minerRunning && _restartTimer is null:
                    await TryStartMinerAsync().ConfigureAwait(false);
                    break;
            }

            if (_mode != Mode.Stopped && table.Total(Slot.Floor(now)) is null) _d.Prices.RequestFetchForMissingSlot();
            await SettleAsync().ConfigureAwait(false);
        }
        finally
        {
            ArmSlotTimer();
        }
    }

    private async Task ActiveProfileChangedCoreAsync()
    {
        var profile = _d.Settings().ActiveProfile;
        if (!_minerRunning || !_d.Miner.IsRunning || profile is null)
        {
            await RecheckCoreAsync().ConfigureAwait(false);
            return;
        }

        RefreshWarnings(Now, Table());
        if (!await _d.Prompt.AskRestartWithNewProfileAsync(profile.Name).ConfigureAwait(false)) return;

        // Stop, prepare for mining, start: no restore command and no release in between (spec §7.5).
        _d.Log.Info($"Restarting the miner with profile {profile.Name}");
        await StopMinerAsync().ConfigureAwait(false);
        await TryStartMinerAsync().ConfigureAwait(false);
        await SettleAsync().ConfigureAwait(false);
    }

    // ---- miner ----

    private async Task<bool> TryStartMinerAsync()
    {
        var settings = _d.Settings();
        var profile = settings.ActiveProfile;
        if (profile is null || ExeMissing(profile))
        {
            SetMissingWarning(profile);
            return false;
        }

        // Unattended: no dialog, only the status and one notification; checked again at the next slot boundary.
        var foreign = FindForeign();
        if (foreign.Count > 0)
        {
            SetWarning(UiWarningKind.ForeignMinerRunning, ForeignText(foreign));
            _d.Log.Info($"Miner not started: another miner is running ({foreign[0].ExePath})");
            return false;
        }

        Apply(await _d.Restore.PrepareForMiningAsync().ConfigureAwait(false));
        _gpu = GpuMode.System;
        _gpuSinceUtc = Now;

        try
        {
            _d.Miner.Start(new MinerLaunchSpec(profile.ExePath, profile.Flags, profile.EffectiveWorkingDirectory, settings.MinerWindow));
        }
        catch (MinerStartException ex)
        {
            _d.Log.Warn($"Miner could not start: {ex.Message}");
            SetWarning(UiWarningKind.MinerStartFailed, $"Miner could not start: {ex.Message}");
            // Retried like a crash, so the third failure within 10 minutes reaches Failed (and its notification).
            if (_limiter.RecordCrashAndCanRestart()) ArmRestart();
            else GiveUp();
            return false;
        }

        CancelRestart();
        _minerRunning = true;
        _gpu = GpuMode.Mining;
        _gpuSinceUtc = Now;
        ClearWarning(UiWarningKind.MinerStartFailed);
        _stats.MinerStarted();
        _d.Log.Info($"Miner started: profile {profile.Name} ({(_mode == Mode.Override ? "override" : "auto")})");
        return true;
    }

    private async Task StopMinerAsync()
    {
        if (!_minerRunning && !_d.Miner.IsRunning) return;
        var outcome = await _d.Miner.StopAsync(StopTimeout()).ConfigureAwait(false);
        _minerRunning = false;
        _stats.MinerStopped();
        _d.Log.Info($"Miner stopped ({outcome})");
    }

    private void OnMinerExited(MinerExit exit)
    {
        // Raised on the miner's watch thread before StopAsync completes: never wait for the gate here.
        if (exit.StopRequested) return;
        RunBackground(() => OnUnexpectedExitAsync(exit));
    }

    private async Task OnUnexpectedExitAsync(MinerExit exit)
    {
        // Already handled by the safety check, or a newer launch is running: one exit, one count.
        if (!_minerRunning || _d.Miner.IsRunning) return;
        await OnMinerGoneAsync(exit.RootExitCode).ConfigureAwait(false);
    }

    /// <summary>
    /// An unexpected exit. Mining should continue (Override, or Auto with the current slot cheap): restart after 10 s
    /// with only prepare-for-mining in between, until the third exit within 10 minutes (→ Failed). Otherwise the release.
    /// </summary>
    private async Task OnMinerGoneAsync(int? exitCode)
    {
        _minerRunning = false;
        _stats.MinerStopped();
        _d.Log.Warn($"Miner exited unexpectedly (exit code {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"})");

        if (ShouldKeepMining())
        {
            if (_limiter.RecordCrashAndCanRestart()) ArmRestart();
            else GiveUp();
        }
        await SettleAsync().ConfigureAwait(false);
    }

    private bool ShouldKeepMining() =>
        _mode == Mode.Override || (_mode == Mode.Auto && !_failed && !RunRule.ShouldStop(Now, Table()));

    private void GiveUp()
    {
        CancelRestart();
        _mode = Mode.Auto;
        _failed = true;
        SetWarning(UiWarningKind.MinerFailing, "The miner failed 3 times within 10 minutes — press Start to retry");
        _d.Log.Warn("The miner failed 3 times within 10 minutes: no more restarts until Start or Override");
    }

    private void ArmRestart()
    {
        CancelRestart();
        ITimer? timer = null;
        timer = _d.Time.CreateTimer(_ => RunBackground(() => OnRestartDueAsync(timer)), null, RestartDelay, Timeout.InfiniteTimeSpan);
        _restartTimer = timer;
        _d.Log.Info($"Restarting the miner in {RestartDelay.TotalSeconds:0} s");
    }

    private async Task OnRestartDueAsync(ITimer? timer)
    {
        if (timer is null || !ReferenceEquals(timer, _restartTimer)) return;   // cancelled meanwhile
        CancelRestart();
        if (!_minerRunning && !_d.Miner.IsRunning && ShouldKeepMining()) await TryStartMinerAsync().ConfigureAwait(false);
        await SettleAsync().ConfigureAwait(false);
    }

    private void CancelRestart()
    {
        _restartTimer?.Dispose();
        _restartTimer = null;
    }

    // ---- GPU ----

    /// <summary>
    /// Acts only when no miner of ours runs, no restart is pending and no foreign miner runs. Auto: release the card once
    /// on entering Waiting or Failed. Stopped: the full restore if the marker is set. Override: nothing.
    /// </summary>
    private async Task SettleAsync()
    {
        if (_closed || _minerRunning || _d.Miner.IsRunning || _restartTimer is not null || _mode == Mode.Override) return;
        if (_mode == Mode.Stopped && (!_d.Snapshots.RestorePending || _restoreLeftPending)) return;
        if (FindForeign().Count > 0)
        {
            if (_mode == Mode.Stopped)
            {
                SetWarning(UiWarningKind.RestorePending, RestorePendingText);
                ClearWarning(UiWarningKind.RestoreFailed);
            }
            return;
        }

        if (_mode == Mode.Stopped)
        {
            await FullRestoreAsync().ConfigureAwait(false);
        }
        else if (_gpu != GpuMode.Released)
        {
            var now = Now;
            Apply(await _d.Restore.ReleaseAsync().ConfigureAwait(false));
            _gpu = GpuMode.Released;
            _gpuSinceUtc = now;
        }
    }

    /// <summary>
    /// The driver didn't answer at launch and there is no older snapshot: taken now, before WattHash's first GPU write.
    /// Once the marker is set or a foreign miner was seen, the card may hold a miner's values, so it is too late.
    /// </summary>
    private void CaptureIfLaunchCouldNot()
    {
        if (!_captureAtStart || _mode == Mode.Stopped || _minerRunning) return;
        if (!_d.Snapshots.HasSnapshot && !_d.Snapshots.RestorePending) _captureAtStart = !_d.Snapshots.Capture();
    }

    /// <summary>To the snapshot, or to the driver defaults when there is none (then the first snapshot is taken).</summary>
    private async Task FullRestoreAsync()
    {
        var mode = _d.Snapshots.HasSnapshot ? RestoreMode.ToSnapshot : RestoreMode.ToDriverDefaults;
        try
        {
            Apply(await _d.Restore.RestoreAsync(mode).ConfigureAwait(false));
        }
        finally
        {
            // The restore kept the marker (not every card was put back) or threw: Stop, Exit or the next launch tries again, not every recheck.
            _restoreLeftPending = _d.Snapshots.RestorePending;
            if (_restoreLeftPending) SetWarning(UiWarningKind.RestoreFailed, "GPU settings not restored — press Stop to try again (see log)");
        }
        ClearWarning(UiWarningKind.RestorePending);
        _gpu = GpuMode.System;
        _gpuSinceUtc = Now;
        if (mode == RestoreMode.ToDriverDefaults && !_d.Snapshots.RestorePending) _captureAtStart = !_d.Snapshots.Capture();
    }

    private void Apply(RestoreReport report)
    {
        _lastReport = report;
        if (report.AllOk)
        {
            ClearWarning(UiWarningKind.RestoreFailed);
            return;
        }
        var failed = string.Join(", ", report.Steps.Where(s => !s.Ok).Select(s => s.Name).Distinct());
        SetWarning(UiWarningKind.RestoreFailed, $"GPU settings had problems: {failed} — see log");
    }

    // ---- warnings and state ----

    private void RefreshWarnings(DateTimeOffset now, PriceTable table)
    {
        var profile = _d.Settings().ActiveProfile;
        if (profile is null || ExeMissing(profile)) SetMissingWarning(profile);
        else ClearWarning(UiWarningKind.MinerMissing);

        var status = _d.Prices.Status;
        Toggle(UiWarningKind.NoPriceData, status.AllProvidersFailed || table.Total(Slot.Floor(now)) is null, "No price data — retrying every 15 min");
        Toggle(UiWarningKind.PriceSourcesDisagree, status.SourcesDisagree, "Price sources disagree — check the VAT setting");
        Toggle(UiWarningKind.ThresholdNotSet, _mode == Mode.Auto && !table.ThresholdSet, "Set a price threshold in Settings");

        // In Stopped mode a foreign miner matters only after the user chose Cancel (the warning is already there).
        var foreign = FindForeign();
        if (foreign.Count == 0)
        {
            ClearWarning(UiWarningKind.ForeignMinerRunning);
            ClearWarning(UiWarningKind.RestorePending);
        }
        else if (_mode != Mode.Stopped)
        {
            SetWarning(UiWarningKind.ForeignMinerRunning, ForeignText(foreign));
        }
    }

    private const string RestorePendingText = "GPU restore pending — a miner is still running";

    private static string ForeignText(IReadOnlyList<ForeignMiner> foreign) =>
        foreign.Count == 0 ? "Another miner is running" : $"Another miner is running ({foreign[0].ExePath})";

    private void SetMissingWarning(MinerProfile? profile) =>
        SetWarning(UiWarningKind.MinerMissing, profile is null ? "No miner profile — add one in Settings" : $"Miner not found: {profile.ExePath}");

    private void Toggle(UiWarningKind kind, bool on, string text)
    {
        if (on) SetWarning(kind, text);
        else ClearWarning(kind);
    }

    private void SetWarning(UiWarningKind kind, string text, bool notify = true)
    {
        var isNew = !_warnings.ContainsKey(kind);
        _warnings[kind] = text;
        if (!isNew || !notify || !NotifiedKinds.Contains(kind)) return;
        try
        {
            _d.Notifier.Notify(new UiWarning(kind, text));
        }
        catch (Exception ex)
        {
            _d.Log.Error("Tray notification failed", ex);
        }
    }

    private void ClearWarning(UiWarningKind kind) => _warnings.Remove(kind);

    private ControllerState BuildState()
    {
        var now = Now;
        var table = Table();
        return new ControllerState(
            _mode, _failed, _minerRunning, _gpu, _gpuSinceUtc, ComposeStatus(now, table), _infoText,
            _warnings.Select(w => new UiWarning(w.Key, w.Value)).ToList(),
            Dashboard.Build(now, table), _d.Prices.Status, _lastReport, _stats.Runtime, _stats.Downtime,
            CanRecapture(_foreign), CanRetryRestore: _mode == Mode.Stopped && _restoreLeftPending);
    }

    private string ComposeStatus(DateTimeOffset now, PriceTable table)
    {
        if (_mode == Mode.Stopped) return "Stopped";
        if (_minerRunning) return _mode == Mode.Override ? "Mining (override)" : "Mining (auto)";
        if (_restartTimer is not null)
            return _warnings.ContainsKey(UiWarningKind.MinerStartFailed)
                ? $"Miner could not start — retrying in {RestartDelay.TotalSeconds:0} s"
                : $"Miner exited — restarting in {RestartDelay.TotalSeconds:0} s";
        if (_failed) return "Failed — the miner failed 3 times; press Start to retry";
        if (_warnings.ContainsKey(UiWarningKind.ForeignMinerRunning) && _foreign.Count > 0)
            return $"Waiting — another miner is running ({_foreign[0].ExePath})";
        if (_warnings.ContainsKey(UiWarningKind.MinerMissing)) return "Waiting — miner missing";
        if (_mode == Mode.Override) return "Override — starting the miner";
        if (!table.ThresholdSet) return "Waiting — set a price threshold";
        return RunRule.NextStart(now, table) is { } next && next > now
            ? $"Waiting — next cheap window {FinnishTime.ToLocal(next).ToString("HH:mm", CultureInfo.InvariantCulture)}"
            : "Waiting — no cheap window in known prices";
    }

    // ---- plumbing ----

    private DateTimeOffset Now => _d.Time.GetUtcNow();

    private PriceTable Table() => new(_d.Prices.Prices, _d.CostModel, _d.Settings().Costs);

    private bool CanRecapture(IReadOnlyList<ForeignMiner> foreign) =>
        _mode == Mode.Stopped && !_minerRunning && !_d.Miner.IsRunning && !_d.Snapshots.RestorePending && foreign.Count == 0;

    private TimeSpan StopTimeout() =>
        TimeSpan.FromSeconds(Math.Clamp(_d.Settings().StopTimeoutSeconds, AppSettings.MinStopTimeoutSeconds, AppSettings.MaxStopTimeoutSeconds));

    private bool ExeMissing(MinerProfile profile) => ProfileValidator.Check(profile, _d.FileExists).Contains(ProfileIssue.ExeMissing);

    private IReadOnlyList<ForeignMiner> FindForeign()
    {
        _foreign = _d.Foreign.Find(_d.Settings().Profiles.Select(p => p.ExePath));
        if (_foreign.Count > 0) _captureAtStart = false;   // it may leave its own limits on the card
        return _foreign;
    }

    private static string Describe(decimal? total) => total is { } t ? $"{t:0.###} c/kWh" : "without a price";

    private void ArmSlotTimer()
    {
        if (!_initialized || _closed) return;
        var now = Now;
        var due = Slot.NextBoundary(now) + SlotTimerLag - now;
        if (_slotTimer is null) _slotTimer = _d.Time.CreateTimer(_ => RunBackground(RecheckCoreAsync), null, due, Timeout.InfiniteTimeSpan);
        else _slotTimer.Change(due, Timeout.InfiniteTimeSpan);
    }

    private void OnPricesChanged() => RunBackground(RecheckCoreAsync);

    private void RunBackground(Func<Task> operation)
    {
        var task = RunGatedAsync(operation);
        lock (_backgroundLock) _background = Task.WhenAll(_background, task);
    }

    /// <summary>Never throws: a failed operation is logged, the state is rebuilt and the gate released.</summary>
    private async Task RunGatedAsync(Func<Task> operation)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!_closed)
            {
                try
                {
                    await operation().ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _d.Log.Error("Mining controller: an operation failed", ex);
                }
            }

            try
            {
                Volatile.Write(ref _state, BuildState());
            }
            catch (Exception ex)
            {
                _d.Log.Error("Mining controller: the state could not be updated", ex);
            }
        }
        finally
        {
            _gate.Release();
        }

        try
        {
            StateChanged?.Invoke();
        }
        catch (Exception ex)
        {
            _d.Log.Error("Mining controller: a state-change handler failed", ex);
        }
    }
}

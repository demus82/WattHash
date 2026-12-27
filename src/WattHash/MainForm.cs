using System.Globalization;
using Microsoft.Win32;
using WattHash.Core.Control;
using WattHash.Core.Gpu;
using WattHash.Core.Pricing;
using WattHash.Core.Settings;

namespace WattHash;

/// <summary>
/// The small main window of spec §7.9. Controller calls run on the thread pool and are only awaited, never blocked on,
/// so the controller's questions can always reach the UI thread. X hides to the tray; Exit restores and quits.
/// </summary>
internal sealed class MainForm : Form
{
    private readonly AppServices _s;
    private readonly TrayController _tray;
    private readonly System.Windows.Forms.Timer _clock = new() { Interval = 1000 };
    private bool? _paintedMinerRunning;
    private DateTimeOffset? _paintedSlotUtc;

    private readonly ComboBox _profile = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, Anchor = AnchorStyles.Left, DisplayMember = nameof(MinerProfile.Name) };
    private readonly StatusPanel _panel = new();
    private readonly Button _start = NewButton("Start");
    private readonly Button _stop = NewButton("Stop");
    private readonly Button _override = NewButton("Override");
    private readonly Button _settings = NewButton("Settings");
    private readonly Button _exit = NewButton("Exit");

    private bool _populatingProfiles;
    private bool _exiting;
    private Task? _exitWork;

    public MainForm(AppServices services, WinFormsPrompt prompt, TrayNotifier notifier)
    {
        _s = services;

        // Sizes below are at 96 DPI. The form scales them to the display on its first layout, so that waits until all is in place.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "WattHash";
        Icon = Branding.AppIcon;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        StartPosition = FormStartPosition.CenterScreen;
        Padding = new Padding(10);

        BuildLayout();
        ResumeLayout();

        _tray = new TrayController(ShowAndActivate, () => _ = StartAuto(), () => _ = StopMining(), () => _ = OverrideNow(), ExitApp);
        prompt.Attach(this);
        notifier.Attach(_tray.Icon, this);

        _start.Click += async (_, _) => await StartAuto();
        _stop.Click += async (_, _) => await StopMining();
        _override.Click += async (_, _) => await OverrideNow();
        _settings.Click += (_, _) => OpenSettings();
        _exit.Click += (_, _) => ExitApp();
        _panel.BrowseRequested += async () => await BrowseForMissingMiner();
        _profile.SelectedIndexChanged += async (_, _) => await OnProfileSelected();
        _clock.Tick += (_, _) => Render();
        VisibleChanged += (_, _) =>
        {
            _clock.Enabled = Visible;   // the 1 s UI timer runs only while the window is visible (spec §7.10)
            if (Visible) Render();
            else ReleaseMemory();
        };

        _s.Controller.StateChanged += OnStateChanged;
        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        SystemEvents.TimeChanged += OnTimeChanged;

        PopulateProfiles();
        Render();
    }

    // ---- button rules (spec §7.5) ----

    public static bool CanStart(ControllerState s) => s.Mode != Mode.Auto || s.Failed;

    /// <summary>Also while stopped, when the last GPU restore didn't reach every card: Stop tries it again (spec §7.8).</summary>
    public static bool CanStop(ControllerState s) => s.Mode != Mode.Stopped || s.MinerRunning || s.CanRetryRestore;

    public static bool CanOverride(ControllerState s) => s.Mode != Mode.Override;

    /// <summary>
    /// Spec §7.9: repaint every control when the miner starts or stops (a crash included) or a new slot begins. Labels
    /// whose text didn't change are otherwise never redrawn, and parts of the window stayed black after GPU driver errors.
    /// </summary>
    public static bool NeedsFullRepaint(bool minerRunning, DateTimeOffset slotUtc, bool? lastMinerRunning, DateTimeOffset? lastSlotUtc) =>
        minerRunning != lastMinerRunning || slotUtc != lastSlotUtc;

    /// <summary>
    /// X hides; Windows shutdown runs a capped clean stop and restore. While Exit is still stopping the miner and
    /// restoring the GPU, X keeps the window open and a shutdown waits for that exit, so the app never ends half-way.
    /// </summary>
    public static CloseAction DecideClose(bool exiting, CloseReason reason) => (exiting, reason) switch
    {
        (_, CloseReason.ApplicationExitCall) => CloseAction.Close,
        (false, CloseReason.UserClosing) => CloseAction.Hide,
        (false, _) => CloseAction.Shutdown,
        (true, CloseReason.UserClosing) => CloseAction.KeepOpen,
        (true, _) => CloseAction.WaitForExit,
    };

    // ---- startup ----

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        try
        {
            AskAboutAfterburnerOnce();
            await RunController(c => c.InitializeAsync());
        }
        catch (Exception ex)
        {
            _s.Log.Error("Startup failed", ex);
            MessageBox.Show(this, $"WattHash could not start up: {ex.Message}", "WattHash", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    /// <summary>
    /// Spec §7.8: on the first run only, offer Afterburner's Profile 1 as the restore command. Other users' PCs never
    /// get slot 1 applied without agreeing.
    /// </summary>
    private void AskAboutAfterburnerOnce()
    {
        var current = _s.Settings.Current;
        if (current.RestoreDetected) return;

        var updated = current.DeepCopy();
        updated.RestoreDetected = true;
        if (AfterburnerLocator.Find() is { } path)
        {
            var answer = MessageBox.Show(this,
                $"MSI Afterburner found at {path}. Re-apply its Profile 1 when you press Stop or exit WattHash? (You can change the slot in Settings.)",
                "WattHash", MessageBoxButtons.YesNo, MessageBoxIcon.Question);
            updated.Restore.ExePath = path;
            updated.Restore.Arguments = AfterburnerLocator.DefaultArguments;
            updated.Restore.Enabled = answer == DialogResult.Yes;
            _s.Log.Info($"Afterburner found at {path}; restore command {(updated.Restore.Enabled ? "enabled" : "left off")}");
        }
        SaveSettings(updated);
    }

    public void ShowAndActivate()
    {
        if (IsDisposed) return;
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
        BringToFront();
    }

    // ---- actions ----

    private Task StartAuto() => RunController(c => c.StartAutoAsync());

    private Task StopMining() => RunController(c => c.StopAsync());

    private Task OverrideNow() => RunController(c => c.OverrideAsync());

    private async Task OnProfileSelected()
    {
        if (_populatingProfiles || _profile.SelectedItem is not MinerProfile chosen) return;
        var current = _s.Settings.Current;
        if (current.ActiveProfileId == chosen.Id) return;

        var updated = current.DeepCopy();
        updated.ActiveProfileId = chosen.Id;
        SaveSettings(updated);
        await RunController(c => c.ActiveProfileChangedAsync());
    }

    private async Task BrowseForMissingMiner()
    {
        var updated = _s.Settings.Current.DeepCopy();
        if (updated.ActiveProfile is not { } profile) return;
        if (MinerExeBrowser.Browse(this, profile.ExePath) is not { } path) return;

        profile.ExePath = path;   // only the path changes; the flags are never touched (spec §7.6)
        SaveSettings(updated);
        await RunController(c => c.RecheckAsync());
    }

    /// <summary>On OK: save, check the rule against the new settings, and handle a changed active profile (spec §7.5).</summary>
    private async void OpenSettings()
    {
        var before = _s.Settings.Current;
        AppSettings? updated;
        using (var dialog = new SettingsForm(before.DeepCopy(), _s.Prices.Prices, _s.Snapshots, _s.Controller, _s.Log, _s.Paths.Root))
            updated = dialog.ShowDialog(this) == DialogResult.OK ? dialog.Result : null;
        ReleaseMemory();
        if (updated is null) return;

        var profileChanged = updated.ActiveProfileId != before.ActiveProfileId;
        SaveSettings(updated);
        _s.Log.Info("Settings saved");
        // The profile question comes first: a recheck could otherwise start the miner with the new profile and
        // then ask whether to restart it with that same profile.
        if (profileChanged) await RunController(c => c.ActiveProfileChangedAsync());
        await RunController(c => c.RecheckAsync());
    }

    private async void ExitApp()
    {
        if (_exiting) return;
        _exiting = true;
        SetButtons(false);
        Render();
        ShowAndActivate();
        _exitWork = Task.Run(() => _s.Controller.ExitAsync());   // a pool task, so a shutdown can wait on it from here
        try
        {
            await _exitWork;
        }
        catch (Exception ex)
        {
            _s.Log.Error("Exit failed", ex);
        }
        _tray.Dispose();
        Application.Exit();
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        switch (DecideClose(_exiting, e.CloseReason))
        {
            case CloseAction.Hide:
                e.Cancel = true;
                Hide();
                return;
            case CloseAction.KeepOpen:
                e.Cancel = true;   // Exit is still restoring; it closes the app when done
                return;
            case CloseAction.Shutdown:
                _exiting = true;
                _s.Log.Info($"Closing ({e.CloseReason}): stopping the miner and restoring the GPU");
                WaitCapped(Task.Run(() => _s.Controller.ShutdownAsync()), "Shutdown");
                break;
            case CloseAction.WaitForExit:
                _s.Log.Info($"Closing ({e.CloseReason}) during Exit: waiting for it to finish");
                if (_exitWork is not null) WaitCapped(_exitWork, "Exit");
                break;
        }
        base.OnFormClosing(e);
    }

    /// <summary>Blocks the UI thread for at most 20 s; the controller work runs on the pool and never needs this thread.</summary>
    private void WaitCapped(Task work, string what)
    {
        try
        {
            if (!work.Wait(TimeSpan.FromSeconds(20)))
                _s.Log.Warn($"{what} took longer than 20 s; closing anyway");
        }
        catch (AggregateException ex)
        {
            _s.Log.Error($"{what} failed", ex);
        }
    }

    private async Task RunController(Func<MiningController, Task> call)
    {
        try
        {
            await Task.Run(() => call(_s.Controller));
        }
        catch (Exception ex)
        {
            _s.Log.Error("Controller call failed", ex);
            MessageBox.Show(this, ex.Message, "WattHash", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SaveSettings(AppSettings updated)
    {
        _s.Settings.Current = updated;
        try
        {
            _s.Store.Save(updated);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _s.Log.Error("Settings could not be saved", ex);
            MessageBox.Show(this, $"Settings could not be saved: {ex.Message}", "WattHash", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
        PopulateProfiles();
    }

    /// <summary>
    /// The settings dialog leaves up to a full gen0 budget of garbage (about 15 MB on a CPU with a large L3 cache), and
    /// in the tray no further collection would run to hand it back. An aggressive collection of the small heap takes a
    /// few milliseconds and returns the free memory to Windows (spec §7.10).
    /// </summary>
    internal static void ReleaseMemory() =>
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

    // ---- events from other threads ----

    private void OnStateChanged()
    {
        if (IsDisposed || !IsHandleCreated) return;
        try
        {
            BeginInvoke(Render);
        }
        catch (InvalidOperationException)
        {
            // the window is closing
        }
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume) RecheckAfter("resume from sleep");
    }

    private void OnTimeChanged(object? sender, EventArgs e) => RecheckAfter("system clock change");

    private void RecheckAfter(string why)
    {
        _s.Log.Info($"Re-arming timers after {why}");
        _s.Prices.Rearm();
        _ = Task.Run(() => _s.Controller.RecheckAsync());
    }

    // ---- rendering ----

    private void Render()
    {
        if (IsDisposed) return;
        var state = _s.Controller.State;
        var now = TimeProvider.System.GetUtcNow();
        var threshold = _s.Settings.Current.Costs.Threshold;
        var slot = Slot.Floor(now);
        if (NeedsFullRepaint(state.MinerRunning, slot, _paintedMinerRunning, _paintedSlotUtc))
        {
            Invalidate(invalidateChildren: true);
            _paintedMinerRunning = state.MinerRunning;
            _paintedSlotUtc = slot;
        }

        _panel.Render(state, threshold, now, canBrowse: _s.Settings.Current.ActiveProfile is not null, exiting: _exiting);

        if (!_exiting)
        {
            _start.Enabled = CanStart(state);
            _stop.Enabled = CanStop(state);
            _override.Enabled = CanOverride(state);
        }
        _tray.Render(state, state.Dashboard?.CurrentTotal is { } price ? StatusPanel.Price(price) : null);
    }

    private void PopulateProfiles()
    {
        _populatingProfiles = true;
        try
        {
            var settings = _s.Settings.Current;
            _profile.BeginUpdate();
            _profile.Items.Clear();
            foreach (var p in settings.Profiles) _profile.Items.Add(p);
            _profile.SelectedItem = settings.ActiveProfile;
            _profile.EndUpdate();
        }
        finally
        {
            _populatingProfiles = false;
        }
    }

    private void SetButtons(bool enabled)
    {
        foreach (var b in new[] { _start, _stop, _override, _settings, _exit }) b.Enabled = enabled;
        _profile.Enabled = enabled;
    }

    // ---- layout ----

    private void BuildLayout()
    {
        var title = new Label { Text = "WattHash", AutoSize = true, Font = new Font(Font.FontFamily, Font.Size * 1.3f, FontStyle.Bold) };
        var header = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 10) };
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        header.Controls.Add(Branding.WithLogo(40, title), 0, 0);
        header.Controls.Add(new Label { Text = "Profile:", AutoSize = true, Anchor = AnchorStyles.Right }, 1, 0);
        header.Controls.Add(_profile, 2, 0);

        // Mining controls on the left; Settings and Exit on the right, away from Override.
        var mining = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        mining.Controls.AddRange([_start, _stop, _override]);
        var app = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(24, 0, 0, 0) };
        app.Controls.AddRange([_settings, _exit]);
        var buttons = new TableLayoutPanel { ColumnCount = 3, RowCount = 1, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 14, 0, 0) };
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        buttons.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        buttons.Controls.Add(mining, 0, 0);
        buttons.Controls.Add(app, 2, 0);

        var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, Dock = DockStyle.Fill };
        root.Controls.Add(header);
        root.Controls.Add(_panel);
        root.Controls.Add(buttons);
        Controls.Add(root);
    }

    /// <summary>May shrink: scaling a button to the display also multiplies a size its text had already set.</summary>
    private static Button NewButton(string text) => new() { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(80, 0) };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _s.Controller.StateChanged -= OnStateChanged;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            SystemEvents.TimeChanged -= OnTimeChanged;
            _clock.Dispose();
            _tray.Dispose();
        }
        base.Dispose(disposing);
    }
}

public enum CloseAction { Hide, KeepOpen, Shutdown, WaitForExit, Close }

using System.Globalization;
using System.Text.RegularExpressions;
using WattHash.Core.Control;
using WattHash.Core.Costs;
using WattHash.Core.Gpu;
using WattHash.Core.Logging;
using WattHash.Core.Mining;
using WattHash.Core.Pricing;
using WattHash.Core.Settings;

namespace WattHash;

/// <summary>
/// Settings (spec §7.9): General, Profiles, GPU restore and About. Edits a deep copy; OK returns it in <see cref="Result"/>,
/// Cancel discards it. An invalid number turns its box red and disables OK; an empty box is valid and counts as 0.
/// </summary>
internal sealed partial class SettingsForm : Form
{
    private readonly AppSettings _edit;
    private readonly PriceSeries _prices;
    private readonly SnapshotStore _snapshots;
    private readonly MiningController _controller;
    private readonly ILog _log;
    private readonly string _appFolder;
    private readonly Action<string> _open;
    private readonly Action<string> _toClipboard;
    private readonly ICountryCostModel _costModel = new FinlandCostModel();
    private readonly HashSet<TextBox> _invalid = [];
    private readonly Button _ok = new() { Text = "OK", DialogResult = DialogResult.OK, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(80, 0) };

    // General
    private readonly Label _breakdown = new() { AutoSize = true, MaximumSize = new Size(560, 0), Margin = new Padding(0, 10, 0, 0) };
    private readonly Label _taxInclVat = new() { AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly Panel _transferPanel = new() { AutoSize = true, Margin = new Padding(0) };
    private readonly Dictionary<TransferFeeType, Control> _transferPanels = [];
    private TextBox _vatBox = null!;
    private TextBox _taxBox = null!;

    // Profiles
    private readonly ListBox _profileList = new() { Width = 190, Height = 230, DisplayMember = nameof(MinerProfile.Name), IntegralHeight = false };
    private readonly TextBox _name = new() { Width = 340 };
    private readonly TextBox _exe = new() { Width = 200 };
    private readonly Label _exeMissing = new() { Text = "Program not found", AutoSize = true, ForeColor = Color.DarkRed, Visible = false };
    private readonly TextBox _flags = new() { Width = 200, Height = 70, Multiline = true, WordWrap = false, ScrollBars = ScrollBars.Both };
    private readonly Label _flagsIssue = new() { Text = "Flags start with a program name", AutoSize = true, ForeColor = Color.DarkRed, Anchor = AnchorStyles.Left };
    private readonly Button _removeProgram = new() { Text = "Remove it", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    private readonly FlowLayoutPanel _flagsIssueRow = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0), Visible = false };
    private readonly Label _flagsLines = new() { Text = "Flags span more than one line", AutoSize = true, ForeColor = Color.DarkRed, Anchor = AnchorStyles.Left };
    private readonly Button _joinLines = new() { Text = "Join into one line", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    private readonly FlowLayoutPanel _flagsLinesRow = new() { AutoSize = true, WrapContents = false, Margin = new Padding(0), Visible = false };
    private readonly TextBox _workDir = new() { Width = 200, PlaceholderText = "the program's own folder" };
    private readonly CheckBox _active = new() { Text = "Active profile (used by Start and Override)", AutoSize = true };
    private readonly TableLayoutPanel _editor = StretchTable();
    private bool _loadingProfile;
    private bool _refreshingName;

    // GPU restore
    private readonly CheckBox _restoreEnabled = new() { Text = "Run on Stop and Exit", AutoSize = true };
    private readonly CheckBox _restoreOnPause = new() { Text = "Also run when mining pauses", AutoSize = true, Margin = new Padding(20, 0, 3, 6) };
    private readonly TextBox _restoreExe = new() { Width = 200 };
    private readonly TextBox _restoreArgs = new() { Width = 160, MinimumSize = new Size(160, 0) };   // else a narrow first layout squeezes it, and that width gets scaled
    private readonly ComboBox _slot = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 60 };
    private readonly Label _snapshotText = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private readonly Button _recapture = new() { Text = "Re-capture current GPU settings", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    private readonly Label _recaptureResult = new() { AutoSize = true, MaximumSize = new Size(560, 0) };
    private bool _settingArgs;

    // About
    private readonly Font _titleFont = new(Control.DefaultFont.FontFamily, Control.DefaultFont.SizeInPoints * 2, FontStyle.Bold);
    private readonly Font _headingFont = new(Control.DefaultFont, FontStyle.Bold);
    private readonly Image _gitHubMark = AboutInfo.GitHubMark();
    private readonly Label _donationHint = new() { Text = "Click an address to copy it.", AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(8, 0, 0, 0) };

    /// <param name="appFolder">The folder WattHash keeps its files in, for "Open app folder".</param>
    /// <param name="open">Opens a link or folder; <see cref="ShellOpen.Open"/> unless a test replaces it.</param>
    /// <param name="toClipboard">Puts text on the clipboard; Windows' own unless a test replaces it.</param>
    public SettingsForm(AppSettings copy, PriceSeries prices, SnapshotStore snapshots, MiningController controller, ILog log,
        string appFolder, Action<string>? open = null, Action<string>? toClipboard = null)
    {
        _edit = copy;
        _prices = prices;
        _snapshots = snapshots;
        _controller = controller;
        _log = log;
        _appFolder = appFolder;
        _open = open ?? ShellOpen.Open;
        _toClipboard = toClipboard ?? (text => Clipboard.SetDataObject(text, copy: true, retryTimes: 5, retryDelay: 100));

        // Sizes below are at 96 DPI. The form scales them to the display on its first layout (spec §7.9), so that waits until all is in place.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "WattHash settings";
        Icon = SystemIcons.Application;
        FormBorderStyle = FormBorderStyle.Sizable;
        SizeGripStyle = SizeGripStyle.Show;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        Padding = new Padding(10);
        ClientSize = new Size(760, 540);   // wide enough for the widest tab; OnLoad makes it the minimum

        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("General", BuildGeneral()));
        tabs.TabPages.Add(Page("Profiles", BuildProfiles()));
        tabs.TabPages.Add(Page("GPU restore", BuildRestore()));
        tabs.TabPages.Add(Page("About", BuildAbout()));

        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(80, 0) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 0) };
        buttons.Controls.AddRange([cancel, _ok]);

        var root = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.Controls.Add(tabs, 0, 0);
        root.Controls.Add(buttons, 0, 1);
        Controls.Add(root);
        CancelButton = cancel;   // no AcceptButton: Enter in a text box must not close the dialog
        ResumeLayout();

        UpdateDerived();
    }

    /// <summary>The edited settings; valid only after OK.</summary>
    public AppSettings Result => _edit;

    protected override void OnLoad(EventArgs e)
    {
        base.OnLoad(e);
        MinimumSize = Size;   // after DPI scaling: never smaller than the size every tab fits in
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _titleFont.Dispose();
            _headingFont.Dispose();
            _gitHubMark.Dispose();
        }
        base.Dispose(disposing);
    }

    // ---- General ----

    private Control BuildGeneral()
    {
        var c = _edit.Costs;
        var t = Table(3);

        var country = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Enabled = false, Width = 120 };
        country.Items.Add("Finland");
        country.SelectedIndex = 0;
        Row(t, "Country", country);

        Row(t, "Price threshold", DecimalBox(c.Threshold, v => c.Threshold = v), Unit("c/kWh — mine at or under this total price"));

        var cheapRun = new NumericUpDown
        {
            Minimum = CostSettings.MinCheapRunLowestMinutes,
            Maximum = CostSettings.MinCheapRunHighestMinutes,
            Increment = CostSettings.MinCheapRunStepMinutes,
            Value = CostSettings.NormalizeMinCheapRunMinutes(c.MinCheapRunMinutes),
            Width = 70,
        };
        cheapRun.ValueChanged += (_, _) => c.MinCheapRunMinutes = CostSettings.NormalizeMinCheapRunMinutes((int)cheapRun.Value);
        Row(t, "Minimum cheap run", cheapRun, Unit("minutes at or under the threshold before a start"));
        Row(t, "Margin", DecimalBox(c.Margin, v => c.Margin = v), Unit("c/kWh"));

        _vatBox = DecimalBox(c.VatPercent, v => c.VatPercent = v);
        Row(t, "VAT", _vatBox, ResetRow(Unit("%"), () => _vatBox.Text = DecimalInput.Format(FinlandDefaults.VatPercent)));

        _taxBox = DecimalBox(c.ElectricityTaxExVat, v => c.ElectricityTaxExVat = v);
        Row(t, "Electricity tax (ex VAT)", _taxBox,
            ResetRow(Unit("c/kWh"), () => _taxBox.Text = DecimalInput.Format(FinlandDefaults.ElectricityTaxExVat), _taxInclVat));

        var transferType = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160 };
        transferType.Items.AddRange(["Flat", "Day / night (aikasiirto)", "Seasonal (kausisiirto)"]);
        Row(t, "Transfer type", transferType);
        _transferPanels[TransferFeeType.Flat] = TransferTable(tt => Row(tt, "Transfer fee", DecimalBox(c.TransferFlat, v => c.TransferFlat = v), Unit("c/kWh")));
        _transferPanels[TransferFeeType.DayNight] = TransferTable(tt =>
        {
            Row(tt, "Day fee", DecimalBox(c.TransferDay, v => c.TransferDay = v), Unit("c/kWh"));
            Row(tt, "Night fee", DecimalBox(c.TransferNight, v => c.TransferNight = v), Unit("c/kWh"));
            Row(tt, "Day starts", TimeBox(c.DayStart, v => c.DayStart = v));
            Row(tt, "Day ends", TimeBox(c.DayEnd, v => c.DayEnd = v));
        });
        _transferPanels[TransferFeeType.Seasonal] = TransferTable(tt =>
        {
            Row(tt, "Winter weekday fee", DecimalBox(c.TransferWinterWeekday, v => c.TransferWinterWeekday = v), Unit("c/kWh, 1.11.–31.3. Mon–Sat"));
            Row(tt, "Other times fee", DecimalBox(c.TransferOther, v => c.TransferOther = v), Unit("c/kWh"));
            Row(tt, "Winter day starts", TimeBox(c.SeasonalStart, v => c.SeasonalStart = v));
            Row(tt, "Winter day ends", TimeBox(c.SeasonalEnd, v => c.SeasonalEnd = v));
        });
        foreach (var panel in _transferPanels.Values) _transferPanel.Controls.Add(panel);
        t.Controls.Add(_transferPanel, 0, t.RowCount);
        t.SetColumnSpan(_transferPanel, 3);
        t.RowCount++;
        transferType.SelectedIndexChanged += (_, _) =>
        {
            c.TransferType = (TransferFeeType)transferType.SelectedIndex;   // each type keeps its own values
            foreach (var (type, panel) in _transferPanels) panel.Visible = type == c.TransferType;
            UpdateDerived();
        };
        transferType.SelectedIndex = (int)c.TransferType;

        var window = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120 };
        window.Items.AddRange([.. Enum.GetNames<MinerWindowMode>()]);
        window.SelectedIndex = (int)_edit.MinerWindow;
        window.SelectedIndexChanged += (_, _) => _edit.MinerWindow = (MinerWindowMode)window.SelectedIndex;
        Row(t, "Miner window", window, Unit("may be ignored when Windows Terminal is the default"));

        var timeout = new NumericUpDown
        {
            Minimum = AppSettings.MinStopTimeoutSeconds,
            Maximum = AppSettings.MaxStopTimeoutSeconds,
            Value = Math.Clamp(_edit.StopTimeoutSeconds, AppSettings.MinStopTimeoutSeconds, AppSettings.MaxStopTimeoutSeconds),
            Width = 70,
        };
        timeout.ValueChanged += (_, _) => _edit.StopTimeoutSeconds = (int)timeout.Value;
        Row(t, "Stop timeout", timeout, Unit("s, then the miner is terminated"));

        t.Controls.Add(_breakdown, 0, t.RowCount);
        t.SetColumnSpan(_breakdown, 3);
        t.RowCount++;
        return t;
    }

    private Control TransferTable(Action<TableLayoutPanel> fill)
    {
        var tt = Table(3);
        tt.Margin = new Padding(0);
        fill(tt);
        return tt;
    }

    private TextBox DecimalBox(decimal? value, Action<decimal?> set)
    {
        var box = new TextBox { Width = 90, Text = DecimalInput.Format(value) };
        box.TextChanged += (_, _) =>
        {
            if (DecimalInput.TryParse(box.Text, out var parsed))
            {
                set(parsed);
                box.BackColor = SystemColors.Window;
                _invalid.Remove(box);
            }
            else
            {
                box.BackColor = Color.MistyRose;
                _invalid.Add(box);
            }
            UpdateDerived();
        };
        return box;
    }

    private DateTimePicker TimeBox(TimeOnly value, Action<TimeOnly> set)
    {
        var picker = new DateTimePicker
        {
            Format = DateTimePickerFormat.Custom,
            CustomFormat = "HH:mm",
            ShowUpDown = true,
            Width = 80,
            Value = DateTime.Today.Add(value.ToTimeSpan()),
        };
        picker.ValueChanged += (_, _) =>
        {
            set(TimeOnly.FromDateTime(picker.Value));
            UpdateDerived();
        };
        return picker;
    }

    /// <summary>The tax incl. VAT, the current slot's breakdown and whether OK is allowed.</summary>
    private void UpdateDerived()
    {
        var c = _edit.Costs;
        var vat = (c.VatPercent ?? 0m) / 100m;
        _taxInclVat.Text = $"= {(c.ElectricityTaxExVat ?? 0m) * (1 + vat):0.000} c/kWh incl. VAT";

        var slot = Slot.Floor(TimeProvider.System.GetUtcNow());
        _breakdown.Text = _prices.TryGetSpot(slot, out var spot)
            ? Breakdown(_costModel.Calculate(spot, slot, c))
            : "No price for this slot";

        // A box in a hidden transfer panel does not count: its invalid text never reached the settings.
        _ok.Enabled = !_invalid.Any(box => !_transferPanels.Any(kv => kv.Key != c.TransferType && kv.Value.Contains(box)));
    }

    private static string Breakdown(CostBreakdown b) => string.Create(CultureInfo.CurrentCulture,
        $"Spot {b.SpotExVat:0.000} + VAT {b.SpotVat:0.000} + tax {b.ElectricityTaxInclVat:0.000} + transfer {b.Transfer:0.000} + margin {b.Margin:0.000} = {b.Total:0.000} c/kWh");

    // ---- Profiles ----

    private Control BuildProfiles()
    {
        foreach (var p in _edit.Profiles) _profileList.Items.Add(p);
        _profileList.SelectedIndexChanged += (_, _) =>
        {
            if (!_refreshingName) LoadProfile();
        };

        var add = SmallButton("Add", AddProfile);
        var duplicate = SmallButton("Duplicate", DuplicateProfile);
        var rename = SmallButton("Rename", () =>
        {
            _name.Focus();
            _name.SelectAll();
        });
        var delete = SmallButton("Delete", DeleteProfile);
        var listButtons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Width = 190, Margin = new Padding(0, 4, 0, 0) };
        listButtons.Controls.AddRange([add, duplicate, rename, delete]);
        listButtons.MaximumSize = new Size(200, 0);

        var left = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Anchor = AnchorStyles.Top | AnchorStyles.Left };
        left.Controls.Add(_profileList);
        left.Controls.Add(listButtons);

        _name.TextChanged += (_, _) => Edit(p =>
        {
            p.Name = _name.Text;
            // Re-setting the item refreshes the shown name; the list deselects and reselects it on the way,
            // which must not reload the editor (that would move the caret out of the name box).
            _refreshingName = true;
            try
            {
                _profileList.Items[_profileList.SelectedIndex] = p;
            }
            finally
            {
                _refreshingName = false;
            }
        });
        _exe.TextChanged += (_, _) => Edit(p => p.ExePath = _exe.Text.Trim());
        _flags.TextChanged += (_, _) => Edit(p => p.Flags = _flags.Text);
        _workDir.TextChanged += (_, _) => Edit(p => p.WorkingDirectory = string.IsNullOrWhiteSpace(_workDir.Text) ? null : _workDir.Text.Trim());
        _active.CheckedChanged += (_, _) => Edit(p =>
        {
            if (_active.Checked) _edit.ActiveProfileId = p.Id;
            else if (_edit.ActiveProfileId == p.Id) _edit.ActiveProfileId = null;
        });
        _removeProgram.Click += (_, _) => _flags.Text = ProfileValidator.RemoveLeadingProgram(_flags.Text);   // only on this click
        _flagsIssueRow.Controls.AddRange([_flagsIssue, _removeProgram]);
        _joinLines.Click += (_, _) => _flags.Text = ProfileValidator.JoinLines(_flags.Text);   // only on this click
        _flagsLinesRow.Controls.AddRange([_flagsLines, _joinLines]);

        var browseExe = SmallButton("Browse…", () =>
        {
            if (MinerExeBrowser.Browse(this, _exe.Text) is { } path) _exe.Text = path;
        });
        var browseDir = SmallButton("Browse…", () =>
        {
            var start = string.IsNullOrWhiteSpace(_workDir.Text) ? _exe.Text : _workDir.Text;
            if (MinerExeBrowser.BrowseFolder(this, start) is { } folder) _workDir.Text = folder;
        });

        StretchRow(_editor, "Name", _name, stretch: true);
        StretchRow(_editor, "Program", _exe, browseExe, stretch: true);
        StretchRow(_editor, "", _exeMissing);
        StretchRow(_editor, "Flags", _flags, stretch: true);
        StretchRow(_editor, "", _flagsIssueRow);
        StretchRow(_editor, "", _flagsLinesRow);
        StretchRow(_editor, "Working folder", _workDir, browseDir, stretch: true);
        StretchRow(_editor, "", _active);
        StretchRow(_editor, "", new Label
        {
            Text = "Flags are passed to the program word for word. Example: --algorithm x --pool pool.example.com:3333 --wallet YOUR_WALLET_ADDRESS",
            AutoSize = true,
            MaximumSize = new Size(360, 0),
            ForeColor = SystemColors.GrayText,
        });
        EndRows(_editor);
        _editor.Margin = new Padding(0);

        var split = new TableLayoutPanel { ColumnCount = 2, RowCount = 1, Dock = DockStyle.Fill };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        split.Controls.Add(left, 0, 0);
        split.Controls.Add(_editor, 1, 0);

        if (_profileList.Items.Count > 0)
            _profileList.SelectedItem = _edit.ActiveProfile ?? _edit.Profiles[0];
        LoadProfile();
        return split;
    }

    private MinerProfile? Selected => _profileList.SelectedItem as MinerProfile;

    private void LoadProfile()
    {
        _loadingProfile = true;
        try
        {
            var p = Selected;
            _editor.Enabled = p is not null;
            _name.Text = p?.Name ?? "";
            _exe.Text = p?.ExePath ?? "";
            _flags.Text = p?.Flags ?? "";
            _workDir.Text = p?.WorkingDirectory ?? "";
            _active.Checked = p is not null && _edit.ActiveProfileId == p.Id;
        }
        finally
        {
            _loadingProfile = false;
        }
        ShowProfileIssues();
    }

    private void Edit(Action<MinerProfile> change)
    {
        if (_loadingProfile || Selected is not { } p) return;
        change(p);
        ShowProfileIssues();
    }

    private void ShowProfileIssues()
    {
        var issues = Selected is { } p ? ProfileValidator.Check(p, File.Exists) : [];
        _exeMissing.Visible = issues.Contains(ProfileIssue.ExeMissing);
        _flagsIssueRow.Visible = issues.Contains(ProfileIssue.FlagsStartWithProgram);
        _flagsLinesRow.Visible = issues.Contains(ProfileIssue.FlagsSpanLines);
    }

    private void AddProfile()
    {
        var p = new MinerProfile { Name = "New profile" };
        _edit.Profiles.Add(p);
        _edit.ActiveProfileId ??= p.Id;
        _profileList.Items.Add(p);
        _profileList.SelectedItem = p;
        _name.Focus();
        _name.SelectAll();
    }

    private void DuplicateProfile()
    {
        if (Selected is not { } source) return;
        var p = new MinerProfile
        {
            Name = $"{source.Name} (copy)",
            ExePath = source.ExePath,
            Flags = source.Flags,
            WorkingDirectory = source.WorkingDirectory,
        };
        _edit.Profiles.Add(p);
        _profileList.Items.Add(p);
        _profileList.SelectedItem = p;
    }

    private void DeleteProfile()
    {
        if (Selected is not { } p) return;
        if (MessageBox.Show(this, $"Delete profile \"{p.Name}\"?", "WattHash", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            return;

        var index = _profileList.SelectedIndex;
        _edit.Profiles.Remove(p);
        _profileList.Items.Remove(p);
        if (_edit.ActiveProfileId == p.Id) _edit.ActiveProfileId = _edit.Profiles.FirstOrDefault()?.Id;
        if (_profileList.Items.Count > 0) _profileList.SelectedIndex = Math.Min(index, _profileList.Items.Count - 1);
        LoadProfile();
    }

    // ---- GPU restore ----

    private Control BuildRestore()
    {
        var r = _edit.Restore;
        var t = StretchTable();

        _restoreEnabled.Checked = r.Enabled;
        _restoreEnabled.CheckedChanged += (_, _) =>
        {
            r.Enabled = _restoreEnabled.Checked;
            _restoreOnPause.Enabled = _restoreEnabled.Checked;
        };
        SpanRow(t, _restoreEnabled);

        _restoreOnPause.Checked = r.RunOnPause;
        _restoreOnPause.Enabled = r.Enabled;
        _restoreOnPause.CheckedChanged += (_, _) => r.RunOnPause = _restoreOnPause.Checked;
        SpanRow(t, _restoreOnPause);

        _restoreExe.Text = r.ExePath ?? "";
        _restoreExe.TextChanged += (_, _) => r.ExePath = string.IsNullOrWhiteSpace(_restoreExe.Text) ? null : _restoreExe.Text.Trim();
        var browse = SmallButton("Browse…", () =>
        {
            if (MinerExeBrowser.Browse(this, _restoreExe.Text, "Select the restore program") is { } path) _restoreExe.Text = path;
        });
        StretchRow(t, "Program", _restoreExe, browse, stretch: true);

        _restoreArgs.Text = r.Arguments;
        _restoreArgs.TextChanged += (_, _) =>
        {
            r.Arguments = _restoreArgs.Text;
            if (!_settingArgs) SelectSlotFromArguments();
        };
        StretchRow(t, "Arguments", _restoreArgs);

        _slot.Items.AddRange(["1", "2", "3", "4", "5"]);
        _slot.SelectedIndexChanged += (_, _) =>
        {
            if (_slot.SelectedIndex < 0 || _settingArgs) return;
            _settingArgs = true;
            _restoreArgs.Text = $"-m -Profile{_slot.SelectedIndex + 1}";   // keeps -m: Afterburner stays minimised
            _settingArgs = false;
        };
        SelectSlotFromArguments();
        StretchRow(t, "Afterburner profile", Flow(_slot, Unit("sets the arguments to -m -ProfileN")));

        var detect = SmallButton("Detect Afterburner", () =>
        {
            if (AfterburnerLocator.Find() is { } path)
            {
                _restoreExe.Text = path;
                if (string.IsNullOrWhiteSpace(_restoreArgs.Text)) _restoreArgs.Text = AfterburnerLocator.DefaultArguments;
            }
            else
            {
                MessageBox.Show(this, "MSI Afterburner was not found.", "WattHash", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        });
        StretchRow(t, "", detect);

        var help = new Label
        {
            Text = "Runs after the miner stops when you press Stop or exit WattHash, and when GPU settings left over from a previous session are restored at launch. When mining pauses because the price rises, WattHash only releases the card through the NVIDIA driver, unless \"Also run when mining pauses\" is ticked: then the command runs at every pause too, so the PC is on your everyday settings if you use it in between.",
            AutoSize = true,
            MaximumSize = new Size(560, 0),
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 6, 0, 12),
        };
        SpanRow(t, help);

        StretchRow(t, "Snapshot", _snapshotText);
        _recapture.Click += async (_, _) => await Recapture();
        StretchRow(t, "", _recapture);
        StretchRow(t, "", _recaptureResult);
        EndRows(t);
        _recapture.Enabled = _controller.State.CanRecapture;
        if (!_recapture.Enabled) _recaptureResult.Text = "Available in Stopped mode, with no miner running and no GPU restore pending.";
        ShowSnapshot();
        return t;
    }

    private void SelectSlotFromArguments()
    {
        var match = ProfileSlot().Match(_restoreArgs.Text);
        _settingArgs = true;
        _slot.SelectedIndex = match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) - 1 : -1;
        _settingArgs = false;
    }

    [GeneratedRegex(@"-Profile([1-5])\b", RegexOptions.IgnoreCase)]
    private static partial Regex ProfileSlot();

    private async Task Recapture()
    {
        _recapture.Enabled = false;
        try
        {
            var captured = await Task.Run(() => _controller.RecaptureSnapshotAsync());
            _recaptureResult.Text = captured
                ? "Captured the current GPU settings."
                : "Not captured: it needs Stopped mode, no miner running, no GPU restore pending and a working GPU driver.";
        }
        catch (Exception ex)
        {
            _log.Error("Snapshot re-capture failed", ex);
            _recaptureResult.Text = $"Not captured: {ex.Message}";
        }
        ShowSnapshot();
        _recapture.Enabled = _controller.State.CanRecapture;
    }

    private void ShowSnapshot()
    {
        var file = _snapshots.Load();
        if (file.TakenUtc is not { } at)
        {
            _snapshotText.Text = file.RestorePending ? "No snapshot yet — a GPU restore is pending" : "No snapshot yet";
            return;
        }

        var gpus = file.Gpus.Count == 0
            ? "no NVIDIA GPU found"
            : string.Join("; ", file.Gpus.Select(g => string.Create(CultureInfo.CurrentCulture, $"{g.PowerLimitMw / 1000.0:0.#} W on {g.Name}")));
        _snapshotText.Text = $"{gpus}, captured {FinnishTime.ToLocal(at).ToString("d.M. HH:mm", CultureInfo.InvariantCulture)}";
    }

    // ---- About ----

    private Control BuildAbout()
    {
        var t = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };

        // The name; a logo takes its place later.
        t.Controls.Add(new Label { Text = "WattHash", Font = _titleFont, AutoSize = true, Margin = new Padding(0) });
        t.Controls.Add(new Label { Text = AboutInfo.CurrentVersionText, AutoSize = true, ForeColor = SystemColors.GrayText });
        t.Controls.Add(new Label { Text = "Runs a crypto miner only while Nord Pool electricity is cheap. Currently optimized and tested only for Finland.", AutoSize = true, Margin = new Padding(0, 8, 0, 10) });

        var icon = new PictureBox
        {
            Image = _gitHubMark,
            SizeMode = PictureBoxSizeMode.Zoom,
            Size = new Size(32, 32),
            Cursor = Cursors.Hand,
            Margin = new Padding(0, 0, 8, 0),
        };
        icon.Click += (_, _) => Open(AboutInfo.RepoUrl);
        var links = new FlowLayoutPanel { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        links.Controls.AddRange([
            Link("github.com/demus82/WattHash", AboutInfo.RepoUrl),
            Link("Report a problem", AboutInfo.IssuesUrl),
            Flow(new Label { Text = "Contact:", AutoSize = true, Margin = new Padding(0) }, Link(AboutInfo.ContactEmail, AboutInfo.CurrentContactUrl)),
        ]);
        t.Controls.Add(Flow(icon, links));

        t.Controls.Add(new Label
        {
            Text = "Prices: porssisahko.net, spot-hinta.fi and Elering.\nMIT licence. No warranty: mining and GPU settings are at your own risk.",
            AutoSize = true,
            Margin = new Padding(0, 8, 0, 8),
        });

        t.Controls.Add(Flow(SmallButton("Open app folder", () => Open(_appFolder)), Unit("logs and settings, e.g. to attach a log to a report")));
        AddDonations(t);
        return t;
    }

    /// <summary>A gift, never a payment (the owner's wish, for Finnish tax law), and no limit on the coins; the README has the full text.</summary>
    private void AddDonations(TableLayoutPanel t)
    {
        var heading = Flow(new Label { Text = "Donations", Font = _headingFont, AutoSize = true, Margin = new Padding(0) }, _donationHint);
        heading.Margin = new Padding(0, 14, 0, 0);
        t.Controls.Add(heading);
        t.Controls.Add(new Label
        {
            Text = "Completely optional: an unconditional personal gift, not payment for the software or any work, and with no right to features or support. "
                + "Send only on the network named beside the address: a transfer can't be undone.",
            AutoSize = true,
            MaximumSize = new Size(700, 0),
            Margin = new Padding(0, 4, 0, 4),
        });

        var table = Table(3);
        table.Margin = new Padding(0);
        foreach (var donation in AboutInfo.Donations)
        {
            table.Controls.Add(new Label { Text = donation.Network, AutoSize = true, Margin = new Padding(0, 0, 12, 3) });
            table.Controls.Add(Link(donation.Address, () => CopyAddress(donation)));
            table.Controls.Add(new Label { Text = donation.Accepts, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(12, 0, 0, 3) });
        }
        t.Controls.Add(table);
    }

    private void CopyAddress(DonationAddress donation)
    {
        try
        {
            _toClipboard(donation.Address);
            _donationHint.Text = $"{donation.Network} address copied. Compare it after pasting.";
        }
        catch (Exception ex)
        {
            _log.Error("Could not copy a donation address", ex);
            _donationHint.Text = "Could not copy: another program is using the clipboard. Try again.";
        }
    }

    private LinkLabel Link(string text, string url) => Link(text, () => Open(url));

    private static LinkLabel Link(string text, Action click)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 0, 2) };
        link.LinkClicked += (_, _) => click();
        return link;
    }

    /// <summary>A link or folder that won't open is logged; the dialog stays as it is.</summary>
    private void Open(string target)
    {
        try
        {
            _open(target);
        }
        catch (Exception ex)
        {
            _log.Error($"Could not open {target}", ex);
        }
    }

    // ---- layout helpers ----

    private static TabPage Page(string title, Control content)
    {
        var page = new TabPage(title) { Padding = new Padding(10), AutoScroll = true };
        page.Controls.Add(content);
        return page;
    }

    private static TableLayoutPanel Table(int columns)
    {
        // May shrink: scaling to the display also multiplies the size its already large text had set, and the tab would scroll.
        var t = new TableLayoutPanel { ColumnCount = columns, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        for (var i = 0; i < columns; i++) t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    private static void Row(TableLayoutPanel t, string caption, Control control, Control? extra = null)
    {
        var row = t.RowCount++;
        if (caption.Length > 0) t.Controls.Add(Caption(caption), 0, row);
        control.Anchor = AnchorStyles.Left;
        t.Controls.Add(control, 1, row);
        if (extra is not null) t.Controls.Add(extra, 2, row);
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 6, 10, 0) };

    /// <summary>A table that fills its page: caption, a field that takes the spare width, and a button column.</summary>
    private static TableLayoutPanel StretchTable()
    {
        var t = new TableLayoutPanel { ColumnCount = 3, Dock = DockStyle.Fill };
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        return t;
    }

    /// <summary>Caption, then the control; it stretches with the window when asked. Without a button it spans the button column too.</summary>
    private static void StretchRow(TableLayoutPanel t, string caption, Control control, Control? button = null, bool stretch = false)
    {
        var row = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        if (caption.Length > 0) t.Controls.Add(Caption(caption), 0, row);
        control.Anchor = stretch ? AnchorStyles.Left | AnchorStyles.Right : AnchorStyles.Left;
        t.Controls.Add(control, 1, row);
        if (button is null) t.SetColumnSpan(control, 2);
        else t.Controls.Add(button, 2, row);
    }

    private static void SpanRow(TableLayoutPanel t, Control control)
    {
        var row = t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        t.Controls.Add(control, 0, row);
        t.SetColumnSpan(control, 3);
    }

    /// <summary>A last, empty row takes the spare height, so the rows above stay at the top.</summary>
    private static void EndRows(TableLayoutPanel t)
    {
        t.RowCount++;
        t.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
    }

    private static Label Unit(string text) => new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 6, 0, 0) };

    private static FlowLayoutPanel ResetRow(Control unit, Action reset, Control? after = null)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        flow.Controls.Add(unit);
        flow.Controls.Add(SmallButton("Reset to default", reset));
        if (after is not null) flow.Controls.Add(after);
        return flow;
    }

    private static FlowLayoutPanel Flow(params Control[] controls)
    {
        var flow = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
        flow.Controls.AddRange(controls);
        return flow;
    }

    private static Button SmallButton(string text, Action click)
    {
        var button = new Button { Text = text, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
        button.Click += (_, _) => click();
        return button;
    }
}

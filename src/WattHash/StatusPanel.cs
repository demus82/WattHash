using System.Globalization;
using WattHash.Core.Control;
using WattHash.Core.Gpu;
using WattHash.Core.Pricing;

namespace WattHash;

/// <summary>
/// The main window's information (spec §7.9, layout of 2026-12-21): one grid, one fact per row, every value in the
/// same column. Top to bottom: the status and anything that explains it, the prices in time order, then the session
/// and background lines. Blank space, not rules, separates the three groups.
/// </summary>
internal sealed class StatusPanel : TableLayoutPanel
{
    private const int ValueWidth = 380;
    private const int GroupGap = 12;

    private readonly Font _bold;
    private readonly Label _status;
    private readonly Label _info = Value(ValueWidth);
    private readonly FlowLayoutPanel _warnings = new() { FlowDirection = FlowDirection.TopDown, AutoSize = true, WrapContents = false, Margin = new Padding(0) };
    private readonly Label _nowCaption = Caption("Now");
    private readonly Label _nowPrice = Value();
    private readonly Label _nowVerdict = Value();
    private readonly Label _nextSlotPrice = Value();
    private readonly Label _nextHourPrice = Value();
    private readonly Label _nextHourTimes = Value();
    private readonly Label _cheapWindow = Value();
    private readonly Label _runtime = Value();
    private readonly Label _gpu = Value(ValueWidth);
    private readonly Label _prices = Value(ValueWidth);
    private IReadOnlyList<UiWarning>? _shownWarnings;
    private bool _shownCanBrowse;

    public StatusPanel()
    {
        _bold = new Font(Font, FontStyle.Bold);
        _status = Value(ValueWidth);
        _status.Font = _bold;

        ColumnCount = 3;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = new Padding(0);
        for (var i = 0; i < 3; i++) ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        AddRow(Caption("Status"), _status, span: true);
        AddRow(null, _info, span: true);
        AddRow(null, _warnings, span: true);

        AddRow(_nowCaption, _nowPrice, extra: _nowVerdict, gap: true);
        AddRow(Caption("Next 15 min"), _nextSlotPrice);
        AddRow(Caption("Next hour avg"), _nextHourPrice, extra: _nextHourTimes);
        AddRow(Caption("Next cheap window"), _cheapWindow, span: true);

        AddRow(Caption("Runtime"), _runtime, span: true, gap: true);
        AddRow(Caption("GPU"), _gpu, span: true);
        AddRow(Caption("Prices"), _prices, span: true);

        foreach (var price in new[] { _nowPrice, _nextSlotPrice, _nextHourPrice, _cheapWindow }) price.Text = "—";
        _info.Visible = false;
        _warnings.Visible = false;
    }

    /// <summary>The Browse… button beside the "miner missing" warning was clicked.</summary>
    public event Action? BrowseRequested;

    public void Render(ControllerState state, decimal? threshold, DateTimeOffset nowUtc, bool canBrowse, bool exiting)
    {
        if (state.Dashboard is { } d)
        {
            _nowCaption.Text = $"Now ({Local(d.CurrentSlotUtc)}–{Local(d.CurrentSlotUtc + Slot.Length)})";
            _nowPrice.Text = Price(d.CurrentTotal);
            _nowVerdict.Text = threshold is not { } t ? "no threshold set"
                : d.CurrentUnderThreshold switch { true => $"✔ under {t:0.00}", false => $"✖ over {t:0.00}", null => "" };
            _nextSlotPrice.Text = Price(d.NextSlotTotal);
            _nextHourPrice.Text = Price(d.NextHourAverage);
            _nextHourTimes.Text = $"({Local(d.NextHourStartUtc)}–{Local(d.NextHourStartUtc.AddHours(1))})";
            _cheapWindow.Text = d.NextCheapWindowUtc is not { } w ? "none in known prices"
                : w <= nowUtc ? "now" : $"starts {Local(w)} ({Duration(w - nowUtc)})";
        }

        _status.Text = exiting ? "exiting — stopping the miner and restoring GPU settings…" : state.StatusText;
        _status.ForeColor = exiting ? SystemColors.ControlText : StatusColor(state);
        _info.Text = state.InfoText ?? "";
        _info.Visible = state.InfoText is not null;
        _runtime.Text = $"{Duration(state.Runtime)} · Downtime {Duration(state.Downtime)}";
        _gpu.Text = GpuText(state);
        _prices.Text = PricesText(state.PriceStatus, nowUtc);
        RenderWarnings(state.Warnings, canBrowse);
    }

    /// <summary>Colour only backs up the words: green while the miner runs, red after the restart limit.</summary>
    internal static Color StatusColor(ControllerState state) =>
        state.MinerRunning ? Color.DarkGreen : state.Failed ? Color.DarkRed : SystemColors.ControlText;

    /// <summary>Where the prices came from and when: the time alone for today's fetch, with the date otherwise.</summary>
    internal static string PricesText(PriceStatus status, DateTimeOffset nowUtc)
    {
        if (status.LastSuccessUtc is not { } at) return "none yet";
        var when = FinnishTime.LocalDate(at) == FinnishTime.LocalDate(nowUtc)
            ? Local(at)
            : FinnishTime.ToLocal(at).ToString("d.M. HH:mm", CultureInfo.InvariantCulture);
        return status.LastProvider is { } provider ? $"{provider}, updated {when}" : $"updated {when}";
    }

    /// <summary>A failed GPU step says so here too; a failed restore command alone shows only in the warning row.</summary>
    internal static string GpuText(ControllerState state) => (state.Gpu, state.LastGpuReport) switch
    {
        (GpuMode.Released, { Sequence: GpuSequence.Release } r) when !GpuStepsOk(r) => $"release had problems {Local(r.AtUtc)}",
        (GpuMode.Released, { Sequence: GpuSequence.Release, CommandStarted: true } r) => $"restored {Local(r.AtUtc)}",   // RunOnPause
        (GpuMode.Released, _) => state.GpuSinceUtc is { } since ? $"released {Local(since)}" : "released",
        (GpuMode.Mining, _) => "miner's settings",
        (_, { Sequence: GpuSequence.FullRestore } r) when !GpuStepsOk(r) => $"restore had problems {Local(r.AtUtc)}",
        (_, { Sequence: GpuSequence.FullRestore } r) => $"restored {Local(r.AtUtc)}",
        _ => "system settings",
    };

    private static bool GpuStepsOk(RestoreReport report) =>
        report.Steps.All(s => s.Ok || s.Name == RestoreService.RestoreCommandStep);

    internal static string Local(DateTimeOffset utc) => FinnishTime.ToLocal(utc).ToString("HH:mm", CultureInfo.InvariantCulture);

    internal static string Price(decimal? total) => total is { } p ? $"{p:0.00} c/kWh" : "—";

    private static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes:00} min" : $"{t.Minutes} min";
    }

    private void RenderWarnings(IReadOnlyList<UiWarning> warnings, bool canBrowse)
    {
        if (_shownWarnings is not null && warnings.SequenceEqual(_shownWarnings) && canBrowse == _shownCanBrowse) return;
        _shownWarnings = warnings;
        _shownCanBrowse = canBrowse;

        // Rows made after the window was scaled to its display get the same factor here; the status label shows which.
        var scale = _status.MaximumSize.Width / (float)ValueWidth;

        _warnings.SuspendLayout();
        foreach (var old in _warnings.Controls.Cast<Control>().ToList()) old.Dispose();
        _warnings.Controls.Clear();
        foreach (var warning in warnings)
        {
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            row.Controls.Add(new Label
            {
                Text = "⚠ " + warning.Text,
                AutoSize = true,
                UseMnemonic = false,
                MaximumSize = new Size(ValueWidth - 90, 0),
                ForeColor = Color.DarkRed,
                Margin = new Padding(0, 6, 6, 3),
            });
            if (warning.Kind == UiWarningKind.MinerMissing && canBrowse)
            {
                var browse = new Button { Text = "Browse…", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(80, 0) };
                browse.Click += (_, _) => BrowseRequested?.Invoke();
                row.Controls.Add(browse);
            }
            if (scale != 1f) row.Scale(new SizeF(scale, scale));
            _warnings.Controls.Add(row);
        }
        _warnings.Visible = warnings.Count > 0;
        _warnings.ResumeLayout();
    }

    private void AddRow(Label? caption, Control value, Label? extra = null, bool span = false, bool gap = false)
    {
        var row = RowCount++;
        RowStyles.Add(new RowStyle(SizeType.AutoSize));
        var top = gap ? GroupGap : 2;
        if (caption is not null)
        {
            caption.Margin = new Padding(0, top, 24, 2);
            Controls.Add(caption, 0, row);
        }
        value.Margin = value is Label ? new Padding(0, top, 16, 2) : value.Margin;
        Controls.Add(value, 1, row);
        if (extra is not null)
        {
            extra.Margin = new Padding(0, top, 0, 2);
            Controls.Add(extra, 2, row);
        }
        else if (span)
        {
            SetColumnSpan(value, 2);
        }
    }

    private static Label Caption(string text) => new() { Text = text, AutoSize = true };

    /// <summary>UseMnemonic off: values can hold paths and Windows messages, and a label drops an "&amp;" otherwise.</summary>
    private static Label Value(int maxWidth = 0) => new() { AutoSize = true, UseMnemonic = false, MaximumSize = new Size(maxWidth, 0) };

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);   // the labels first: the status label uses the bold font
        if (disposing) _bold.Dispose();
    }
}

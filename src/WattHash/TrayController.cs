using WattHash.Core.Control;

namespace WattHash;

/// <summary>The tray icon: tooltip with status and price, and the Show / Start / Stop / Override / Exit menu (spec §7.9).</summary>
internal sealed class TrayController : IDisposable
{
    /// <summary>NotifyIcon.Text holds at most 127 characters.</summary>
    private const int MaxTooltip = 127;

    private readonly NotifyIcon _icon;
    private readonly Icon _image = new(Branding.AppIcon, SystemInformation.SmallIconSize);   // the frame drawn for the tray's size
    private readonly ToolStripMenuItem _start;
    private readonly ToolStripMenuItem _stop;
    private readonly ToolStripMenuItem _override;
    private bool _disposed;

    public TrayController(Action show, Action start, Action stop, Action overrideNow, Action exit)
    {
        _start = new ToolStripMenuItem("Start", null, (_, _) => start());
        _stop = new ToolStripMenuItem("Stop", null, (_, _) => stop());
        _override = new ToolStripMenuItem("Override", null, (_, _) => overrideNow());
        var menu = new ContextMenuStrip();
        menu.Items.AddRange([
            new ToolStripMenuItem("Show", null, (_, _) => show()) { Font = new Font(menu.Font, FontStyle.Bold) },
            new ToolStripSeparator(), _start, _stop, _override, new ToolStripSeparator(),
            new ToolStripMenuItem("Exit", null, (_, _) => exit()),
        ]);

        _icon = new NotifyIcon { Icon = _image, Text = "WattHash", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => show();
    }

    public NotifyIcon Icon => _icon;

    public void Render(ControllerState state, string? price)
    {
        if (_disposed) return;
        var tooltip = price is null ? $"WattHash — {state.StatusText}" : $"WattHash — {state.StatusText} · {price}";
        _icon.Text = tooltip.Length <= MaxTooltip ? tooltip : tooltip[..(MaxTooltip - 1)] + "…";
        _start.Enabled = MainForm.CanStart(state);
        _stop.Enabled = MainForm.CanStop(state);
        _override.Enabled = MainForm.CanOverride(state);
    }

    /// <summary>Exit disposes it before the window closes; the window's own Dispose calls it again.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _icon.Visible = false;
        _icon.ContextMenuStrip?.Dispose();
        _icon.Dispose();
        _image.Dispose();
    }
}

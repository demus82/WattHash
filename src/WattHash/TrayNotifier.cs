using WattHash.Core.Control;

namespace WattHash;

/// <summary>Tray balloons. The controller calls it from any thread; the balloon is shown on the UI thread.</summary>
internal sealed class TrayNotifier : INotifier
{
    private NotifyIcon? _icon;
    private Control? _ui;

    public void Attach(NotifyIcon icon, Control ui)
    {
        _icon = icon;
        _ui = ui;
    }

    public void Notify(UiWarning warning)
    {
        var ui = _ui;
        if (ui is null || ui.IsDisposed || !ui.IsHandleCreated) return;
        var icon = warning.Kind == UiWarningKind.MinerFailing ? ToolTipIcon.Error : ToolTipIcon.Warning;
        ui.BeginInvoke(() =>
        {
            if (_icon is { Visible: true } tray) tray.ShowBalloonTip(10_000, "WattHash", warning.Text, icon);
        });
    }
}

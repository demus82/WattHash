using WattHash.Core.Control;
using WattHash.Core.Mining;

namespace WattHash;

/// <summary>
/// The controller's questions, shown on the UI thread and awaited by the controller (which may hold its gate).
/// UI handlers only await controller calls, so the UI thread is always free to show the dialog.
/// </summary>
internal sealed class WinFormsPrompt : IUserPrompt
{
    private Form? _owner;

    public void Attach(Form owner) => _owner = owner;

    public Task<ForeignMinerChoice> AskStopForeignMinerAsync(ForeignMiner miner) =>
        OnUiThread(owner =>
        {
            using var dialog = new ForeignMinerDialog(miner.ExePath);
            return dialog.ShowDialog(owner) == DialogResult.OK ? ForeignMinerChoice.StopMiner : ForeignMinerChoice.Cancel;
        }, ForeignMinerChoice.Cancel);

    public Task<bool> AskRestartWithNewProfileAsync(string profileName) =>
        OnUiThread(owner => MessageBox.Show(owner, "Restart miner with the new profile?", "WattHash",
            MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes, false);

    private Task<T> OnUiThread<T>(Func<Form, T> ask, T fallback)
    {
        var owner = _owner;
        if (owner is null || owner.IsDisposed || !owner.IsHandleCreated) return Task.FromResult(fallback);

        T Show()
        {
            if (!owner.Visible) owner.Show();
            if (owner.WindowState == FormWindowState.Minimized) owner.WindowState = FormWindowState.Normal;
            owner.Activate();
            return ask(owner);
        }

        if (!owner.InvokeRequired) return Task.FromResult(Show());

        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        owner.BeginInvoke(() =>
        {
            try
            {
                result.SetResult(Show());
            }
            catch (Exception ex)
            {
                result.SetException(ex);
            }
        });
        return result.Task;
    }
}

/// <summary>Spec §7.7: "A miner is already running: &lt;path&gt;. WattHash has to stop it before it can manage mining."</summary>
internal sealed class ForeignMinerDialog : Form
{
    public ForeignMinerDialog(string exePath)
    {
        // Sizes below are at 96 DPI; the first layout scales them to the display.
        SuspendLayout();
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        Text = "WattHash";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var text = new Label
        {
            Text = $"A miner is already running: {exePath}. WattHash has to stop it before it can manage mining.",
            AutoSize = true,
            UseMnemonic = false,   // a path can hold "&"
            MaximumSize = new Size(420, 0),
            Margin = new Padding(0, 0, 0, 12),
        };
        var stop = new Button { Text = "Stop miner", DialogResult = DialogResult.OK, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, AutoSize = true, Dock = DockStyle.Fill };
        buttons.Controls.AddRange([cancel, stop]);

        var layout = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill };
        layout.Controls.Add(text, 0, 0);
        layout.Controls.Add(buttons, 0, 1);
        Controls.Add(layout);
        CancelButton = cancel;
        ResumeLayout();
    }
}

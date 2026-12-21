using WattHash.Core;

namespace WattHash;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        using var single = new SingleInstance();
        if (!single.IsFirst)
        {
            single.ActivateFirst();   // a second launch brings the first window to the front
            return;
        }

        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        ApplicationConfiguration.Initialize();

        var paths = AppPaths.ForExeFolder();
        try
        {
            paths.EnsureWritable();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"WattHash can't write to its folder: {paths.Root}\n\n{ex.Message}", "WattHash", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var prompt = new WinFormsPrompt();
        var notifier = new TrayNotifier();
        using var services = CompositionRoot.Build(paths, prompt, notifier);
        services.Log.PruneOlderThan(TimeSpan.FromDays(14));
        services.Log.Info($"WattHash {AppInfo.Version} started");
        Application.ThreadException += (_, e) => services.Log.Error("Unhandled UI exception", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => services.Log.Error("Unhandled exception", e.ExceptionObject as Exception);

        using var form = new MainForm(services, prompt, notifier);
        single.OnActivateRequest(() =>
        {
            if (form.IsHandleCreated && !form.IsDisposed) form.BeginInvoke(form.ShowAndActivate);
        });

        services.Prices.Start();
        Application.Run(form);
        services.Log.Info("WattHash exited");
    }
}

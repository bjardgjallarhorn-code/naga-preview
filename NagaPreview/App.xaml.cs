using System.Windows;
using System.Windows.Threading;
using NagaPreview.Services;
namespace NagaPreview;

public partial class App : Application
{
    private bool _restarting;

    // v0.14.1 safety net: an unexpected error is written to %LOCALAPPDATA%\NagaPreview\crash.log and, where it
    // can, the app keeps running. If the window system itself fails (e.g. WPF's render thread dies after a GPU
    // driver reset in a heavy fight) it starts a fresh copy of itself (at most 3 times in 10 minutes).
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += OnUiError;
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            CrashLog.Write("unrecoverable error", args.ExceptionObject as Exception, caught: false);
            if (args.IsTerminating && !_restarting && CrashLog.AutoRestart) { _restarting = true; CrashLog.StartNewInstance(); }
        };
        TaskScheduler.UnobservedTaskException += (_, args) => { CrashLog.Write("background task", args.Exception); args.SetObserved(); };
        // Draw on the CPU unless the user turned it off (must be set before the first window appears). The live
        // previews are DWM thumbnails drawn by Windows, so this only affects the warning overlays and the settings window.
        try
        {
            if (SettingsStore.Load().SoftwareRendering)
                System.Windows.Media.RenderOptions.ProcessRenderMode = System.Windows.Interop.RenderMode.SoftwareOnly;
        }
        catch (Exception ex) { CrashLog.Write("choosing CPU drawing", ex); }
        base.OnStartup(e);
    }

    private void OnUiError(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        bool running = MainWindow is { IsLoaded: true };
        if (running && !CrashLog.IsFatal(e.Exception))
        {
            CrashLog.Write("window", e.Exception);
            e.Handled = true;   // skip what failed and keep going
            return;
        }
        CrashLog.Write(running ? "graphics / window system" : "starting up", e.Exception, caught: false);
        e.Handled = true;
        if (_restarting) return;
        _restarting = true;
        if (!running)
        {
            MessageBox.Show($"Naga Preview couldn't start: {e.Exception.Message}\n\nDetails are in {CrashLog.PathName}", "Naga Preview");
            Shutdown(1);
            return;
        }
        if (CrashLog.AutoRestart) CrashLog.StartNewInstance();
        Shutdown(1);   // this copy can't draw any more
    }
}

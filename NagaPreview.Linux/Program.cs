using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Services;

namespace NagaPreview.Linux;

internal static class Program
{
    private static bool _restarting;

    // .NET only reports ~/.local/share (or $XDG_DATA_HOME) as the local application data folder when it already exists;
    // otherwise it returns "" and settings, sounds and icons would land in whatever folder the app was started from.
    // A fresh account or a minimal desktop may not have it yet, so it is created before anything reads the settings.
    private static void EnsureDataHome()
    {
        var xdg = Environment.GetEnvironmentVariable("XDG_DATA_HOME");
        var home = Environment.GetEnvironmentVariable("HOME");
        var dir = !string.IsNullOrEmpty(xdg) && Path.IsPathRooted(xdg) ? xdg
                : !string.IsNullOrEmpty(home) ? Path.Combine(home, ".local", "share") : null;
        if (dir == null) return;
        try { Directory.CreateDirectory(dir); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static int Main(string[] args)
    {
        EnsureDataHome();
        if (args.Contains("--version")) { Console.WriteLine($"Naga Preview {AppInfo.Version} for Linux"); return 0; }
        if (args.Contains("--help") || args.Contains("-h"))
        {
            Console.WriteLine($"Naga Preview {AppInfo.Version}: live previews of your EVE Online clients, with combat, intel and module alerts.\n" +
                              "Usage: naga-preview [--version]\nSettings and logs: " + SettingsStore.DataFolder);
            return 0;
        }

        // v0.14.1 safety net: an unexpected error is written to ~/.local/share/NagaPreview/crash.log and, where it can,
        // the app keeps running (every timer and event handler is guarded). An error that ends the process starts a
        // fresh copy (at most 3 times in 10 minutes) when "Restart automatically" is on.
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
        {
            CrashLog.Write("unrecoverable error", e.ExceptionObject as Exception, caught: false);
            if (e.IsTerminating && !_restarting && CrashLog.AutoRestart) { _restarting = true; CrashLog.StartNewInstance(); }
        };
        TaskScheduler.UnobservedTaskException += (_, e) => { CrashLog.Write("background task", e.Exception); e.SetObserved(); };
        Loop.OnError = (where, e) => CrashLog.Write(where, e);

        if (!G.Init())
        {
            Console.Error.WriteLine("Naga Preview couldn't open a window: no graphical session was found (DISPLAY isn't set).");
            return 1;
        }
        if (!XConn.Open())
        {
            Console.Error.WriteLine("Naga Preview needs an X11 display. On a Wayland desktop it runs through XWayland, which should be started automatically; check that DISPLAY is set.");
            return 1;
        }
        try
        {
            new App().Run();
        }
        catch (Exception e)
        {
            CrashLog.Write("starting up", e, caught: false);
            Console.Error.WriteLine($"Naga Preview stopped: {e.Message}\nDetails are in {CrashLog.PathName}");
            return 1;
        }
        return 0;
    }
}

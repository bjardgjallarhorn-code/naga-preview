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
    // ---------- log folder checks from a terminal (for players whose logs aren't found) ----------

    private static int Fail(string message) { Console.Error.WriteLine(message); return 2; }

    private static int FindLogs()
    {
        var prefixes = LinuxPaths.ExistingPrefixes();
        Console.WriteLine(prefixes.Count == 0 ? "No Wine / Proton prefixes found in the usual places." : "Wine / Proton prefixes:");
        foreach (var p in prefixes) Console.WriteLine("  " + p);
        var logs = LinuxPaths.DetectAllEveLogs();
        Console.WriteLine(logs.Count == 0 ? "No EVE log folders found. Start EVE and log in once, or add the folder on the Performance tab." : "EVE log folders (newest first):");
        foreach (var l in logs) { Console.WriteLine("  " + l); PrintResolved(LogFolders.Resolve(l), "    "); }
        return logs.Count == 0 ? 1 : 0;
    }

    private static int CheckLogFolder(string input)
    {
        var path = LogFolders.Normalize(input, out var problem);
        if (path == null) return Fail(problem ?? "That isn't a folder.");
        Console.WriteLine("Folder: " + path);
        var r = LogFolders.Resolve(path);
        PrintResolved(r, "  ");
        return r.Usable ? 0 : 1;
    }

    private static void PrintResolved(LogFolders.Resolved r, string indent)
    {
        if (r.Problem != null) { Console.WriteLine(indent + "Problem: " + r.Problem); return; }
        foreach (var (what, folder) in new[] { ("Game logs", r.GameLogs), ("Chat logs", r.ChatLogs) })
        {
            if (folder == null) { Console.WriteLine($"{indent}{what}: not in this folder"); continue; }
            var a = LogFolders.Describe(folder);
            Console.WriteLine($"{indent}{what}: {folder}  ({(a.Problem ?? $"{a.Logs} logs, newest {LogFolders.Age(a.NewestUtc)}")})");
        }
        if (r.Note != null) Console.WriteLine(indent + r.Note);
    }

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
                              "Usage: naga-preview [--version]\n" +
                              "       naga-preview --find-logs              list the EVE log folders found on this computer\n" +
                              "       naga-preview --check-log-folder PATH  show what Naga Preview would read from a folder\n" +
                              "Settings and logs: " + SettingsStore.DataFolder);
            return 0;
        }
        if (args.Contains("--find-logs")) return FindLogs();
        if (Array.IndexOf(args, "--check-log-folder") is var at and >= 0)
            return at + 1 < args.Length ? CheckLogFolder(args[at + 1]) : Fail("--check-log-folder needs a folder, e.g. naga-preview --check-log-folder ~/Games/eve");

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

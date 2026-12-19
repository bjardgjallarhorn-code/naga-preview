using System.Diagnostics;
using NagaPreview.Linux.Native;
using NagaPreview.Linux.Platform;
using NagaPreview.Linux.Ui;
using NagaPreview.Linux.Windows;
using NagaPreview.Models;
using NagaPreview.Services;

namespace NagaPreview.Linux;

// Performance tab: minimizing inactive / idle clients, the per-preview Active checkbox, preview frame rate,
// where EVE's logs are (Linux: inside the Wine / Proton prefix) and the v0.14.1 stability options.
internal sealed partial class App
{
    private readonly Dictionary<nint, DateTime> _clientActivity = new();
    private nint _autoMinimizeBox, _idleMinimizeBox, _idleMinutesBox, _neverMinimizePanel, _restartAfterErrorBox, _stabilityStatus;
    private nint _fpsSlider, _fpsText, _logFolderBox, _logFolderStatus, _autoLogsBox;
    private int _shownCaught;
    private string? _detectedLogs;
    private long _nextLogCheck;

    private bool ReadsGameLogs => _settings.CombatAlertsEnabled || _settings.LogTankEstimationEnabled || _settings.IdleMinimizeEnabled || ModuleIconsWanted;

    private nint BuildPerformanceTab()
    {
        var page = G.VBox(3);
        G.Add(page, G.Heading("Minimize inactive clients", 0));
        G.Add(page, _autoMinimizeBox = G.Check("When an EVE client becomes active, minimize the other EVE clients", _settings.AutoMinimizeInactive, on =>
        {
            _settings.AutoMinimizeInactive = on;
            SettingsStore.Save(_settings);
            SetStatus(on ? "Inactive EVE clients will be minimized when you switch clients." : "Auto-minimize turned off.");
            _statusHeld = true;
        }));
        G.Add(page, Hint("A minimized EVE client stops rendering, which frees GPU and CPU for the one you are playing. Switching back restores it (via a preview, a hotkey, the client list or Alt+Tab); restoring takes a moment. Previews of minimized clients show their last frame, but combat-log alerts keep working because they come from the game logs."));

        G.Add(page, G.Heading("Minimize idle clients", 12));
        var idle = G.HBox(4);
        G.Add(idle, _idleMinimizeBox = G.Check("Minimize a client after", _settings.IdleMinimizeEnabled, on => { _settings.IdleMinimizeEnabled = on; SaveIdleMinutes(); }));
        G.Add(idle, _idleMinutesBox = G.Entry(_settings.IdleMinimizeMinutes.ToString(), 4, _ => SaveIdleMinutes()));
        G.Add(idle, G.Label("minutes with no game-log activity", wrap: false));
        G.Add(page, idle);
        G.Add(page, Hint("Any new line in the character's game log counts as activity (combat, mining, notifications, warnings). The client you are in and clients marked Active never idle out. A preview shows MINIMIZED while its client is minimized."));

        G.Add(page, G.Heading("Always active (never minimized). Same as the Active checkbox on each preview:", 12));
        G.Add(page, _neverMinimizePanel = G.Wrap());
        var now = G.Wrap();
        G.Flow(now, G.Button("Minimize all inactive clients now", MinimizeNow));
        G.Add(page, G.Margin(now, 0, 8, 0, 0));

        G.Add(page, G.Heading("Preview refresh rate", 14));
        var fps = G.HBox(8);
        G.Add(fps, _fpsSlider = G.Slider(1, 60, 1, _linux.PreviewFps, 220, v =>
        {
            _linux.PreviewFps = (int)v;
            G.Text(_fpsText, $"{_linux.PreviewFps} frames per second");
            _linux.Save();
        }));
        G.Add(fps, _fpsText = G.Label($"{_linux.PreviewFps} frames per second", "heading", wrap: false));
        G.Add(page, fps);
        G.Add(page, Hint("How often each preview redraws its client picture. The scaling is done by the X server, but lower is lighter on older machines; 10–20 is plenty for watching other clients. Warnings always animate smoothly."));

        G.Add(page, G.Heading("EVE log folder", 14));
        G.Add(page, Hint("Combat, tank, idle and module alerts read EVE's game logs; intel reads its chat logs. Under Wine or Proton they are inside the prefix, e.g. ~/.steam/steam/steamapps/compatdata/8500/pfx/drive_c/users/steamuser/Documents/EVE/logs. Naga Preview finds the folder by itself; set it here if it picks the wrong one."));
        G.Add(page, _autoLogsBox = G.Check("Find EVE's log folder automatically (Steam / Proton, Lutris, Bottles, Wine)", _linux.AutoDetectLogs, on =>
        {
            _linux.AutoDetectLogs = on;
            _linux.Save();
            ApplyLogFolders();
        }));
        var folder = G.HBox(4);
        G.Add(folder, _logFolderBox = G.Entry(LogFolderSetting() ?? "", 40, text => { SetLogFolder(text.Trim()); }), expand: true);
        G.Add(folder, G.Button("Browse…", () =>
        {
            if (G.PickFolder(_window, "Choose EVE's logs folder (the one holding Gamelogs and Chatlogs)", _detectedLogs) is { } picked) SetLogFolder(picked);
        }));
        G.Add(folder, G.Button("Detect again", () => { _linux.AutoDetectLogs = true; G.SetChecked(_autoLogsBox, true); _linux.Save(); ApplyLogFolders(); }));
        G.Add(page, folder);
        G.Add(page, _logFolderStatus = G.Label("", "status"));

        G.Add(page, G.Heading("Stability", 14));
        G.Add(page, Hint("If something unexpected goes wrong (an unusual log line, a preview that fails to draw), Naga Preview writes the details to crash.log and keeps running. If it hits an error it can't continue from, it can start a fresh copy of itself."));
        G.Add(page, _restartAfterErrorBox = G.Check("Restart Naga Preview automatically after an error it can't recover from (at most 3 times in 10 minutes)", _settings.RestartAfterError, on =>
        {
            _settings.RestartAfterError = on;
            CrashLog.AutoRestart = on;
            SettingsStore.Save(_settings);
        }));
        G.Add(page, Hint("Naga Preview's own drawing (previews, glows, labels) uses Cairo on the X server, so the Windows option to draw on the CPU isn't needed here."));
        var stability = G.Wrap();
        G.Flow(stability, G.Button("Open the crash log folder", OpenCrashFolder));
        G.Flow(stability, G.Button("Restart Naga Preview now", RestartApp));
        G.Add(page, G.Margin(stability, 0, 6, 0, 0));
        G.Add(page, _stabilityStatus = Status());

        CrashLog.AutoRestart = _settings.RestartAfterError;
        _combat.OnLineError = ex => CrashLog.Write("reading a game log line", ex);
        _chat.OnLineError = ex => CrashLog.Write("reading a chat log line", ex);
        AfterShow += () =>
        {
            RebuildNeverMinimizePanel();
            UpdateStabilityInfo();
            if (Environment.GetCommandLineArgs().Contains("--restarted-after-error"))
            {
                SetStatus("Naga Preview restarted itself after an error it couldn't recover from (details in crash.log, Performance tab).");
                _statusHeld = true;
            }
        };
        return page;
    }

    // ---------- idle / active ----------

    private bool IsKeptActive(EveClient client) => _settings.NeverMinimize.Contains(client.DisplayName, StringComparer.OrdinalIgnoreCase);

    // The Active checkbox on a preview: ticked = bring the client up and keep it up; unticked = minimize it now.
    private void OnKeepActiveToggled(PreviewWindow preview, bool keep)
    {
        var client = preview.Client;
        _settings.NeverMinimize.RemoveAll(n => n.Equals(client.DisplayName, StringComparison.OrdinalIgnoreCase));
        if (keep) _settings.NeverMinimize.Add(client.DisplayName);
        SettingsStore.Save(_settings);
        SyncKeepActiveBoxes();
        RebuildNeverMinimizePanel();
        if (keep)
        {
            _clientActivity[client.Handle] = DateTime.UtcNow;
            Wm.Activate((nuint)client.Handle);
            SetStatus($"{client.DisplayName}: active (won't be auto-minimized).");
        }
        else
        {
            Wm.Minimize((nuint)client.Handle);
            SetStatus($"{client.DisplayName}: inactive, minimized.");
        }
        _statusHeld = true;
    }

    private void SyncKeepActiveBoxes()
    {
        foreach (var preview in _previews.Values) preview.SetKeepActive(IsKeptActive(preview.Client));
    }

    // Called on every client refresh (about every 1.5 s).
    private void CheckIdleClients()
    {
        var now = DateTime.UtcNow;
        var foreground = (nint)Wm.ActiveWindow();
        var limit = TimeSpan.FromMinutes(Math.Clamp(_settings.IdleMinimizeMinutes, 1, 240));
        foreach (var handle in _clientActivity.Keys.Where(h => _clients.All(c => c.Handle != h)).ToArray()) _clientActivity.Remove(handle);
        foreach (var client in _clients)
        {
            if (!_clientActivity.TryGetValue(client.Handle, out var last)) last = now;   // first seen counts as active
            if (client.Handle == foreground) last = now;
            if (client.IsLoggedIn && _combat.GetLastActivity(client.DisplayName) is { } logged && logged > last) last = logged;
            _clientActivity[client.Handle] = last;

            if (!_settings.IdleMinimizeEnabled || IsKeptActive(client) || Wm.IsMinimized((nuint)client.Handle)) continue;
            if (now - last < limit) continue;
            Wm.Minimize((nuint)client.Handle);
            _clientActivity[client.Handle] = now;   // don't retry every tick if the window manager ignores it
            SetStatus($"{client.DisplayName}: minimized after {limit.TotalMinutes:0} min with no game-log activity.");
            _statusHeld = true;
        }
    }

    private void SaveIdleMinutes()
    {
        if (int.TryParse(G.EntryText(_idleMinutesBox), out var minutes) && minutes is >= 1 and <= 240) _settings.IdleMinimizeMinutes = minutes;
        G.SetEntry(_idleMinutesBox, _settings.IdleMinimizeMinutes.ToString());
        SettingsStore.Save(_settings);
        SetStatus(_settings.IdleMinimizeEnabled
            ? $"Idle clients will be minimized after {_settings.IdleMinimizeMinutes} min with no game-log activity."
            : "Idle auto-minimize turned off.");
        _statusHeld = true;
    }

    private void MinimizeNow()
    {
        if (_lastActiveEve == 0 || !_clients.Any(c => c.Handle == (nint)_lastActiveEve))
        { G.Info(_window, "Click into the EVE client you want to keep first, then use this button."); return; }
        int count = MinimizeOthers((nint)_lastActiveEve);
        var kept = _clients.First(c => c.Handle == (nint)_lastActiveEve).DisplayName;
        SetStatus($"Minimized {count} client(s); kept {kept}.");
        _statusHeld = true;
    }

    private void RebuildNeverMinimizePanel()
    {
        if (_neverMinimizePanel == 0) return;
        G.Clear(_neverMinimizePanel);
        var names = new SortedSet<string>(KnownCharacters(), StringComparer.OrdinalIgnoreCase);
        foreach (var n in _settings.NeverMinimize) names.Add(n);
        if (names.Count == 0) G.Flow(_neverMinimizePanel, Hint("Log in a character to list it here."));
        foreach (var name in names)
        {
            G.Flow(_neverMinimizePanel, G.Check(name, _settings.NeverMinimize.Contains(name, StringComparer.OrdinalIgnoreCase), on =>
            {
                _settings.NeverMinimize.RemoveAll(n => n.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (on) _settings.NeverMinimize.Add(name);
                SettingsStore.Save(_settings);
                SyncKeepActiveBoxes();
            }));
        }
        Gtk.gtk_widget_show_all(_neverMinimizePanel);
    }

    // ---------- EVE log folder ----------

    // The user's own choice (shared settings keep Gamelogs and Chatlogs separately; both point into one logs folder).
    private string? LogFolderSetting()
    {
        var combat = _settings.CombatLogDirectory;
        if (string.IsNullOrWhiteSpace(combat)) return null;
        return Path.GetFileName(combat.TrimEnd('/')).Equals("Gamelogs", StringComparison.OrdinalIgnoreCase) ? Path.GetDirectoryName(combat.TrimEnd('/')) : combat;
    }

    private void SetLogFolder(string folder)
    {
        if (folder.Length == 0) { _settings.CombatLogDirectory = ""; _settings.ChatLogDirectory = ""; }
        else
        {
            // Accept the logs folder itself, or its Gamelogs / Chatlogs subfolder.
            var name = Path.GetFileName(folder.TrimEnd('/'));
            if (name.Equals("Gamelogs", StringComparison.OrdinalIgnoreCase) || name.Equals("Chatlogs", StringComparison.OrdinalIgnoreCase))
                folder = Path.GetDirectoryName(folder.TrimEnd('/'))!;
            _settings.CombatLogDirectory = Path.Combine(folder, "Gamelogs");
            _settings.ChatLogDirectory = Path.Combine(folder, "Chatlogs");
            _linux.AutoDetectLogs = false;
            G.SetChecked(_autoLogsBox, false);
            _linux.Save();
        }
        SettingsStore.Save(_settings);
        ApplyLogFolders();
    }

    private void ApplyLogFolders()
    {
        string? logs = null;
        if (!_linux.AutoDetectLogs && LogFolderSetting() is { } chosen) logs = chosen;
        else if (_linux.AutoDetectLogs) logs = _detectedLogs = LinuxPaths.DetectEveLogs();
        else logs = LogFolderSetting();
        if (logs != null)
        {
            _combat.LogDirectory = _linux.AutoDetectLogs || string.IsNullOrWhiteSpace(_settings.CombatLogDirectory) ? Path.Combine(logs, "Gamelogs") : _settings.CombatLogDirectory;
            _chat.Directory = _linux.AutoDetectLogs || string.IsNullOrWhiteSpace(_settings.ChatLogDirectory) ? Path.Combine(logs, "Chatlogs") : _settings.ChatLogDirectory;
        }
        _nextLogCheck = Environment.TickCount64 + 30_000;
        if (_logFolderBox == 0) return;
        G.SetEntry(_logFolderBox, logs ?? "");
        G.Text(_logFolderStatus, logs == null
            ? "EVE's log folder wasn't found yet. Start EVE once (it creates the folder), click Detect again, or choose it with Browse…"
            : (_linux.AutoDetectLogs ? "Found automatically: " : "Using: ") + logs +
              (Directory.Exists(Path.Combine(logs, "Gamelogs")) ? "" : "  (no Gamelogs folder in it yet)"));
    }

    // While nothing was found, look again every 30 seconds (EVE creates the folder on its first run).
    private void CheckLogFolder()
    {
        if (!_linux.AutoDetectLogs || Environment.TickCount64 < _nextLogCheck) return;
        _nextLogCheck = Environment.TickCount64 + 30_000;
        var found = LinuxPaths.DetectEveLogs();
        if (found != null && found != _detectedLogs) ApplyLogFolders();
    }

    // ---------- stability ----------

    private void UpdateStabilityInfo()
    {
        int caught = CrashLog.Caught;
        G.Text(_stabilityStatus, caught == 0 ? "No errors this session." : $"Caught {caught} error(s) this session and kept running. Last: {CrashLog.LastSummary}");
        if (caught > _shownCaught && _shownCaught >= 0)
        {
            SetStatus("Naga Preview skipped an error and kept running (details in crash.log, Performance tab).");
            _statusHeld = true;
            _shownCaught = caught;
        }
    }

    private void RestartApp()
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) { G.Text(_stabilityStatus, "Couldn't find Naga Preview's program file; close and start it again."); return; }
        SettingsStore.Save(_settings);
        Shutdown();
        try
        {
            var info = new ProcessStartInfo(exe) { UseShellExecute = false };
            // Started with "dotnet NagaPreview.dll": pass the dll again.
            if (Path.GetFileNameWithoutExtension(exe) == "dotnet" && Environment.GetCommandLineArgs().FirstOrDefault() is { } dll) info.ArgumentList.Add(dll);
            Process.Start(info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { CrashLog.Write("restarting", ex); }
    }

    private void OpenCrashFolder()
    {
        try
        {
            Directory.CreateDirectory(CrashLog.Folder);
            Process.Start(new ProcessStartInfo("xdg-open", CrashLog.Folder) { UseShellExecute = false });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            G.Text(_stabilityStatus, $"Couldn't open the folder: {ex.Message}. It is {CrashLog.Folder}");
        }
    }
}

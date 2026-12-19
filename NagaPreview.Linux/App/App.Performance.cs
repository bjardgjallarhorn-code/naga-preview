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
    private nint _fpsSlider, _fpsText, _logFolderStatus, _autoLogsBox, _logFoldersPanel, _logAddEntry, _logFoundRow, _logFoundCombo, _logSummary;
    private int _shownCaught;
    private List<string> _detectedLogs = new();
    private List<WatchedLogFolder> _watchedLogs = new();
    private List<string> _foundChoices = new();
    private string _logSignature = "";
    private bool _logFoldersMigrated;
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

        G.Add(page, G.Heading("EVE log folders", 14));
        G.Add(page, Hint("Combat, tank, idle and module alerts read EVE's game logs; intel reads its chat logs. Under Wine or Proton they are inside the prefix EVE runs in, " +
                         "e.g. ~/.steam/steam/steamapps/compatdata/8500/pfx/drive_c/users/steamuser/Documents/EVE/logs. Add your own folders here if automatic finding misses them, " +
                         "or if your clients run in more than one prefix: all of them are read together. Any level works: the prefix, Documents, EVE/logs, or the Gamelogs and Chatlogs folders on their own."));
        G.Add(page, _autoLogsBox = G.Check("Also find EVE's log folders automatically (Steam / Proton, Lutris, Bottles, Heroic, Wine)", _linux.AutoDetectLogs, on =>
        {
            _linux.AutoDetectLogs = on;
            _linux.Save();
            ApplyLogFolders(redetect: true);
            G.Text(_logFolderStatus, on ? "Automatic finding is on: every EVE log folder found on this computer is read, plus your own."
                                        : "Automatic finding is off: only the folders you added are read.");
        }));
        G.Add(page, G.Margin(_logFoldersPanel = G.VBox(4), 0, 4, 0, 4));
        var add = G.HBox(4);
        G.Add(add, _logAddEntry = G.Entry("", 40), expand: true);
        Gtk.gtk_entry_set_placeholder_text(_logAddEntry, "Type or paste a folder: ~/Games/eve/drive_c/…, file://…, Z:\\home\\…");
        G.On(_logAddEntry, "activate", AddTypedLogFolder);
        G.Add(add, G.Button("Add", AddTypedLogFolder));
        G.Add(add, G.Button("Browse…", BrowseLogFolders, "Hidden folders such as ~/.steam are shown. You can pick several folders at once."));
        G.Add(page, add);
        _logFoundRow = G.HBox(4);
        G.Add(_logFoundRow, G.Label("Found on this computer:", wrap: false));
        G.Add(_logFoundRow, _logFoundCombo = G.Combo(Array.Empty<string>(), -1, _ => { }), expand: true);
        G.Add(_logFoundRow, G.Button("Add this one", AddFoundLogFolder));
        G.Add(_logFoundRow, G.Button("Look again", () => ApplyLogFolders(redetect: true)));
        G.Add(page, G.Margin(_logFoundRow, 0, 4, 0, 0));
        G.Add(page, _logFolderStatus = G.Label("", "status"));
        G.Add(page, _logSummary = G.Label("", "hint"));
        AfterShow += () => ApplyLogFolders();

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

    // ---------- EVE log folders ----------
    // Read = the folders the player added (linux.json LogFolders) plus, while automatic finding is on, every EVE logs
    // folder found in a Wine / Proton prefix. Each resolves to a Gamelogs and/or Chatlogs folder; the game-log monitor
    // reads all the Gamelogs folders and the chat monitor all the Chatlogs folders.

    private sealed record WatchedLogFolder(string Folder, bool Auto, LogFolders.Resolved Resolved);

    private void ApplyLogFolders(bool redetect = false)
    {
        MigrateLogFolders();
        if (redetect || _linux.AutoDetectLogs) _detectedLogs = LinuxPaths.DetectAllEveLogs();
        var watched = new List<WatchedLogFolder>();
        var seenGame = new HashSet<string>(StringComparer.Ordinal);
        var seenChat = new HashSet<string>(StringComparer.Ordinal);
        bool Covers(LogFolders.Resolved r) =>
            (r.GameLogs == null || seenGame.Contains(LogFolders.RealPath(r.GameLogs))) && (r.ChatLogs == null || seenChat.Contains(LogFolders.RealPath(r.ChatLogs)));
        void Take(string folder, bool auto)
        {
            var r = LogFolders.Resolve(folder);
            if (auto && (!r.Usable || Covers(r))) return;   // found folders already covered by the player's own are not listed twice
            watched.Add(new(folder, auto, r));
            if (r.GameLogs != null) seenGame.Add(LogFolders.RealPath(r.GameLogs));
            if (r.ChatLogs != null) seenChat.Add(LogFolders.RealPath(r.ChatLogs));
        }
        foreach (var f in _linux.LogFolders) Take(f, false);
        if (_linux.AutoDetectLogs) foreach (var f in _detectedLogs) Take(f, true);
        _watchedLogs = watched;

        var game = Distinct(watched.Select(w => w.Resolved.GameLogs));
        var chat = Distinct(watched.Select(w => w.Resolved.ChatLogs));
        _combat.LogDirectory = game.FirstOrDefault() ?? "";
        _combat.ExtraDirectories = game.Skip(1).ToList();
        _chat.Directory = chat.FirstOrDefault() ?? "";
        _chat.ExtraDirectories = chat.Skip(1).ToList();

        // The shared settings keep one Gamelogs and one Chatlogs folder; they hold the first of the player's own.
        var mine = watched.Where(w => !w.Auto).ToList();
        var firstGame = mine.Select(w => w.Resolved.GameLogs).FirstOrDefault(g => g != null) ?? "";
        var firstChat = mine.Select(w => w.Resolved.ChatLogs).FirstOrDefault(c => c != null) ?? "";
        if (_settings.CombatLogDirectory != firstGame || _settings.ChatLogDirectory != firstChat)
        {
            _settings.CombatLogDirectory = firstGame;
            _settings.ChatLogDirectory = firstChat;
            SettingsStore.Save(_settings);
        }
        _nextLogCheck = Environment.TickCount64 + 30_000;
        ShowLogFolders(game, chat);
    }

    private static List<string> Distinct(IEnumerable<string?> folders)
    {
        var list = new List<string>();
        var real = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in folders)
            if (f != null && real.Add(LogFolders.RealPath(f))) list.Add(f);
        return list;
    }

    // Before v0.14.2 the Linux build kept one chosen folder in the shared settings (CombatLogDirectory / ChatLogDirectory).
    private void MigrateLogFolders()
    {
        if (_logFoldersMigrated) return;
        _logFoldersMigrated = true;
        if (_linux.LogFolders.Count > 0 || _linux.AutoDetectLogs) return;
        foreach (var old in new[] { _settings.CombatLogDirectory, _settings.ChatLogDirectory })
        {
            if (string.IsNullOrWhiteSpace(old)) continue;
            var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(old));
            var folder = parent != null && LogFolders.Child(parent, "Gamelogs") != null && LogFolders.Child(parent, "Chatlogs") != null ? parent : old;
            if (!_linux.LogFolders.Contains(folder, StringComparer.Ordinal)) _linux.LogFolders.Add(folder);
        }
        if (_linux.LogFolders.Count > 0) _linux.Save();
    }

    private void ShowLogFolders(List<string> game, List<string> chat)
    {
        if (_logFoldersPanel == 0) return;
        var signature = string.Join("|", _watchedLogs.Select(w => (w.Auto ? "a:" : "m:") + w.Folder + ">" + w.Resolved.GameLogs + ">" + w.Resolved.ChatLogs + ">" + w.Resolved.Problem)) + "#" + string.Join("|", _detectedLogs);
        if (signature != _logSignature)
        {
            _logSignature = signature;
            G.Clear(_logFoldersPanel);
            if (_watchedLogs.Count == 0)
                G.Add(_logFoldersPanel, Warn(_linux.AutoDetectLogs
                    ? "No EVE log folder was found yet. Start EVE and log in once (that creates the folder), or add the folder yourself below."
                    : "No log folders are set. Add EVE's log folder below, or tick automatic finding."));
            foreach (var w in _watchedLogs) G.Add(_logFoldersPanel, LogFolderRow(w));
            Gtk.gtk_widget_show_all(_logFoldersPanel);

            // Found folders whose logs aren't read yet (whatever level the player added them at).
            var readGame = _watchedLogs.Where(w => w.Resolved.GameLogs != null).Select(w => LogFolders.RealPath(w.Resolved.GameLogs!)).ToHashSet(StringComparer.Ordinal);
            var readChat = _watchedLogs.Where(w => w.Resolved.ChatLogs != null).Select(w => LogFolders.RealPath(w.Resolved.ChatLogs!)).ToHashSet(StringComparer.Ordinal);
            _foundChoices = _detectedLogs.Where(d =>
            {
                var r = LogFolders.Resolve(d);
                return r.Usable && !((r.GameLogs == null || readGame.Contains(LogFolders.RealPath(r.GameLogs))) && (r.ChatLogs == null || readChat.Contains(LogFolders.RealPath(r.ChatLogs))));
            }).ToList();
            G.SetComboItems(_logFoundCombo, _foundChoices.Select(LogFolders.Shorten), _foundChoices.Count > 0 ? 0 : -1);
            G.Visible(_logFoundRow, _foundChoices.Count > 0);
        }
        else
        {
            // Same folders: only the activity lines change.
            var rows = G.Children(_logFoldersPanel);
            for (int i = 0; i < rows.Count && i < _watchedLogs.Count; i++)
                if (_rowActivity.TryGetValue(rows[i], out var label)) G.Text(label, ActivityText(_watchedLogs[i].Resolved));
        }

        var summary = $"Reading {Count(game.Count, "Gamelogs folder")} and {Count(chat.Count, "Chatlogs folder")}.";
        if (game.Count == 0) summary += " Combat, tank, idle and module alerts need a Gamelogs folder.";
        if (chat.Count == 0) summary += " Intel needs a Chatlogs folder.";
        G.Text(_logSummary, summary);
    }

    private static string Count(int n, string what) => n == 1 ? "1 " + what : $"{n} {what}s";

    private readonly Dictionary<nint, nint> _rowActivity = new();

    private nint LogFolderRow(WatchedLogFolder w)
    {
        var row = G.HBox(8);
        var text = G.VBox(1);
        G.Add(text, G.Label(LogFolders.Shorten(w.Folder) + (w.Auto ? "   (found automatically)" : ""), "heading"));
        var activity = w.Resolved.Problem != null ? Warn(w.Resolved.Problem) : Hint(ActivityText(w.Resolved));
        G.Add(text, activity);
        if (w.Resolved.Problem == null && w.Resolved.Note != null) G.Add(text, Hint(w.Resolved.Note));
        G.Add(row, text, expand: true);
        var open = w.Resolved.GameLogs is { } g && Directory.Exists(g) ? Path.GetDirectoryName(g)! : w.Folder;
        G.Add(row, G.Button("Open", () => OpenFolder(open), "Open this folder in the file manager.", small: true));
        if (w.Auto)
            G.Add(row, G.Button("Keep", () => { AddLogFolders(new[] { w.Folder }); }, "Add it to your own folders, so it stays read with automatic finding off.", small: true));
        else
            G.Add(row, G.Button("Remove", () =>
            {
                _linux.LogFolders.Remove(w.Folder);
                _linux.Save();
                ApplyLogFolders();
                G.Text(_logFolderStatus, "Removed " + LogFolders.Shorten(w.Folder) + ".");
            }, small: true));
        var card = G.Card(row);
        if (w.Resolved.Problem == null) _rowActivity[card] = activity;
        return card;
    }

    private static string ActivityText(LogFolders.Resolved r)
    {
        string Part(string what, string? folder)
        {
            if (folder == null) return $"{what}: not in this folder";
            var a = LogFolders.Describe(folder);
            return a.Problem != null ? $"{what}: {a.Problem}" : $"{what}: {a.Logs} logs, newest {LogFolders.Age(a.NewestUtc)}";
        }
        return Part("Game logs", r.GameLogs) + "   •   " + Part("Chat logs", r.ChatLogs);
    }

    private void AddTypedLogFolder()
    {
        var text = G.EntryText(_logAddEntry);
        if (text.Trim().Length == 0) { G.Text(_logFolderStatus, "Type or paste a folder first, or use Browse…"); return; }
        var path = LogFolders.Normalize(text, out var problem);
        if (path == null) { G.Text(_logFolderStatus, problem ?? "That isn't a folder."); return; }
        if (AddLogFolders(new[] { path })) G.SetEntry(_logAddEntry, "");
    }

    private void BrowseLogFolders()
    {
        var shortcuts = LinuxPaths.ExistingPrefixes();   // the sidebar shows each prefix by its folder name (pfx, a Lutris game name, ...)
        var start = _watchedLogs.Select(w => w.Folder).FirstOrDefault(Directory.Exists) ?? LinuxPaths.ExistingPrefixes().FirstOrDefault()
                    ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var picked = G.PickFolders(_window, "Choose EVE log folders (the prefix, EVE/logs, Gamelogs or Chatlogs)", start, shortcuts);
        if (picked.Count > 0) AddLogFolders(picked);
    }

    private void AddFoundLogFolder()
    {
        int i = G.ComboIndex(_logFoundCombo);
        if (i >= 0 && i < _foundChoices.Count) AddLogFolders(new[] { _foundChoices[i] });
    }

    // Adds folders to the player's own list. A folder with no EVE logs in it, or whose logs are already read, is not added.
    private bool AddLogFolders(IEnumerable<string> folders)
    {
        var added = new List<string>();
        var messages = new List<string>();
        foreach (var raw in folders)
        {
            var folder = LogFolders.Normalize(raw, out var problem) ?? raw;
            var r = LogFolders.Resolve(folder);
            if (!r.Usable) { messages.Add($"{LogFolders.Shorten(folder)}: {r.Problem}"); continue; }
            var mine = _watchedLogs.Where(w => !w.Auto).Select(w => w.Resolved).ToList();
            bool Same(string? a, string? b) => a != null && b != null && LogFolders.RealPath(a) == LogFolders.RealPath(b);
            if (mine.Any(m => (r.GameLogs == null || Same(m.GameLogs, r.GameLogs)) && (r.ChatLogs == null || Same(m.ChatLogs, r.ChatLogs))))
            { messages.Add($"{LogFolders.Shorten(folder)} is already in your folders."); continue; }
            _linux.LogFolders.Add(folder);
            added.Add(folder);
        }
        if (added.Count > 0) { _linux.Save(); ApplyLogFolders(); }
        var status = added.Count switch { 0 => "", 1 => "Added " + LogFolders.Shorten(added[0]) + ".", _ => $"Added {added.Count} folders." };
        G.Text(_logFolderStatus, string.Join(" ", new[] { status }.Concat(messages).Where(m => m.Length > 0)));
        return added.Count > 0;
    }

    private void OpenFolder(string folder)
    {
        try { Process.Start(new ProcessStartInfo("xdg-open", folder) { UseShellExecute = false }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException)
        { G.Text(_logFolderStatus, $"Couldn't open the file manager ({ex.Message}). The folder is {folder}"); }
    }

    // Every 30 seconds: look for newly created prefixes or log folders (EVE makes them on its first run) and refresh
    // the activity lines.
    private void CheckLogFolder()
    {
        if (Environment.TickCount64 < _nextLogCheck) return;
        ApplyLogFolders();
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

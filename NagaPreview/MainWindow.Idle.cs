using System.Windows;
using NagaPreview.Models;
using NagaPreview.Services;
using NagaPreview.Windows;
namespace NagaPreview;

// v0.8.1: per-preview Active checkbox and idle auto-minimize.
public partial class MainWindow
{
    private readonly Dictionary<nint, DateTime> _clientActivity = new(); // last activity per client window

    private bool ReadsGameLogs => _settings.CombatAlertsEnabled || _settings.LogTankEstimationEnabled || _settings.IdleMinimizeEnabled || ModuleIconsWanted;

    private bool IsKeptActive(EveClient client) =>
        _settings.NeverMinimize.Contains(client.DisplayName, StringComparer.OrdinalIgnoreCase);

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
            ClientActivator.Activate(client.Handle);
            Status.Text = $"{client.DisplayName}: active (won't be auto-minimized).";
        }
        else
        {
            Native.ShowWindowAsync(client.Handle, Native.SwMinimize);
            Status.Text = $"{client.DisplayName}: inactive, minimized.";
        }
    }

    private void SyncKeepActiveBoxes()
    {
        foreach (var preview in _previews.Values) preview.SetKeepActive(IsKeptActive(preview.Client));
    }

    // Called on every client refresh (about every 1.5 s).
    private void CheckIdleClients()
    {
        var now = DateTime.UtcNow;
        var foreground = Native.GetForegroundWindow();
        var limit = TimeSpan.FromMinutes(Math.Clamp(_settings.IdleMinimizeMinutes, 1, 240));
        foreach (var handle in _clientActivity.Keys.Where(h => _clients.All(c => c.Handle != h)).ToArray()) _clientActivity.Remove(handle);
        foreach (var client in _clients)
        {
            // Activity = being the window you're in, or a new line in the character's game log.
            if (!_clientActivity.TryGetValue(client.Handle, out var last)) last = now; // first seen counts as active
            if (client.Handle == foreground) last = now;
            if (client.IsLoggedIn && _combat.GetLastActivity(client.DisplayName) is { } logged && logged > last) last = logged;
            _clientActivity[client.Handle] = last;

            if (!_settings.IdleMinimizeEnabled || IsKeptActive(client) || Native.IsIconic(client.Handle)) continue;
            if (now - last < limit) continue;
            Native.ShowWindowAsync(client.Handle, Native.SwShowMinNoActive);
            _clientActivity[client.Handle] = now; // don't retry every tick if Windows ignores it
            Status.Text = $"{client.DisplayName}: minimized after {limit.TotalMinutes:0} min with no game-log activity.";
        }
    }

    private void IdleMinimize_Click(object sender, RoutedEventArgs e)
    {
        _settings.IdleMinimizeEnabled = IdleMinimizeBox.IsChecked == true;
        SaveIdleMinutes();
    }

    private void IdleMinutes_LostFocus(object sender, RoutedEventArgs e) => SaveIdleMinutes();

    private void SaveIdleMinutes()
    {
        if (int.TryParse(IdleMinutesBox.Text, out var minutes) && minutes is >= 1 and <= 240) _settings.IdleMinimizeMinutes = minutes;
        IdleMinutesBox.Text = _settings.IdleMinimizeMinutes.ToString();
        SettingsStore.Save(_settings);
        Status.Text = _settings.IdleMinimizeEnabled
            ? $"Idle clients will be minimized after {_settings.IdleMinimizeMinutes} min with no game-log activity."
            : "Idle auto-minimize turned off.";
    }
}

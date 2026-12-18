using System.Diagnostics;
using System.IO;
using System.Windows;
using NagaPreview.Services;
namespace NagaPreview;

// v0.14.1 Stability (Performance tab): each step of the alert loop is guarded, so an error reading one log
// line or drawing one preview's warnings is logged to crash.log and skipped instead of closing the app.
public partial class MainWindow
{
    private int _shownCaught;

    private void InitStability()
    {
        CrashLog.AutoRestart = _settings.RestartAfterError;
        RestartAfterErrorBox.IsChecked = _settings.RestartAfterError;
        SoftwareRenderingBox.IsChecked = _settings.SoftwareRendering;
        _combat.OnLineError = ex => CrashLog.Write("reading a game log line", ex);
        _chat.OnLineError = ex => CrashLog.Write("reading a chat log line", ex);
        if (Environment.GetCommandLineArgs().Contains("--restarted-after-error"))
            Status.Text = "Naga Preview restarted itself after an error it couldn't recover from (details in crash.log, Performance tab).";
        UpdateStabilityInfo();
    }

    // Runs one step of the alert loop; an error is logged and skipped.
    private void Guard(string where, Action step)
    {
        try { step(); }
        catch (Exception ex) when (!CrashLog.IsFatal(ex)) { CrashLog.Write(where, ex); }
    }

    private void UpdateStabilityInfo()
    {
        int caught = CrashLog.Caught;
        var drawing = System.Windows.Media.RenderOptions.ProcessRenderMode == System.Windows.Interop.RenderMode.SoftwareOnly
            ? "Drawing on the CPU." : "Drawing on the graphics card.";
        StabilityStatus.Text = drawing + " " + (caught == 0
            ? "No errors this session."
            : $"Caught {caught} error(s) this session and kept running. Last: {CrashLog.LastSummary}");
        if (caught > _shownCaught && _shownCaught >= 0)
        {
            Status.Text = $"Naga Preview skipped an error and kept running (details in crash.log, Performance tab).";
            _shownCaught = caught;
        }
    }

    private void RestartAfterError_Click(object sender, RoutedEventArgs e)
    {
        _settings.RestartAfterError = RestartAfterErrorBox.IsChecked == true;
        CrashLog.AutoRestart = _settings.RestartAfterError;
        SettingsStore.Save(_settings);
    }

    private void SoftwareRendering_Click(object sender, RoutedEventArgs e)
    {
        _settings.SoftwareRendering = SoftwareRenderingBox.IsChecked == true;
        SettingsStore.Save(_settings);
        StabilityStatus.Text = "Saved. It takes effect after a restart (Restart Naga Preview now).";
    }

    // Starts a fresh copy once this one has closed and saved everything.
    private void RestartApp_Click(object sender, RoutedEventArgs e)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) { StabilityStatus.Text = "Couldn't find Naga Preview's program file; close and start it again."; return; }
        SettingsStore.Save(_settings);
        Application.Current.Exit += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false }); }
            catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException) { CrashLog.Write("restarting", ex); }
        };
        Application.Current.Shutdown();
    }

    private void OpenCrashFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Directory.CreateDirectory(CrashLog.Folder);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{CrashLog.Folder}\"") { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            StabilityStatus.Text = $"Couldn't open the folder: {ex.Message}. It is {CrashLog.Folder}";
        }
    }
}

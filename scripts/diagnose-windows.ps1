# Read-only: lists Naga Preview and EVE windows with their screen rectangles, plus the monitors.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Transcript -Path (Join-Path $root 'diagnose-windows.log') -Force | Out-Null
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class W {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  public delegate bool MonProc(IntPtr m, IntPtr dc, ref RECT r, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h, int i);
  [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
  public static List<string> Monitors() { var r = new List<string>(); EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (IntPtr m, IntPtr dc, ref RECT x, IntPtr l) => { r.Add(string.Format("  monitor {0},{1} -> {2},{3}", x.L, x.T, x.R, x.B)); return true; }, IntPtr.Zero); return r; }
  public static List<string> Windows(HashSet<uint> pids) {
    var r = new List<string>();
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid);
      if (pids.Contains(pid)) { var t = new StringBuilder(256); GetWindowText(h, t, 256); RECT x; GetWindowRect(h, out x);
        if (IsWindowVisible(h) || t.Length > 0)
          r.Add(string.Format("  pid={0} visible={1} minimized={2} rect={3},{4} -> {5},{6} dpi={7} exstyle=0x{8:X} title='{9}'", pid, IsWindowVisible(h), IsIconic(h), x.L, x.T, x.R, x.B, GetDpiForWindow(h), GetWindowLong(h, -20), t)); }
      return true; }, IntPtr.Zero);
    return r;
  }
}
"@
Write-Host "== Monitors (physical pixels) =="
[W]::Monitors() | ForEach-Object { Write-Host $_ }
$set = New-Object 'System.Collections.Generic.HashSet[uint32]'
Get-Process -Name NagaPreview, exefile -ErrorAction SilentlyContinue | ForEach-Object { [void]$set.Add([uint32]$_.Id); Write-Host ("process {0} pid={1} path={2}" -f $_.ProcessName, $_.Id, $_.Path) }
Write-Host "`n== Naga Preview and EVE windows =="
[W]::Windows($set) | ForEach-Object { Write-Host $_ }
$settings = Join-Path $env:LOCALAPPDATA 'NagaPreview\settings.json'
if (Test-Path $settings) {
  $j = Get-Content $settings -Raw | ConvertFrom-Json
  Write-Host "`n== Saved preview positions (WPF units) =="
  $j.Positions.PSObject.Properties | ForEach-Object { Write-Host ("  {0}: Left={1} Top={2}" -f $_.Name, $_.Value.Left, $_.Value.Top) }
  Write-Host ("Preview size: {0} x {1}" -f $j.PreviewWidth, $j.PreviewHeight)
}
Stop-Transcript | Out-Null

# Read-only diagnostics: what Naga Preview should see when it looks for EVE client windows.
$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Start-Transcript -Path (Join-Path $root 'diagnose.log') -Force | Out-Null
Add-Type @"
using System; using System.Text; using System.Runtime.InteropServices; using System.Collections.Generic;
public static class Diag {
  public delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
  [DllImport("kernel32.dll", SetLastError=true)] public static extern IntPtr OpenProcess(uint a, bool i, uint pid);
  [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
  [DllImport("kernel32.dll", CharSet=CharSet.Unicode, SetLastError=true)] public static extern bool QueryFullProcessImageNameW(IntPtr h, uint f, StringBuilder s, ref int n);
  public static List<string> Windows(HashSet<uint> pids) {
    var r = new List<string>();
    EnumWindows((h, l) => { uint pid; GetWindowThreadProcessId(h, out pid);
      if (pids.Contains(pid)) { var t = new StringBuilder(512); var c = new StringBuilder(256);
        GetWindowText(h, t, 512); GetClassName(h, c, 256);
        r.Add(string.Format("  hwnd=0x{0:X} pid={1} visible={2} class='{3}' title='{4}'", h.ToInt64(), pid, IsWindowVisible(h), c, t)); }
      return true; }, IntPtr.Zero);
    return r;
  }
  public static string ImageName(uint pid) {
    IntPtr h = OpenProcess(0x1000, false, pid);
    if (h == IntPtr.Zero) return "OpenProcess FAILED, error " + Marshal.GetLastWin32Error();
    try { var s = new StringBuilder(1024); int n = 1024; return QueryFullProcessImageNameW(h, 0, s, ref n) ? s.ToString() : "Query FAILED, error " + Marshal.GetLastWin32Error(); }
    finally { CloseHandle(h); }
  }
}
"@
$me = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
Write-Host "This script elevated (admin): $($me.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator))"
Write-Host "`n== EVE-looking processes =="
$procs = Get-Process | Where-Object { $_.ProcessName -match 'exefile|^eve' }
foreach ($p in $procs) {
  Write-Host ("{0} pid={1} session={2} mainTitle='{3}' mainHwnd=0x{4:X}" -f $p.ProcessName, $p.Id, $p.SessionId, $p.MainWindowTitle, $p.MainWindowHandle.ToInt64())
  Write-Host ("  image via QueryFullProcessImageName: {0}" -f [Diag]::ImageName([uint32]$p.Id))
}
Write-Host "`n== Top-level windows owned by those processes =="
$set = New-Object 'System.Collections.Generic.HashSet[uint32]'
foreach ($p in $procs) { [void]$set.Add([uint32]$p.Id) }
[Diag]::Windows($set) | ForEach-Object { Write-Host $_ }
Write-Host "`n== Naga Preview processes =="
Get-Process -Name NagaPreview -ErrorAction SilentlyContinue | ForEach-Object { Write-Host ("pid={0} path={1}" -f $_.Id, $_.Path) }
$settings = Join-Path $env:LOCALAPPDATA 'NagaPreview\settings.json'
Write-Host "`nsettings.json exists: $(Test-Path $settings)"
Stop-Transcript | Out-Null

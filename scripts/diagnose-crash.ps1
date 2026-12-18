# Collects Naga Preview crash details into crash-report.log next to this script. Reads only; changes nothing.
#  - Windows' own records of NagaPreview.exe crashing or hanging (Event Viewer > Windows Logs > Application), last 14 days
#  - graphics driver resets in the same period (System log, event 4101), which point to a GPU problem
#  - the last 200 lines of Naga Preview's own crash.log (written from v0.14.1 on)
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$out = Join-Path $root 'crash-report.log'
$since = (Get-Date).AddDays(-14)
$lines = New-Object System.Collections.Generic.List[string]
$lines.Add("Naga Preview crash report, $(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')")
$lines.Add("Windows: $([Environment]::OSVersion.VersionString)")
try {
    $gpus = Get-CimInstance Win32_VideoController | ForEach-Object { "$($_.Name) (driver $($_.DriverVersion))" }
    $lines.Add('GPU: ' + ($gpus -join '; '))
} catch { }

$events = @()
try {
    $events = @(Get-WinEvent -FilterHashtable @{ LogName = 'Application'; StartTime = $since } -ErrorAction Stop |
        Where-Object { ($_.ProviderName -in @('.NET Runtime', 'Application Error', 'Windows Error Reporting', 'Application Hang')) -and ($_.Message -match 'NagaPreview') })
} catch { $lines.Add("Could not read the Application event log: $_") }
$lines.Add("Windows crash/hang records for NagaPreview.exe since $($since.ToString('yyyy-MM-dd')): $($events.Count)")
foreach ($e in ($events | Sort-Object TimeCreated -Descending | Select-Object -First 15)) {
    $lines.Add('')
    $lines.Add("==== $($e.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'))  $($e.ProviderName) (event $($e.Id))")
    $lines.Add($e.Message)
}

try {
    $tdr = @(Get-WinEvent -FilterHashtable @{ LogName = 'System'; StartTime = $since; Id = 4101 } -ErrorAction Stop)
} catch { $tdr = @() }
$lines.Add('')
$lines.Add("Graphics driver resets (System log, event 4101) since $($since.ToString('yyyy-MM-dd')): $($tdr.Count)")
foreach ($t in ($tdr | Select-Object -First 10)) { $lines.Add("  $($t.TimeCreated.ToString('yyyy-MM-dd HH:mm:ss'))  $($t.ProviderName)") }

$crashLog = Join-Path $env:LOCALAPPDATA 'NagaPreview\crash.log'
$lines.Add('')
if (Test-Path $crashLog) {
    $lines.Add('==== Naga Preview crash.log (last 200 lines)')
    Get-Content $crashLog -Tail 200 | ForEach-Object { $lines.Add($_) }
} else { $lines.Add('No Naga Preview crash.log yet (it is written from v0.14.1 on).') }

$lines | Set-Content -Path $out -Encoding UTF8
Write-Host "Saved $out"

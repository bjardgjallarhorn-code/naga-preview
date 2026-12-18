# Installs Naga Preview for the current user (no admin rights needed).
$ErrorActionPreference = 'Stop'
$src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$dest = Join-Path $env:LOCALAPPDATA 'Programs\NagaPreview'
$exe  = Join-Path $dest 'NagaPreview.exe'

if (Get-Process -Name NagaPreview -ErrorAction SilentlyContinue) {
    Write-Host 'Naga Preview is running. Close it, then run Install again.'; exit 1
}
New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $src 'NagaPreview.exe'), (Join-Path $src 'README.md'), (Join-Path $src 'Uninstall.ps1'), (Join-Path $src 'Uninstall.cmd') $dest -Force

$shell = New-Object -ComObject WScript.Shell
foreach ($folder in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {
    $link = $shell.CreateShortcut((Join-Path $folder 'Naga Preview.lnk'))
    $link.TargetPath = $exe; $link.WorkingDirectory = $dest; $link.Description = 'EVE Online client previews'
    $link.IconLocation = "$exe,0"   # the Naga Preview logo (v0.14.1)
    $link.Save()
}

# Entry in Settings > Apps so it can be uninstalled normally.
$key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NagaPreview'
New-Item -Force $key | Out-Null
$values = @{
    DisplayName = 'Naga Preview'; DisplayVersion = '0.14.1'; Publisher = 'Naga Preview'
    InstallLocation = $dest; DisplayIcon = $exe
    UninstallString = "powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$dest\Uninstall.ps1`""
}
foreach ($k in $values.Keys) { Set-ItemProperty -Path $key -Name $k -Value $values[$k] }
Set-ItemProperty -Path $key -Name NoModify -Value 1 -Type DWord
Set-ItemProperty -Path $key -Name NoRepair -Value 1 -Type DWord

Write-Host "Installed to $dest"
Write-Host 'Shortcuts added to the Start menu and desktop.'
Start-Process $exe

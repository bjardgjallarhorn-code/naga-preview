# Removes Naga Preview. Your settings in %LOCALAPPDATA%\NagaPreview are kept.
$dest = Join-Path $env:LOCALAPPDATA 'Programs\NagaPreview'
Get-Process -Name NagaPreview -ErrorAction SilentlyContinue | Stop-Process -Force
foreach ($folder in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {
    Remove-Item (Join-Path $folder 'Naga Preview.lnk') -ErrorAction SilentlyContinue
}
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\NagaPreview' -Recurse -ErrorAction SilentlyContinue
Remove-Item $dest -Recurse -Force -ErrorAction SilentlyContinue
Write-Host 'Naga Preview uninstalled. Settings kept in %LOCALAPPDATA%\NagaPreview (delete that folder to remove them).'

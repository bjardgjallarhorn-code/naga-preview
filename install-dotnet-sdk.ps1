# Installs the .NET 10 SDK for the current user only (no admin), using Microsoft's official
# dotnet-install script, then runs build-release.ps1.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$dir  = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet'
$log  = Join-Path $root 'install-sdk.log'
Start-Transcript -Path $log -Force | Out-Null
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
    $script = Join-Path $env:TEMP 'dotnet-install.ps1'
    Write-Host 'Downloading dotnet-install.ps1 from https://dot.net/v1/dotnet-install.ps1 ...'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script
    Write-Host "Installing .NET 10 SDK to $dir (this downloads about 250 MB) ..."
    & $script -Channel 10.0 -InstallDir $dir -NoPath
    & (Join-Path $dir 'dotnet.exe') --list-sdks
    Write-Host 'SDK INSTALL OK'
}
catch { Write-Host "SDK INSTALL FAILED: $_"; Stop-Transcript | Out-Null; exit 1 }
Stop-Transcript | Out-Null
& (Join-Path $root 'build-release.ps1')
exit $LASTEXITCODE

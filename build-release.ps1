# Builds Naga Preview as a self-contained Windows app and packages it as an installable zip.
# Output: dist\NagaPreview-v0.7-win-x64.zip   Log: build.log
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$version = '0.14.1'
Start-Transcript -Path (Join-Path $root 'build.log') -Force | Out-Null
$code = 0
try {
    # Prefer a per-user SDK from install-dotnet-sdk.cmd, else whatever is on PATH.
    $dotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
    if (-not (Test-Path $dotnet)) { $dotnet = 'dotnet' }
    $sdks = (& $dotnet --list-sdks 2>$null) -join '; '
    Write-Host "Installed .NET SDKs: $sdks"
    if ($sdks -notmatch '(^|; )10\.') { throw ".NET 10 SDK not found. Install it from https://dotnet.microsoft.com/download/dotnet/10.0 (SDK, Windows x64)." }

    $project = Join-Path $root 'NagaPreview\NagaPreview.csproj'
    $dist    = Join-Path $root 'dist'
    $publish = Join-Path $dist 'publish'
    $package = Join-Path $dist "NagaPreview-v$version"
    $zip     = Join-Path $dist "NagaPreview-v$version-win-x64.zip"
    foreach ($p in @($publish, $package)) { if (Test-Path $p) { Remove-Item -Recurse -Force $p } }
    if (Test-Path $zip) { Remove-Item -Force $zip }

    & $dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:Version=$version -o $publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    New-Item -ItemType Directory -Force $package | Out-Null
    Copy-Item (Join-Path $publish 'NagaPreview.exe') $package
    Copy-Item (Join-Path $root 'NagaPreview\README.md') $package
    Copy-Item (Join-Path $root 'installer\*') $package
    Compress-Archive -Path (Join-Path $package '*') -DestinationPath $zip -Force
    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Host "BUILD OK: $zip ($size MB)"
}
catch { Write-Host "BUILD FAILED: $_"; $code = 1 }
finally { Stop-Transcript | Out-Null }
exit $code

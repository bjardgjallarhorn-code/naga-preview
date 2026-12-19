# Builds Naga Preview as a self-contained Windows app and packages it as an installable zip.
# Output: dist\NagaPreview-v<version>-win-x64.zip and dist\SHA256SUMS-v<version>.txt     Log: build.log
#
# Needs the .NET 10 SDK, installed from Microsoft yourself:
#     winget install Microsoft.DotNet.SDK.10        (winget checks the installer's hash)
#     or https://dotnet.microsoft.com/download/dotnet/10.0   (SDK, Windows x64)
# This script never downloads or runs an installer. Official releases are built by GitHub Actions
# (.github/workflows/release.yml), which also signs them when a certificate is configured and records a build
# provenance attestation; a zip made here is a local build and carries neither.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$version = '0.14.2'
Start-Transcript -Path (Join-Path $root 'build.log') -Force | Out-Null
$code = 0
try {
    # First dotnet that has a .NET 10 SDK: the one on PATH, the machine-wide install, then a per-user SDK installed earlier.
    $candidates = @()
    $onPath = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($onPath) { $candidates += $onPath.Source }
    $candidates += (Join-Path $env:ProgramFiles 'dotnet\dotnet.exe')
    $candidates += (Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe')
    $dotnet = $null
    foreach ($c in ($candidates | Select-Object -Unique)) {
        if (-not (Test-Path $c)) { continue }
        $sdks = (& $c --list-sdks 2>$null) -join '; '
        Write-Host "$c : $sdks"
        if ($sdks -match '(^|; )10\.') { $dotnet = $c; break }
    }
    if (-not $dotnet) { throw ".NET 10 SDK not found. Install it with: winget install Microsoft.DotNet.SDK.10 (or from https://dotnet.microsoft.com/download/dotnet/10.0, SDK, Windows x64)." }
    Write-Host "Using $dotnet"

    $project = Join-Path $root 'NagaPreview\NagaPreview.csproj'
    $dist    = Join-Path $root 'dist'
    $publish = Join-Path $dist 'publish'
    $package = Join-Path $dist "NagaPreview-v$version"
    $zip     = Join-Path $dist "NagaPreview-v$version-win-x64.zip"
    $sums    = Join-Path $dist "SHA256SUMS-v$version.txt"
    foreach ($p in @($publish, $package)) { if (Test-Path $p) { Remove-Item -Recurse -Force $p } }
    foreach ($f in @($zip, $sums)) { if (Test-Path $f) { Remove-Item -Force $f } }

    & $dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:Version=$version -o $publish
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

    New-Item -ItemType Directory -Force $package | Out-Null
    Copy-Item (Join-Path $publish 'NagaPreview.exe') $package
    Copy-Item (Join-Path $root 'NagaPreview\README.md') $package
    Copy-Item (Join-Path $root 'installer\*') $package
    Compress-Archive -Path (Join-Path $package '*') -DestinationPath $zip -Force

    # SHA-256 of the zip and the exe inside it, in the format `sha256sum -c` reads.
    $lines = foreach ($f in @($zip, (Join-Path $package 'NagaPreview.exe'))) {
        "$((Get-FileHash -Algorithm SHA256 -Path $f).Hash.ToLower())  $(Split-Path $f -Leaf)"
    }
    Set-Content -Path $sums -Value $lines -Encoding ASCII

    $size = [math]::Round((Get-Item $zip).Length / 1MB, 1)
    Write-Host "BUILD OK: $zip ($size MB)"
    Write-Host "SHA-256 written to $sums"
    $lines | ForEach-Object { Write-Host "  $_" }
}
catch { Write-Host "BUILD FAILED: $_"; $code = 1 }
finally { Stop-Transcript | Out-Null }
exit $code

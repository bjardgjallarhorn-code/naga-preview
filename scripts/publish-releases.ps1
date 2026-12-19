<#
  Publishes every NagaPreview-vX.Y.Z-win-x64.zip in a dist folder as a GitHub Release.

  One-time setup (PowerShell):
    winget install GitHub.cli
    gh auth login          # choose GitHub.com > HTTPS > sign in with the browser

  Run from the repository root:
    .\scripts\publish-releases.ps1                       # uses .\dist, repo detected from git remote
    .\scripts\publish-releases.ps1 -Dist "D:\builds\dist" -Repo owner/naga-preview
    .\scripts\publish-releases.ps1 -WhatIf               # list what would be created

  Releases that already exist are skipped, so it is safe to run again.
  Release notes come from the matching section of CHANGELOG.md.

  These are zips built on the maintainer's PC, not by GitHub Actions: they get no provenance attestation. Each one is
  published with its SHA-256 (in the notes and as an attached checksum file) and a note saying so. From v0.14.2 on,
  publish by pushing a tag instead (see .github/workflows/release.yml); do not use this script for new versions.
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$Dist = (Join-Path (Get-Location) 'dist'),
    [string]$Repo = '',
    [string]$Changelog = (Join-Path (Get-Location) 'CHANGELOG.md')
)
$ErrorActionPreference = 'Stop'

if (-not (Get-Command gh -ErrorAction SilentlyContinue)) { throw 'GitHub CLI (gh) not found. Install it with: winget install GitHub.cli' }
if (-not (Test-Path $Dist)) { throw "Dist folder not found: $Dist" }
if ($Repo) { $repoArgs = @('--repo', $Repo) } else { $repoArgs = @() }

$text = if (Test-Path $Changelog) { Get-Content $Changelog -Raw } else { '' }
$zips = Get-ChildItem $Dist -Filter 'NagaPreview-v*-win-x64.zip' |
    ForEach-Object {
        $v = [regex]::Match($_.Name, 'NagaPreview-v(\d+\.\d+\.\d+)-win-x64\.zip').Groups[1].Value
        [pscustomobject]@{ File = $_; Version = [version]$v; Tag = "v$v" }
    } | Sort-Object Version

$latest = ($zips | Select-Object -Last 1).Version
$existing = @(& gh release list @repoArgs --limit 200 --json tagName --jq '.[].tagName')

foreach ($z in $zips) {
    if ($existing -contains $z.Tag) { Write-Host "skip   $($z.Tag) (already published)"; continue }

    $m = [regex]::Match($text, "(?ms)^## \[$([regex]::Escape($z.Version.ToString()))\][^\r\n]*\r?\n(.*?)(?=^## |\z)")
    $notes = if ($m.Success) { $m.Groups[1].Value.Trim() } else { "Naga Preview $($z.Version)" }
    if ($z.Version -lt [version]'0.14.1') {
        $notes += "`n`n_Archived build. The source for this exact version is not in the repository history, which starts at v0.14.1._"
    }
    $notes += "`n`n**Install:** extract the zip and double-click ``Install.cmd`` (or run ``NagaPreview.exe`` directly). Windows 10/11 x64; no .NET install needed."
    $hash = (Get-FileHash $z.File.FullName -Algorithm SHA256).Hash.ToLower()
    $notes += "`n`n**Build provenance:** built on the maintainer's PC, not by GitHub Actions, so there is no provenance attestation and the file is not code-signed. SHA-256 of the zip: ``$hash``. Prefer v0.14.2 or later, which are built and attested by GitHub Actions."
    $sumsFile = Join-Path ([IO.Path]::GetTempPath()) "SHA256SUMS-$($z.Tag).txt"
    Set-Content -Path $sumsFile -Value "$hash  $($z.File.Name)" -Encoding ASCII

    $notesFile = New-TemporaryFile
    Set-Content -Path $notesFile -Value $notes -Encoding UTF8
    $flags = if ($z.Version -eq $latest) { @('--latest') } else { @('--latest=false') }

    if ($PSCmdlet.ShouldProcess($z.Tag, "create release with $($z.File.Name)")) {
        Write-Host "create $($z.Tag)  ($([math]::Round($z.File.Length/1MB,1)) MB)"
        & gh release create $z.Tag $z.File.FullName $sumsFile @repoArgs --title "Naga Preview $($z.Version)" --notes-file $notesFile @flags
        if ($LASTEXITCODE -ne 0) { throw "gh release create failed for $($z.Tag)" }
    }
    Remove-Item $notesFile, $sumsFile -Force
}
Write-Host 'Done.'

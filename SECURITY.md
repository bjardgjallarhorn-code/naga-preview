# Security Policy

## Supported versions
Only the latest release receives fixes.

## Reporting a vulnerability
Please do not open a public issue for security problems. Use GitHub's private vulnerability reporting (the **Report a vulnerability** button under the repository's **Security** tab).

Include what you found, how to reproduce it, and the Naga Preview version. You can expect an acknowledgement within a few days.

## Verifying a download
- **Provenance.** From v0.14.2, release zips are built by the `Release` workflow on a GitHub-hosted runner from a tag on `main`, and carry a Sigstore build provenance attestation:
  `gh attestation verify NagaPreview-vX.Y.Z-win-x64.zip --repo bjardgjallarhorn-code/naga-preview`
- **Checksum.** Each release has `SHA256SUMS.txt` (zip and exe). `Get-FileHash` should give the same value.
- **Code signing.** `NagaPreview.exe` is **not yet Authenticode-signed**, so SmartScreen may warn on first run. The release workflow signs it automatically once the repository secrets `WINDOWS_SIGNING_CERT_PFX_BASE64` and `WINDOWS_SIGNING_CERT_PASSWORD` hold a publicly trusted code-signing certificate (for example one from a commercial CA, Azure Artifact Signing, or the SignPath Foundation's free programme for open-source projects). Until then, rely on the two checks above.
- **Older builds.** v0.14.1 and earlier were built on the maintainer's PC and uploaded by hand. They have a checksum in their release notes but no provenance attestation.
- **Building yourself.** `build-release.ps1` builds from source with a .NET 10 SDK you installed from Microsoft. It never downloads or runs an installer.

## What the app does with outside data
- **Log files** (EVE game and chat logs): read-only. A line longer than 8,192 characters is skipped, not buffered.
- **Network:** only the optional killboard feed (off by default). Only `https://r2z2.zkillboard.com/ephemeral/` is requested, at most 1 request per second, no redirects, TLS 1.2+, no cookies. A response is read in pieces and refused past 2 MB after decompression (4 KB for `sequence.json`); a request that takes longer than 20 seconds is cancelled. Kills are kept in memory for 15 minutes and never written to disk.
- **Custom alert sounds:** a WAV is parsed by Naga Preview and rewritten as a plain 16-bit WAV before Windows sees it. Other formats (MP3, WMA, M4A/AAC, FLAC, OGG/Opus) are off unless you tick *Also allow other formats*; Windows' own decoders then open them directly.
- **Build and CI:** GitHub Actions are pinned to commit SHAs (Dependabot proposes updates), workflows run with read-only permissions except where a job needs more, and nothing in the repository downloads and runs a remote script.

## Scope notes
- Naga Preview runs entirely on your PC. It reads EVE log files and window thumbnails. It stores settings in `%LOCALAPPDATA%\NagaPreview`.
- The installer (`Install.cmd`) is per-user and needs no admin rights; it prints the exe's SHA-256 and signature state before copying anything.

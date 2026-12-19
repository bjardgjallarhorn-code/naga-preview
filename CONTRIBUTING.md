# Contributing to Naga Preview

Thanks for helping. This is a small, Windows-only WPF app, so the workflow is simple.

## Ground rules
- **Stay within EVE's rules.** Contributions must not inject into the game, read its memory, scrape the screen, automate gameplay, or broadcast input to several clients. Features read EVE's own log files or show what Windows already draws.
- **Keep it lightweight.** Quiet previews should cost nothing. Avoid per-frame work, large allocations in polling paths, and new background threads without a reason.
- **Be gentle on the network.** The killboard feed is capped at 1 request per second and keeps nothing on disk. Do not add new network calls without discussing it in an issue first.
- **Treat outside data as hostile.** Log lines, feed responses and user-picked files get a size limit and strict parsing (see `Services/InputLimits.cs`, `SafeWav.cs`), and a test in `LogReplayTest -- hardening`. Do not add code that downloads and runs anything.

## Setup
1. Install Windows 10/11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).
2. Fork and clone the repository.
3. Build and run:
   ```powershell
   cd NagaPreview
   dotnet build -c Release
   dotnet run -c Release
   ```
4. Parser changes: run the replay harness (`dotnet run --project LogReplayTest -c Release`) and add a case for the new log line. Offline checks that need no EVE install: `-- hardening`, `-- stability`, `-- killboard` (CI runs these).

## Pull requests
- Open an issue first for anything larger than a bug fix.
- One change per pull request, with a short description of what and why.
- Match the existing style: nullable enabled, file-per-feature partial classes for `MainWindow`, no new NuGet packages unless needed.
- Update `CHANGELOG.md` under an "Unreleased" heading and, for user-visible changes, `NagaPreview/README.md`.
- If you add data files (`Data/`), say where the data came from.

## Reporting bugs
Use the bug report template. Include your Windows version, Naga Preview version, display setup (monitors and scaling), and the contents of `%LOCALAPPDATA%\NagaPreview\crash.log` if it exists. `diagnose-crash.cmd` in `scripts/` collects crash records for you.

## Sample logs
EVE logs contain character names. Remove or replace them before attaching logs to an issue.

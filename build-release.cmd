@echo off
rem Double-click to build dist\NagaPreview-v<version>-win-x64.zip (needs the .NET 10 SDK from Microsoft).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build-release.ps1"
echo.
pause

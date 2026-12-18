@echo off
rem Installs the .NET 10 SDK for this user only (no admin), then builds the release zip.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install-dotnet-sdk.ps1"
echo.
pause

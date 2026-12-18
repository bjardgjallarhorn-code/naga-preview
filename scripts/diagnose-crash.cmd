@echo off
rem Double-click to collect Naga Preview crash details into crash-report.log (reads only).
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0diagnose-crash.ps1"
echo.
pause

@echo off
rem Extract the zip first, then double-click this file.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1"
echo.
pause

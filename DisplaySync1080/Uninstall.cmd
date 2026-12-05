@echo off
setlocal
cd /d "%~dp0"
title DisplaySync1080 v2.5.0 Uninstaller - Developed by Dennis.Z
echo Removing DisplaySync1080. Please approve the administrator prompt...
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0DisplaySync1080.ps1" -Remove
if errorlevel 1 (
  echo.
  echo Uninstallation did not complete. Run Manage.cmd for details.
  pause
) else (
  echo.
  echo DisplaySync1080 was removed successfully.
  timeout /t 5 >nul
)

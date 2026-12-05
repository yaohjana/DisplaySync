@echo off
setlocal
cd /d "%~dp0"
title DisplaySync1080 Desktop Shortcut - Developed by Dennis.Z
echo Creating the DisplaySync1080 desktop shortcut...
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0DisplaySync1080.ps1" -CreateShortcut
if errorlevel 1 (
  echo Unable to create the shortcut. Install DisplaySync1080 first.
  pause
) else (
  echo Desktop shortcut created successfully.
  timeout /t 4 >nul
)


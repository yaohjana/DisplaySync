@echo off
setlocal
cd /d "%~dp0"
title DisplaySync1080 v2.5.0 - Screen Buddy
echo Installing Screen Buddy for all users. Approve the administrator prompt.
echo Setup will NOT change display settings. Auto sync is OFF by default.
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0DisplaySync1080.ps1" -Install
if errorlevel 1 (
  echo Installation did not complete. See the DisplaySync1080 log.
  pause
  exit /b 1
)
echo Installed. Open Manage.cmd to choose your preferences.
pause

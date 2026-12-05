@echo off
setlocal
cd /d "%~dp0"
title DisplaySync1080 - Classroom Installation
echo Install classroom mode for all users. Approve the administrator prompt.
echo Future helper launches will enable continuous automatic correction.
echo Setup does not change current display settings.
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0DisplaySync1080.ps1" -Install -Classroom
if errorlevel 1 (
  echo Installation failed. See the log.
  pause
  exit /b 1
)
echo Installed. Include the application and login entry in your restore baseline.
pause

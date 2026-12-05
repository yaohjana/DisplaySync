@echo off
setlocal
cd /d "%~dp0"
if not exist "%~dp0DisplayHelper.exe" (
  echo DisplayHelper.exe is missing. Extract the complete package first.
  pause
  exit /b 1
)
start "" "%~dp0DisplayHelper.exe"

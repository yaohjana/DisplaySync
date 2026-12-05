@echo off
setlocal
cd /d "%~dp0"
rem Advanced explicit correction command. Does not install or enable auto sync.
powershell.exe -NoProfile -NonInteractive -WindowStyle Hidden -ExecutionPolicy Bypass -STA -File "%~dp0DisplaySync1080.ps1" -Apply -Silent -Force -SingleAttempt
exit /b %errorlevel%

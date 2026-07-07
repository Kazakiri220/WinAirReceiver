@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p5w3-iphone-playback-regression.ps1" %*
exit /b %ERRORLEVEL%

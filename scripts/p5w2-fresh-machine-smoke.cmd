@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p5w2-fresh-machine-smoke.ps1" %*
exit /b %ERRORLEVEL%

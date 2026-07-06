@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p1w4-release-smoke.ps1" %*
exit /b %ERRORLEVEL%

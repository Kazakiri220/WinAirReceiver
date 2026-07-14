@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p6-discovery-smoke.ps1" %*
exit /b %ERRORLEVEL%

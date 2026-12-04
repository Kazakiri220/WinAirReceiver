@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p9-file-exchange-smoke.ps1" %*
exit /b %ERRORLEVEL%

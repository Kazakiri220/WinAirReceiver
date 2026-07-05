@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%week5-summarize-lifecycle-logs.ps1" %*
exit /b %ERRORLEVEL%

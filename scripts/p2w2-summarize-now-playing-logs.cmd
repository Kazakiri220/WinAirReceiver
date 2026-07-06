@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p2w2-summarize-now-playing-logs.ps1" %*
exit /b %ERRORLEVEL%

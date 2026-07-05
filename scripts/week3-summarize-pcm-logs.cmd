@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%week3-summarize-pcm-logs.ps1" %*
exit /b %ERRORLEVEL%

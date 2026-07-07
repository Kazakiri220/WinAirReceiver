@echo off
setlocal

set "SCRIPT_DIR=%~dp0"
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%p5w1-release-verify.ps1" %*
exit /b %ERRORLEVEL%

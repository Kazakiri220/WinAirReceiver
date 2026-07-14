@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0p8-loopback-smoke.ps1" %*
exit /b %ERRORLEVEL%

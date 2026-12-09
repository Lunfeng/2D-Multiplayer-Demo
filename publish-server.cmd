@echo off
setlocal

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Server\Main\Deployment\Publish-Server.ps1" %*
set "publishExit=%errorlevel%"

if not "%publishExit%"=="0" echo Server publish failed. Exit code: %publishExit%. >&2
if not defined SERVER_NO_PAUSE pause
exit /b %publishExit%

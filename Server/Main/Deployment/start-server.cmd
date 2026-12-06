@echo off
setlocal
if not exist "%~dp0Server.Main.dll" (
    echo Server.Main.dll is missing. Publish the server first. >&2
    set "serverExit=1"
    goto startupFailed
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-LocalMongo.ps1"
set "serverExit=%errorlevel%"
if not "%serverExit%"=="0" goto startupFailed

pushd "%~dp0" || (
    set "serverExit=1"
    goto startupFailed
)
dotnet Server.Main.dll -m Release --pid 1
set "serverExit=%errorlevel%"
popd
if not "%serverExit%"=="0" goto startupFailed
exit /b 0

:startupFailed
echo Server startup failed. Exit code: %serverExit%. >&2
pause
exit /b %serverExit%

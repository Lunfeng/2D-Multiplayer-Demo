@echo off
setlocal
if not exist "%~dp0Server.Main.exe" (
    echo Server.Main.exe is missing. Publish the server with publish-server.cmd first. >&2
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
"%~dp0Server.Main.exe" -m Release --pid 1
set "serverExit=%errorlevel%"
popd
if not "%serverExit%"=="0" goto startupFailed
exit /b 0

:startupFailed
echo Server startup failed. Exit code: %serverExit%. >&2
pause
exit /b %serverExit%

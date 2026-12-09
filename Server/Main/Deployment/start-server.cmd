@echo off
setlocal
for %%F in (Server.Main.exe Fantasy.config Start-LocalMongo.ps1 BattleConfig\BattleConfig.json) do (
    if not exist "%~dp0%%F" (
        echo Published server file is missing: "%~dp0%%F". >&2
        set "serverExit=1"
        goto startupFailed
    )
)

pushd "%~dp0" || (
    set "serverExit=1"
    goto startupFailed
)

powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Start-LocalMongo.ps1"
set "serverExit=%errorlevel%"
if not "%serverExit%"=="0" goto finish

".\Server.Main.exe" -m Release --pid 1
set "serverExit=%errorlevel%"

:finish
popd
if not "%serverExit%"=="0" goto startupFailed
exit /b 0

:startupFailed
echo Server stopped with exit code %serverExit%. >&2
if not defined SERVER_NO_PAUSE pause
exit /b %serverExit%

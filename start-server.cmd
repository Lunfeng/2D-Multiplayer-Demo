@echo off
setlocal
set "serverDir=%~dp0Build\Server"
for %%F in (start-server.cmd BattleConfig\BattleConfig.json) do (
    if not exist "%serverDir%\%%F" (
        echo Published server file is missing: "%serverDir%\%%F". >&2
        echo Run publish-server.cmd to refresh the package. >&2
        if not defined SERVER_NO_PAUSE pause
        exit /b 1
    )
)

call "%serverDir%\start-server.cmd"
exit /b %errorlevel%

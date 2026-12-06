@echo off
setlocal
if not exist "%~dp0Build\Server\start-server.cmd" (
    echo Server is not published. Run publish-server.cmd first. >&2
    pause
    exit /b 1
)

call "%~dp0Build\Server\start-server.cmd"
exit /b %errorlevel%

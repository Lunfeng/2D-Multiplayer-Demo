@echo off
setlocal
pushd "%~dp0" || exit /b 1

dotnet publish "Server\Main\Main.csproj" -c Release -r win-x64 --self-contained false -o "Build\Server"
set "publishExit=%errorlevel%"
popd

if not "%publishExit%"=="0" exit /b %publishExit%
echo Server published to "%~dp0Build\Server".
pause
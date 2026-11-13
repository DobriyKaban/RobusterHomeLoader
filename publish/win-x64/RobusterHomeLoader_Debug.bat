@echo off
setlocal
title RobusterHomeLoader - Debug Console
cd /d "%~dp0"

echo =====================================================================
echo    ROBUSTER HOME LOADER - DEBUG CONSOLE ^& LIVE LOG STREAM
echo =====================================================================
echo Starting Space Station 14 launcher in debug mode...
echo Live diagnostic logs will be streamed directly to this console window.
echo.

if exist "RobusterHomeLoader.exe" (
    RobusterHomeLoader.exe --debug --console %*
) else if exist "publish\win-x64\RobusterHomeLoader.exe" (
    publish\win-x64\RobusterHomeLoader.exe --debug --console %*
) else (
    echo [*] Published executable not found, running via dotnet run...
    dotnet run --project src\Robuster.App\Robuster.App.csproj -- --debug --console %*
)

set EXIT_CODE=%ERRORLEVEL%
if %EXIT_CODE% neq 0 (
    echo.
    echo =====================================================================
    echo [ERROR] Launcher terminated with exit code: %EXIT_CODE%
    echo Check the diagnostic output above or in:
    echo %APPDATA%\RobusterHomeLoader\logs\
    echo =====================================================================
    echo.
    pause
)

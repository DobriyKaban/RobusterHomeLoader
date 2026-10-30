@echo off
setlocal enabledelayedexpansion
title RobusterHomeLoader Builder

:: Set working directory to script location
cd /d "%~dp0"

echo =====================================================================
echo           ROBUSTER HOME LOADER - BUILD ^& PUBLISH SYSTEM
echo                 Space Station 14 Modding Launcher
echo =====================================================================
echo.

:: 1. Verify dotnet SDK installation
where dotnet >nul 2>nul
if %ERRORLEVEL% neq 0 (
    echo [ERROR] .NET SDK is not found in PATH!
    echo Please install .NET 10 SDK: https://dotnet.microsoft.com/download
    echo.
    pause
    exit /b 1
)

for /f "tokens=*" %%v in ('dotnet --version') do set DOTNET_VER=%%v
echo [OK] Detected .NET SDK Version: %DOTNET_VER%
echo.

:: Process arguments if passed
if /i "%~1"=="--publish" goto DO_PUBLISH
if /i "%~1"=="--build" goto DO_BUILD
if /i "%~1"=="--run" goto DO_RUN
if /i "%~1"=="--debug" goto DO_DEBUG
if /i "%~1"=="--run-debug" goto DO_DEBUG
if /i "%~1"=="--test" goto DO_TEST
if /i "%~1"=="--clean" goto DO_CLEAN

:MENU
echo Choose action:
echo   [1] Full Release Publish (Creates standalone launcher package)
echo   [2] Fast Compile Solution (dotnet build)
echo   [3] Compile and Launch (Build ^& Run immediately)
echo   [4] Compile and Launch with DEBUG CONSOLE (Live logs)
echo   [5] Run Unit Tests (dotnet test)
echo   [6] Clean build artifacts
echo   [0] Exit
echo.
set /p CHOICE="Enter option [0-6]: "

if "%CHOICE%"=="1" goto DO_PUBLISH
if "%CHOICE%"=="2" goto DO_BUILD
if "%CHOICE%"=="3" goto DO_RUN
if "%CHOICE%"=="4" goto DO_DEBUG
if "%CHOICE%"=="5" goto DO_TEST
if "%CHOICE%"=="6" goto DO_CLEAN
if "%CHOICE%"=="0" exit /b 0

echo Invalid choice.
echo.
goto MENU

:: =====================================================================
:: FULL RELEASE PUBLISH
:: =====================================================================
:DO_PUBLISH
echo.
echo =====================================================================
echo [*] Starting Full Release Publish (win-x64)...
echo =====================================================================

set OUT_DIR=publish\win-x64
if exist "%OUT_DIR%" (
    echo [*] Cleaning old publish directory...
    rmdir /s /q "%OUT_DIR%"
)

echo [*] Publishing Robuster.App (Main Launcher)...
dotnet publish src\Robuster.App\Robuster.App.csproj -c Release -r win-x64 --no-self-contained -o "%OUT_DIR%"
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Failed to publish Robuster.App!
    if "%~1"=="" pause
    exit /b %ERRORLEVEL%
)

echo.
echo [*] Publishing Robuster.Loader (Game Bootstrap Runner)...
dotnet publish src\Robuster.Loader\Robuster.Loader.csproj -c Release -r win-x64 --no-self-contained -o "%OUT_DIR%\loader"
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Failed to publish Robuster.Loader!
    if "%~1"=="" pause
    exit /b %ERRORLEVEL%
)

if exist "%OUT_DIR%\loader\zstd.dll" (
    copy /y "%OUT_DIR%\loader\zstd.dll" "%OUT_DIR%\loader\libzstd.dll" >nul
)

echo.
echo [*] Publishing Sample Plugins (Community Store)...
dotnet publish src\Robuster.Plugin.SampleStore\Robuster.Plugin.SampleStore.csproj -c Release -o "%OUT_DIR%\plugins\Store"
if %ERRORLEVEL% neq 0 (
    echo [WARNING] Failed to publish Sample Store plugin, continuing...
)

echo.
echo [*] Setting up launcher files and directories...
:: Create handy executable alias
if exist "%OUT_DIR%\Robuster.App.exe" (
    copy /y "%OUT_DIR%\Robuster.App.exe" "%OUT_DIR%\RobusterHomeLoader.exe" >nul
)

:: Create mods and resourcepacks folders in output
if not exist "%OUT_DIR%\mods" mkdir "%OUT_DIR%\mods"
if not exist "%OUT_DIR%\resourcepacks" mkdir "%OUT_DIR%\resourcepacks"

:: Copy Debug Console batch launcher to output
if exist "RobusterHomeLoader_Debug.bat" (
    echo [*] Copying RobusterHomeLoader_Debug.bat to output...
    copy /y "RobusterHomeLoader_Debug.bat" "%OUT_DIR%\RobusterHomeLoader_Debug.bat" >nul
    copy /y "RobusterHomeLoader_Debug.bat" "%OUT_DIR%\Run_Debug.bat" >nul
)

:: Write signing key if present in Core
if not exist "%OUT_DIR%\signing_key" (
    (
        echo -----BEGIN PUBLIC KEY-----
        echo MCowBQYDK2VwAyEApQ9mAhMLbmhQqRH7itgNo75S5rCSMsMXvVRmMv1d9NQ=
        echo -----END PUBLIC KEY-----
    ) > "%OUT_DIR%\signing_key"
)

echo.
echo =====================================================================
echo [SUCCESS] RobusterHomeLoader successfully published!
echo Location:         %CD%\%OUT_DIR%
echo Executable:       %CD%\%OUT_DIR%\RobusterHomeLoader.exe
echo Debug Launcher:   %CD%\%OUT_DIR%\RobusterHomeLoader_Debug.bat
echo =====================================================================
if not "%~1"=="" goto END

echo.
echo Launch options:
echo   [1] Launch normally ^(RobusterHomeLoader.exe^)
echo   [2] Launch with DEBUG CONSOLE ^(RobusterHomeLoader_Debug.bat^)
echo   [3] Skip and exit
echo.
set /p RUN_CHOICE="Enter option [1-3, default=1]: "
if "%RUN_CHOICE%"=="2" (
    start "" "%OUT_DIR%\RobusterHomeLoader_Debug.bat"
) else if "%RUN_CHOICE%"=="3" (
    goto END
) else (
    start "" "%OUT_DIR%\RobusterHomeLoader.exe"
)
goto END

:: =====================================================================
:: FAST COMPILE
:: =====================================================================
:DO_BUILD
echo.
echo [*] Compiling RobusterHomeLoader.slnx...
dotnet build RobusterHomeLoader.slnx -c Release
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Build failed!
    pause
    exit /b %ERRORLEVEL%
)
echo [SUCCESS] Build succeeded!
goto END

:: =====================================================================
:: COMPILE AND RUN
:: =====================================================================
:DO_RUN
echo.
echo [*] Building and launching Robuster.App...
dotnet run --project src\Robuster.App\Robuster.App.csproj
goto END

:: =====================================================================
:: COMPILE AND RUN WITH DEBUG CONSOLE
:: =====================================================================
:DO_DEBUG
echo.
echo [*] Building and launching Robuster.App with live debug console...
dotnet run --project src\Robuster.App\Robuster.App.csproj -- --debug --console
goto END

:: =====================================================================
:: RUN UNIT TESTS
:: =====================================================================
:DO_TEST
echo.
echo [*] Running unit tests...
dotnet test tests\Robuster.Tests\Robuster.Tests.csproj
goto END

:: =====================================================================
:: CLEAN ARTIFACTS
:: =====================================================================
:DO_CLEAN
echo.
echo [*] Cleaning solution...
dotnet clean RobusterHomeLoader.slnx
if exist publish rmdir /s /q publish
echo [SUCCESS] Clean complete!
goto END

:END
echo.
echo Done.
if "%~1"=="" pause

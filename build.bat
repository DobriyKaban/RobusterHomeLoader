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
set BIN_DIR=%OUT_DIR%\bin
set DATA_DIR=%OUT_DIR%\data
if exist "%OUT_DIR%" (
    echo [*] Cleaning old publish directory...
    rmdir /s /q "%OUT_DIR%"
)

if exist "..\injector\build.ps1" (
    echo.
    echo [*] Compiling Runtime Injector...
    powershell -NoProfile -ExecutionPolicy Bypass -File "..\injector\build.ps1"
    if !ERRORLEVEL! neq 0 (
        echo [ERROR] Failed to compile Runtime Injector!
        if "%~1"=="" pause
        exit /b !ERRORLEVEL!
    )
)

echo.
echo [*] Publishing Robuster.App (Main Launcher)...
call :PUBLISH_PROJECT "src\Robuster.App" "src\Robuster.App\Robuster.App.csproj" "-r win-x64 --no-self-contained" "%BIN_DIR%"
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Failed to publish Robuster.App!
    if "%~1"=="" pause
    exit /b %ERRORLEVEL%
)

echo.
echo [*] Publishing Robuster.Loader (Game Bootstrap Runner)...
call :PUBLISH_PROJECT "src\Robuster.Loader" "src\Robuster.Loader\Robuster.Loader.csproj" "-r win-x64 --no-self-contained" "%BIN_DIR%\loader"
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Failed to publish Robuster.Loader!
    if "%~1"=="" pause
    exit /b %ERRORLEVEL%
)

if exist "%BIN_DIR%\loader\zstd.dll" (
    copy /y "%BIN_DIR%\loader\zstd.dll" "%BIN_DIR%\loader\libzstd.dll" >nul
)

echo.
echo [*] Publishing Sample Plugins (Community Store)...
call :PUBLISH_PROJECT "src\Robuster.Plugin.SampleStore" "src\Robuster.Plugin.SampleStore\Robuster.Plugin.SampleStore.csproj" "" "%DATA_DIR%\addons\Store"
if %ERRORLEVEL% neq 0 (
    echo [WARNING] Failed to publish Sample Store plugin, continuing...
)

echo.
echo [*] Publishing Test Addons (PageSculptor, Calculator, NavStudio)...
call :PUBLISH_PROJECT "src\Robuster.Addon.PageSculptor" "src\Robuster.Addon.PageSculptor\Robuster.Addon.PageSculptor.csproj" "" "%DATA_DIR%\addons\PageSculptor"
if %ERRORLEVEL% neq 0 (
    echo [WARNING] Failed to publish PageSculptor addon, continuing...
)
call :PUBLISH_PROJECT "src\Robuster.Addon.Calculator" "src\Robuster.Addon.Calculator\Robuster.Addon.Calculator.csproj" "" "%DATA_DIR%\addons\Calculator"
if %ERRORLEVEL% neq 0 (
    echo [WARNING] Failed to publish Calculator addon, continuing...
)
call :PUBLISH_PROJECT "src\Robuster.Addon.NavStudio" "src\Robuster.Addon.NavStudio\Robuster.Addon.NavStudio.csproj" "" "%DATA_DIR%\addons\NavStudio"
if %ERRORLEVEL% neq 0 (
    echo [WARNING] Failed to publish NavStudio addon, continuing...
)

echo.
echo [*] Setting up launcher files and directories...
if not exist "%DATA_DIR%\mods" mkdir "%DATA_DIR%\mods"
if not exist "%DATA_DIR%\resourcepacks" mkdir "%DATA_DIR%\resourcepacks"
if not exist "%DATA_DIR%\addons" mkdir "%DATA_DIR%\addons"
if not exist "%BIN_DIR%\injector" mkdir "%BIN_DIR%\injector"

if exist "..\injector\target\release\bootstrap.dll" (
    echo [*] Copying Runtime Injector binaries...
    copy /y "..\injector\target\release\bootstrap.dll" "%BIN_DIR%\injector\bootstrap.dll" >nul
    copy /y "..\injector\target\release\Payload.HotReload.dll" "%BIN_DIR%\injector\Payload.HotReload.dll" >nul
    copy /y "..\injector\target\release\Payload.HotReload.deps.json" "%BIN_DIR%\injector\Payload.HotReload.deps.json" >nul
    copy /y "..\injector\target\release\Payload.HotReload.runtimeconfig.json" "%BIN_DIR%\injector\Payload.HotReload.runtimeconfig.json" >nul
    if exist "%BIN_DIR%\0Harmony.dll" (
        copy /y "%BIN_DIR%\0Harmony.dll" "%BIN_DIR%\injector\0Harmony.dll" >nul
    ) else if exist "%BIN_DIR%\loader\0Harmony.dll" (
        copy /y "%BIN_DIR%\loader\0Harmony.dll" "%BIN_DIR%\injector\0Harmony.dll" >nul
    )
)

if exist "RobusterHomeLoader_Debug.bat" (
    echo [*] Copying RobusterHomeLoader_Debug.bat to root...
    copy /y "RobusterHomeLoader_Debug.bat" "%OUT_DIR%\RobusterHomeLoader_Debug.bat" >nul
)

if not exist "%BIN_DIR%\signing_key" (
    (
        echo -----BEGIN PUBLIC KEY-----
        echo MCowBQYDK2VwAyEApQ9mAhMLbmhQqRH7itgNo75S5rCSMsMXvVRmMv1d9NQ=
        echo -----END PUBLIC KEY-----
    ) > "%BIN_DIR%\signing_key"
)

echo.
echo [*] Creating root launcher host and pruning unnecessary binaries...
powershell -NoProfile -ExecutionPolicy Bypass -Command "$ErrorActionPreference = 'Stop'; $out = (Resolve-Path '%OUT_DIR%').Path; $bin = Join-Path $out 'bin'; $data = Join-Path $out 'data'; $dotnetRoot = Split-Path (Get-Command dotnet).Source; $sdkDir = Get-ChildItem (Join-Path $dotnetRoot 'sdk') -Directory | Sort-Object Name -Descending | Select-Object -First 1 -ExpandProperty FullName; $hostModel = Join-Path $sdkDir 'Microsoft.NET.HostModel.dll'; & dotnet fsi --nologo -r:$hostModel 'tools\CreateRootHost.fsx' $out; if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; Remove-Item (Join-Path $bin 'Robuster.App.exe') -Force -ErrorAction SilentlyContinue; Get-ChildItem $out -Recurse -File | Where-Object { $_.Extension -in '.pdb','.xml','.dylib','.a','.so' -or $_.Name -match '\.so\.\d+$' } | Remove-Item -Force -ErrorAction SilentlyContinue; Get-ChildItem $out -Recurse -Directory -Filter 'runtimes' | ForEach-Object { Get-ChildItem $_.FullName -Directory | Where-Object { $_.Name -ne 'win-x64' } | Remove-Item -Recurse -Force -ErrorAction SilentlyContinue }; $hostBins = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase); Get-ChildItem $bin -File | ForEach-Object { [void]$hostBins.Add($_.Name) }; $addonsRoot = Join-Path $data 'addons'; if (Test-Path $addonsRoot) { Get-ChildItem $addonsRoot -Directory | ForEach-Object { $rt = Join-Path $_.FullName 'runtimes'; if (Test-Path $rt) { Remove-Item $rt -Recurse -Force -ErrorAction SilentlyContinue }; Get-ChildItem $_.FullName -File | Where-Object { $hostBins.Contains($_.Name) -or $_.Extension -eq '.pdb' -or $_.Name -eq 'Robuster.App.exe' } | Remove-Item -Force -ErrorAction SilentlyContinue } }"
if %ERRORLEVEL% neq 0 (
    echo [ERROR] Failed to finalize release layout!
    if "%~1"=="" pause
    exit /b %ERRORLEVEL%
)
if not exist "%OUT_DIR%\RobusterHomeLoader.exe" (
    echo [ERROR] Root RobusterHomeLoader.exe was not generated!
    if "%~1"=="" pause
    exit /b 1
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
if exist "..\injector\build.ps1" (
    echo [*] Compiling Runtime Injector...
    powershell -NoProfile -ExecutionPolicy Bypass -File "..\injector\build.ps1"
    if !ERRORLEVEL! neq 0 (
        echo [ERROR] Failed to compile Runtime Injector!
        pause
        exit /b !ERRORLEVEL!
    )
)
echo [*] Compiling RobusterHomeLoader.slnx...
dotnet build RobusterHomeLoader.slnx -c Release --disable-build-servers -m:1 -p:UseSharedCompilation=false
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
exit /b 0

:PUBLISH_PROJECT
set "PUB_PROJ_DIR=%~1"
set "PUB_CSPROJ=%~2"
set "PUB_EXTRA=%~3"
set "PUB_OUT=%~4"
for /L %%I in (1,1,5) do (
    if exist "%PUB_PROJ_DIR%\obj\Release" rmdir /s /q "%PUB_PROJ_DIR%\obj\Release" 2>nul
    dotnet publish "%PUB_CSPROJ%" -c Release %PUB_EXTRA% --disable-build-servers -m:1 -p:UseSharedCompilation=false -p:NuGetAudit=false -p:DebugType=none -p:DebugSymbols=false -o "%PUB_OUT%"
    if !ERRORLEVEL! equ 0 exit /b 0
    ping -n 3 127.0.0.1 >nul
)
exit /b 1

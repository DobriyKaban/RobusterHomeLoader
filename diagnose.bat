@echo off
setlocal
title RobusterHomeLoader Diagnostics
cd /d "%~dp0"
echo.
echo  Collecting launcher diagnostics into diag-report.txt ...
echo  This does not change any files except the report.
echo.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0diagnose.ps1"
echo.
echo  Report: "%~dp0diag-report.txt"
start notepad "%~dp0diag-report.txt"
pause

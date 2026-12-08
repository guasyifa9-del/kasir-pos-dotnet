@echo off
set "SCRIPT_DIR=%~dp0"
title Memulai Sistem Gaya Cell POS...

if exist "%SCRIPT_DIR%Launch_App.ps1" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%Launch_App.ps1"
) else if exist "%SCRIPT_DIR%publish\Launch_App.ps1" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%publish\Launch_App.ps1"
) else if exist "%SCRIPT_DIR%..\Launch_App.ps1" (
    powershell -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT_DIR%..\Launch_App.ps1"
)
exit

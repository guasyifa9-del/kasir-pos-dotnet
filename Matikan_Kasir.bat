@echo off
title Mematikan Server Gaya Cell POS...
taskkill /F /IM KasirApp.Web.exe >nul 2>&1
for /f "tokens=5" %%a in ('netstat -aon ^| findstr ":5159" ^| findstr "LISTENING"') do taskkill /F /PID %%a >nul 2>&1
echo ========================================================
echo   Server Aplikasi Gaya Cell POS berhasil dimatikan.
echo ========================================================
timeout /t 2 >nul
exit

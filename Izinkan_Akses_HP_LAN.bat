@echo off
echo ===================================================
echo   MEMBUKA FIREWALL UNTUK AKSES HP / LAPTOP LAIN
echo ===================================================
echo.
netsh advfirewall firewall add rule name="KasirApp Port 5159" dir=in action=allow protocol=TCP localport=5159 >nul 2>&1
if %errorlevel% equ 0 (
    echo [SUKSES] Port 5159 berhasil diizinkan di Windows Firewall!
    echo Sekarang HP / Laptop lain sudah bisa mengakses KasirApp.
) else (
    echo [PENTING] Silakan Klik Kanan file ini lalu pilih 'Run as Administrator'!
)
echo.
pause
exit

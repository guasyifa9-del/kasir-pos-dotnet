@echo off
set "SCRIPT_DIR=%~dp0"
set "TARGET_PS1=%SCRIPT_DIR%Launch_App.ps1"
set "ICON_PATH=%SCRIPT_DIR%src\KasirApp.Web\wwwroot\favicon.ico"
if not exist "%ICON_PATH%" (
    set "ICON_PATH=%SCRIPT_DIR%wwwroot\favicon.ico"
)
set "SHORTCUT_PATH=%USERPROFILE%\Desktop\Gaya Cell App.lnk"

powershell -NoProfile -ExecutionPolicy Bypass -Command "$ws = New-Object -ComObject WScript.Shell; $sc = $ws.CreateShortcut('%SHORTCUT_PATH%'); $sc.TargetPath = 'powershell.exe'; $sc.Arguments = '-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"'%TARGET_PS1%'\"'; $sc.WorkingDirectory = '%SCRIPT_DIR%'; $sc.IconLocation = '%ICON_PATH%'; $sc.Save()" >nul 2>&1

start "" powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File "%TARGET_PS1%"
exit

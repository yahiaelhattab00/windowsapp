@echo off
setlocal
title Install Elhattab Portals
set "DEST=%LOCALAPPDATA%\ElhattabPortals\app"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1
taskkill /im ElhattabPortals.exe /f >nul 2>&1
if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)
powershell -NoProfile -ExecutionPolicy Bypass -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Desktop')+'\Elhattab Portals.lnk');$s.TargetPath='%DEST%\ElhattabPortals.exe';$s.WorkingDirectory='%DEST%';$s.Save();$p=[Environment]::GetFolderPath('Programs')+'\Elhattab Portals.lnk';$t=(New-Object -ComObject WScript.Shell).CreateShortcut($p);$t.TargetPath='%DEST%\ElhattabPortals.exe';$t.WorkingDirectory='%DEST%';$t.Save()"
echo.
echo Done. A shortcut "Elhattab Portals" is on your Desktop.
start "" "%DEST%\ElhattabPortals.exe"
timeout /t 3 >nul

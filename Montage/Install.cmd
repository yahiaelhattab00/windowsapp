@echo off
setlocal
title Install Elhattab Montage
:: Installs for this Windows user only: no administrator rights needed, and updates install by themselves.

set "DEST=%LOCALAPPDATA%\Programs\Elhattab Montage"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1

taskkill /im ElhattabMontage.exe /f >nul 2>&1

if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)

:: Start menu + Desktop shortcuts, and "Send to > Elhattab Montage" for photos picked in File Explorer
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('SendTo'))) {" ^
  "  $s = $w.CreateShortcut($d + '\Elhattab Montage.lnk'); $s.TargetPath = '%DEST%\ElhattabMontage.exe'; $s.WorkingDirectory = '%DEST%'; $s.IconLocation = '%DEST%\ElhattabMontage.exe,0'; $s.Save() }"

start "" "%DEST%\ElhattabMontage.exe"
echo.
echo Done. Elhattab Montage is open. Use the Elhattab Montage shortcut on the Desktop,
echo or pick photos in File Explorer, right-click, Send to, Elhattab Montage.
timeout /t 8 >nul

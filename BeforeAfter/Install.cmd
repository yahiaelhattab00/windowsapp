@echo off
setlocal
title Install Elhattab Before After
:: Installs for this Windows user only: no administrator rights needed, and updates install by themselves.

set "DEST=%LOCALAPPDATA%\Programs\Elhattab Before After"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1

taskkill /im ElhattabBeforeAfter.exe /f >nul 2>&1

if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)

:: Start menu + Desktop shortcuts
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {" ^
  "  $s = $w.CreateShortcut($d + '\Elhattab Before After.lnk'); $s.TargetPath = '%DEST%\ElhattabBeforeAfter.exe'; $s.WorkingDirectory = '%DEST%'; $s.IconLocation = '%DEST%\ElhattabBeforeAfter.exe,0'; $s.Save() }"

start "" "%DEST%\ElhattabBeforeAfter.exe"
echo.
echo Done. Elhattab Before After is open. Use the Elhattab Before After shortcut on the Desktop.
timeout /t 8 >nul

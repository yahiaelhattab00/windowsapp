@echo off
setlocal
title Install Elhattab X-Ray
:: Installs for this Windows user only: no administrator rights needed, and updates install by themselves.

set "DEST=%LOCALAPPDATA%\Programs\Elhattab X-Ray"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1

taskkill /im ElhattabXRay.exe /f >nul 2>&1
taskkill /im ElhattabSensor.exe /f >nul 2>&1

if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)

if not exist "%ProgramData%\ElhattabXRay" mkdir "%ProgramData%\ElhattabXRay"

:: start with Windows (for this user)
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "Elhattab X-Ray" /t REG_SZ /d "\"%DEST%\ElhattabXRay.exe\"" /f >nul

:: Start menu + Desktop shortcuts
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {" ^
  "  $s = $w.CreateShortcut($d + '\Elhattab X-Ray.lnk'); $s.TargetPath = '%DEST%\ElhattabXRay.exe'; $s.WorkingDirectory = '%DEST%'; $s.Save() }"

start "" "%DEST%\ElhattabXRay.exe"
echo.
echo Done. Elhattab X-Ray is open. Use the Elhattab X-Ray shortcut on the Desktop.
echo X-rays are kept in C:\Elhattab X-Ray Data (back this folder up).
timeout /t 8 >nul

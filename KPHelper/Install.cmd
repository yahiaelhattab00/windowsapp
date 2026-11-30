@echo off
setlocal
title Install KP Sensor Helper

:: needs admin once (KP Dental runs as admin, so the helper must too)
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

set "DEST=%ProgramFiles%\KP Sensor Helper"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1

:: stop the old PowerShell auto-open script and this helper if running
schtasks /end /tn "KP Dental Auto-Open" >nul 2>&1
schtasks /delete /tn "KP Dental Auto-Open" /f >nul 2>&1
powershell -NoProfile -Command "Get-CimInstance Win32_Process -Filter \"Name='powershell.exe'\" | Where-Object { $_.CommandLine -like '*KPDental-AutoOpen.ps1*' } | ForEach-Object { Stop-Process -Id $_.ProcessId -Force }" >nul 2>&1
schtasks /end /tn "KP Sensor Helper" >nul 2>&1
taskkill /im KPSensorHelper.exe /f >nul 2>&1

if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)

:: start at every log-on, as admin, without asking
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$u = [Security.Principal.WindowsIdentity]::GetCurrent().Name;" ^
  "$a = New-ScheduledTaskAction -Execute '%DEST%\KPSensorHelper.exe' -WorkingDirectory '%DEST%';" ^
  "$t = New-ScheduledTaskTrigger -AtLogOn -User $u;" ^
  "$p = New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest;" ^
  "$s = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -RestartCount 999 -RestartInterval (New-TimeSpan -Minutes 1) -MultipleInstances IgnoreNew;" ^
  "Register-ScheduledTask -TaskName 'KP Sensor Helper' -Action $a -Trigger $t -Principal $p -Settings $s -Force | Out-Null"
if errorlevel 1 (echo Could not create the start-up task. & pause & exit /b 1)

:: Start menu + Desktop shortcuts (they start the helper through the task, so no admin prompt)
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {" ^
  "  $s = $w.CreateShortcut($d + '\KP Sensor Helper.lnk'); $s.TargetPath = '%DEST%\KPSensorHelper.exe'; $s.WorkingDirectory = '%DEST%'; $s.Save() }"

schtasks /run /tn "KP Sensor Helper" >nul
echo.
echo Done. KP Sensor Helper is running: look for its icon by the clock
echo (click the ^ arrow next to the clock if you don't see it).
timeout /t 6 >nul

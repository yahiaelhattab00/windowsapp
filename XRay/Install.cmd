@echo off
setlocal
title Install Elhattab X-Ray

:: needs admin once (KP Dental runs as admin, so this app must too to read the sensor state)
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)

set "DEST=%ProgramFiles%\Elhattab X-Ray"
echo Installing to %DEST% ...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ChildItem -LiteralPath '%~dp0' -Recurse | Unblock-File" >nul 2>&1

schtasks /end /tn "Elhattab X-Ray" >nul 2>&1
taskkill /im ElhattabXRay.exe /f >nul 2>&1

if not exist "%DEST%" mkdir "%DEST%"
xcopy "%~dp0*" "%DEST%\" /E /Y /I /Q >nul
if errorlevel 1 (echo Copy failed. & pause & exit /b 1)

:: settings folder: the shortcut (not admin) leaves a note there to bring the open window to the front
if not exist "%ProgramData%\ElhattabXRay" mkdir "%ProgramData%\ElhattabXRay"
icacls "%ProgramData%\ElhattabXRay" /grant *S-1-5-32-545:(OI)(CI)M >nul 2>&1

:: start at every log-on, as admin, without asking
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$u = [Security.Principal.WindowsIdentity]::GetCurrent().Name;" ^
  "$a = New-ScheduledTaskAction -Execute '%DEST%\ElhattabXRay.exe' -WorkingDirectory '%DEST%';" ^
  "$t = New-ScheduledTaskTrigger -AtLogOn -User $u;" ^
  "$p = New-ScheduledTaskPrincipal -UserId $u -LogonType Interactive -RunLevel Highest;" ^
  "$s = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -MultipleInstances IgnoreNew;" ^
  "Register-ScheduledTask -TaskName 'Elhattab X-Ray' -Action $a -Trigger $t -Principal $p -Settings $s -Force | Out-Null"
if errorlevel 1 (echo Could not create the start-up task. & pause & exit /b 1)

:: Start menu + Desktop shortcuts (they start the app through the task, so no admin prompt)
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$w = New-Object -ComObject WScript.Shell;" ^
  "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) {" ^
  "  $s = $w.CreateShortcut($d + '\Elhattab X-Ray.lnk'); $s.TargetPath = '%DEST%\ElhattabXRay.exe'; $s.WorkingDirectory = '%DEST%'; $s.Save() }"

schtasks /run /tn "Elhattab X-Ray" >nul
echo.
echo Done. Elhattab X-Ray is open. Use the Elhattab X-Ray shortcut on the Desktop.
echo X-rays are kept in C:\Elhattab X-Ray Data (back this folder up).
timeout /t 8 >nul

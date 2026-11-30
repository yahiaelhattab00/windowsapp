@echo off
setlocal
title Uninstall KP Sensor Helper
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
schtasks /end /tn "KP Sensor Helper" >nul 2>&1
schtasks /delete /tn "KP Sensor Helper" /f >nul 2>&1
taskkill /im KPSensorHelper.exe /f >nul 2>&1
powershell -NoProfile -Command "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) { Remove-Item ($d + '\KP Sensor Helper.lnk') -ErrorAction SilentlyContinue }"
:: removes the program; settings and log stay in C:\ProgramData\KPSensorHelper
cd /d "%TEMP%"
rd /s /q "%ProgramFiles%\KP Sensor Helper" >nul 2>&1
echo KP Sensor Helper removed.
timeout /t 4 >nul

@echo off
setlocal
title Uninstall Elhattab X-Ray
taskkill /im ElhattabXRay.exe /f >nul 2>&1
taskkill /im ElhattabSensor.exe /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "Elhattab X-Ray" /f >nul 2>&1
schtasks /delete /tn "Elhattab X-Ray" /f >nul 2>&1
:: the repair helper (shared with Portals) must not bring it back
reg delete "HKCU\Software\Elhattab Repair\xray" /f >nul 2>&1
rd /s /q "%LOCALAPPDATA%\Elhattab Repair\xray" >nul 2>&1
powershell -NoProfile -Command "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) { Remove-Item ($d + '\Elhattab X-Ray.lnk') -ErrorAction SilentlyContinue }"
:: removes the program only. X-rays and patients stay in the data folder (C:\Elhattab X-Ray Data by default) and in KP Dental.
cd /d "%TEMP%"
rd /s /q "%LOCALAPPDATA%\Programs\Elhattab X-Ray" >nul 2>&1
echo Elhattab X-Ray removed. Your X-rays and patients were kept.
timeout /t 5 >nul

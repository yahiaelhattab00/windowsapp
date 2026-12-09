@echo off
setlocal
title Uninstall Elhattab X-Ray
net session >nul 2>&1
if errorlevel 1 (
  powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
  exit /b
)
schtasks /end /tn "Elhattab X-Ray" >nul 2>&1
schtasks /delete /tn "Elhattab X-Ray" /f >nul 2>&1
taskkill /im ElhattabXRay.exe /f >nul 2>&1
powershell -NoProfile -Command "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'))) { Remove-Item ($d + '\Elhattab X-Ray.lnk') -ErrorAction SilentlyContinue }"
:: removes the program only. X-rays and patients stay in the data folder (C:\Elhattab X-Ray Data by default).
cd /d "%TEMP%"
rd /s /q "%ProgramFiles%\Elhattab X-Ray" >nul 2>&1
echo Elhattab X-Ray removed. Your X-rays and patients were kept.
timeout /t 5 >nul

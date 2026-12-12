@echo off
setlocal
title Uninstall Elhattab Montage
taskkill /im ElhattabMontage.exe /f >nul 2>&1
powershell -NoProfile -Command "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('SendTo'))) { Remove-Item ($d + '\Elhattab Montage.lnk') -ErrorAction SilentlyContinue }"
:: removes the program; your saved pictures are not touched, settings stay in %LOCALAPPDATA%\ElhattabMontage
cd /d "%TEMP%"
rd /s /q "%LOCALAPPDATA%\Programs\Elhattab Montage" >nul 2>&1
echo Elhattab Montage removed.
timeout /t 4 >nul

@echo off
setlocal
title Uninstall Elhattab Before After
taskkill /im ElhattabBeforeAfter.exe /f >nul 2>&1
powershell -NoProfile -Command "foreach ($d in @([Environment]::GetFolderPath('Programs'), [Environment]::GetFolderPath('Desktop'), [Environment]::GetFolderPath('SendTo'))) { Remove-Item ($d + '\Elhattab Before After.lnk') -ErrorAction SilentlyContinue }"
reg delete "HKCU\Software\Classes\.ecases" /f >nul 2>&1
reg delete "HKCU\Software\Classes\ElhattabBeforeAfter.Project" /f >nul 2>&1
:: removes the program; your projects and drafts are kept; your saved pictures are not touched, settings stay in %LOCALAPPDATA%\ElhattabBeforeAfter
cd /d "%TEMP%"
rd /s /q "%LOCALAPPDATA%\Programs\Elhattab Before After" >nul 2>&1
echo Elhattab Before After removed.
timeout /t 4 >nul

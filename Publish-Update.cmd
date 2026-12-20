@echo off
setlocal
cd /d "%~dp0"
where git >nul 2>&1 || (echo Git is not installed. Install "Git for Windows" first. & pause & exit /b 1)
for /f "delims=" %%v in ('powershell -NoProfile -Command "([xml](Get-Content ClinicBrowser\ClinicBrowser.csproj)).Project.PropertyGroup.Version | Where-Object {$_} | Select-Object -First 1"') do set CUR=%%v
echo Current version: %CUR%
set /p NEW=New version (for example 1.0.6): 
if "%NEW%"=="" exit /b 1
echo Write what is new (one line, shown to users once). Leave empty to keep the current note.
set /p NOTE=Note: 
powershell -NoProfile -Command "(Get-Content ClinicBrowser\ClinicBrowser.csproj -Raw) -replace '<Version>[^<]*</Version>','<Version>%NEW%</Version>' | Set-Content ClinicBrowser\ClinicBrowser.csproj -NoNewline"
if not "%NOTE%"=="" powershell -NoProfile -Command "Set-Content -Path ClinicBrowser\whatsnew.txt -Value $env:NOTE -Encoding UTF8" 
git add -A
git commit -m "Release %NEW%"
rem the docs workflow adds a commit after each push: take it first
git pull --rebase --autostash
git push
echo.
echo Done. GitHub is now building version %NEW%. PCs update within a few hours, or press the update button.
pause

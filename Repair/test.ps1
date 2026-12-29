# Build check of the self-repair: program files are blanked, removed and half-updated on purpose, and must come back by themselves.
# Run it with -Log <the app's log.txt>, -Id xray or portals, -App <program folder that has run once for 20 s>, -Exe <its exe>.
param([string]$Id, [string]$App, [string]$Exe, [string]$OldVersion = '', [string]$Log)
$ErrorActionPreference = 'Stop'
$App = (Resolve-Path $App).Path
$homeDir = Join-Path $env:LOCALAPPDATA 'Elhattab Repair'
$tool = Join-Path $homeDir 'ElhattabRepair.exe'
$good = Join-Path $homeDir "$Id\good"
$reg = "HKCU:\Software\Elhattab Repair\$Id"
$name = [IO.Path]::GetFileNameWithoutExtension($Exe)
$script:failed = 0
function Check($what, $ok) { if ($ok) { Write-Host "PASS  $what" } else { Write-Host "FAIL  $what"; $script:failed++ } }
# not Start-Process -Wait: that also waits for the app the helper opens
function Show-Log { Get-Content "$homeDir\log.txt" -ErrorAction SilentlyContinue | Out-Host; Get-ItemProperty $reg | Out-Host }
trap { Show-Log; break }
function Tool([string[]]$a) {
  $p = if ($a) { Start-Process $tool -ArgumentList $a -PassThru } else { Start-Process $tool -PassThru }
  $null = $p.Handle
  if (-not $p.WaitForExit(120000)) { $p.Kill(); throw 'the helper did not finish in 2 minutes' }
  $p.ExitCode
}
function Whole($d) { (Tool @('--check', "`"$d`"")) -eq 0 }
function Stop-App { Get-Process $name, ElhattabSensor -ErrorAction SilentlyContinue | Stop-Process -Force; Start-Sleep 2 }
function Blank($d) { Get-ChildItem $d -Recurse -File | Where-Object Length -gt 0 | ForEach-Object { [IO.File]::WriteAllBytes($_.FullName, [byte[]]::new($_.Length)) } }
function Running { @(Get-Process $name -ErrorAction SilentlyContinue).Count -gt 0 }
function Reset-Count { Remove-ItemProperty $reg -Name Count, Told, Busy -ErrorAction SilentlyContinue }

Stop-App
Check 'the helper is installed outside the program folder' (Test-Path $tool)
Check 'a whole clean copy is kept' (Whole $good)
Check 'the running app did not change its own program files' (Whole $App)
$run = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run').'Elhattab Repair'
Check 'it starts at sign-in' ($run -like '*ElhattabRepair.exe*--login')
$task = "Elhattab Repair " + (-join ($env:USERNAME.ToCharArray() | Where-Object { [char]::IsLetterOrDigit($_) }))
schtasks /query /tn $task | Out-Host
Check 'it is on a timer' ($LASTEXITCODE -eq 0)
schtasks /change /tn $task /disable | Out-Host      # the checks below run it by hand; the timer has its own check at the end

# 1. a power cut during an update: every program file blank, the exe can't start
Blank $App
$started = $true; try { Start-Process "$App\$Exe" -ErrorAction Stop | Out-Null } catch { $started = $false }
Check 'blanked: Windows cannot start the app any more' (-not $started)
Tool | Out-Null
Check 'blanked: every program file is back' (Whole $App)
Check 'blanked: the app is open again' (Running)
for ($i = 0; $i -lt 20 -and (Get-ItemProperty $reg).Repaired; $i++) { Start-Sleep 1 }
Check 'blanked: the app wrote down that it was repaired' (Select-String -Path $Log -Pattern 'repaired itself' -Quiet)
Stop-App; Reset-Count

# 2. one file gone, one changed
$dll = Get-ChildItem $App -Filter *.dll | Select-Object -First 1
Remove-Item $dll.FullName; Add-Content "$App\whatsnew.txt" 'x'
Tool | Out-Null
$ok = Whole $App; if (-not $ok) { Show-Log; Get-Process $name -ErrorAction SilentlyContinue | Out-Host }
Check 'one file missing, one changed: repaired' $ok
Stop-App; Reset-Count

# 3. an update is copying right now: hands off
Set-ItemProperty $reg -Name Busy -Value ([DateTime]::UtcNow.ToString('o'))
Remove-Item "$App\$Exe"
Tool | Out-Null
Check 'during an update the helper keeps its hands off' (-not (Test-Path "$App\$Exe"))
Reset-Count
Tool | Out-Null
Check 'after it, the missing exe is put back' (Whole $App)
Stop-App; Reset-Count

# 4. nothing wrong: nothing happens. Program removed: not brought back
Tool @('--login') | Out-Null
Check 'a whole app is left alone' (-not (Running))
Rename-Item $App "$App-away"
Tool | Out-Null
Check 'a removed program is not brought back' (-not (Test-Path $App))
Rename-Item "$App-away" $App

# 5. the clean copy is blank too: a new download (a version that is already released)
if ($OldVersion) {
  $keep = "$homeDir\keep"; Copy-Item $good $keep -Recurse
  $v = (Get-ItemProperty $reg).Version
  Set-ItemProperty $reg -Name Version -Value $OldVersion
  Blank $App; Blank $good
  Tool | Out-Null
  Check "the clean copy is damaged too: version $OldVersion is downloaded again" ((Whole $App) -and (Get-Item "$App\$Exe").VersionInfo.ProductVersion.StartsWith($OldVersion))
  Stop-App; Reset-Count
  Remove-Item $good -Recurse -Force; Move-Item $keep $good
  Set-ItemProperty $reg -Name Version -Value $v
}

# 6. the timer does it with nobody touching anything
Blank $App
schtasks /change /tn $task /enable | Out-Host
for ($i = 0; $i -lt 20 -and -not (Running); $i++) { Start-Sleep 10 }
Write-Host "the timer repaired it after about $($i * 10) s"
Check 'the timer repairs it by itself' ((Running) -and (Whole $App))
schtasks /change /tn $task /disable | Out-Host
Stop-App; Reset-Count
Show-Log
if ($script:failed) { throw "self-repair test: $($script:failed) failed" }

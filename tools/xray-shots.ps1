$ErrorActionPreference='Continue'
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "$_" }
Add-Type -AssemblyName System.Windows.Forms,System.Drawing
$out = Join-Path $PWD 'shots'; New-Item -ItemType Directory -Force $out | Out-Null
$data = 'C:\xrdemo'; New-Item -ItemType Directory -Force "$data\Images" | Out-Null
$prog = "$env:ProgramData\ElhattabXRay"; New-Item -ItemType Directory -Force $prog | Out-Null
# made-up patients and made-up pictures only
$rnd = New-Object Random 5
for ($k=0;$k -lt 6;$k++) {
  $b = New-Object Drawing.Bitmap 900,1200; $g=[Drawing.Graphics]::FromImage($b); $g.Clear([Drawing.Color]::FromArgb(25,25,25)); $g.SmoothingMode='AntiAlias'
  for ($t=0;$t -lt 3;$t++) { $c=150+$rnd.Next(80); $br=New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb($c,$c,$c)); $x=60+$t*280; $g.FillEllipse($br,$x,120,240,340); $g.FillPie($br,$x+20,200,90,850,0,360); $g.FillPie($br,$x+130,200,90,850,0,360) }
  $b.Save("$data\Images\demo$k.png"); $g.Dispose(); $b.Dispose()
}
$fn='Mona','Ahmed','Sara','Omar','Laila','Youssef','Nour','Karim','Hana','Tarek'; $ln='Adel','Samir','Fathy','Nabil','Kamal','Rashad','Zaki'
$pats=@(); $imgs=@()
for ($i=1;$i -le 320;$i++) {
  $id="p$i"; $pats += @{Id=$id;Code="$i";Name="$($fn[$i%10]) $($ln[$i%7]) Demo";Phone1="0100000$('{0:d4}' -f $i)";Phone2='';BirthDate='';AgeYears=20+$i%50;AgeOn='2026-01-01';Gender=$(if($i%2){'Male'}else{'Female'});Address='';Email='';Notes='';MedicalHistory='';Created='2026-01-01 10:00:00'}
  $n=$i%4; for ($j=0;$j -lt $n;$j++) { $d=(Get-Date).AddDays(-$i*2-$j*30).ToString('yyyy-MM-dd HH:mm:ss'); $imgs += @{Id="x$i-$j";PatientId=$id;File="Images\demo$(($i+$j)%6).png";Source='';Taken=$d;Teeth='16';SeriesId='';Slot=-1;Gamma=100;Note='';Marks=@();Style=3;TakenBy='Demo'} }
  if ($i -eq 3) { for ($j=1;$j -le 4;$j++) { $d=(Get-Date).AddDays(-6).AddMinutes(-$j).ToString('yyyy-MM-dd HH:mm:ss'); $imgs += @{Id="xx$j";PatientId=$id;File="Images\demo$j.png";Source='';Taken=$d;Teeth="$(16+$j*10)";SeriesId='';Slot=-1;Gamma=100;Note=$(if($j -eq 2){'Check again'}else{''});Marks=@();Style=3;TakenBy='Demo'} } }
}
$imgs += @{Id="in1";PatientId='';File="Images\demo1.png";Source='';Taken=(Get-Date).ToString('yyyy-MM-dd HH:mm:ss');Teeth='';SeriesId='';Slot=-1;Gamma=100;Note='';Marks=@();Style=3;TakenBy=''}
@{Patients=$pats;Images=$imgs;Series=@();NextCode=321} | ConvertTo-Json -Depth 6 -Compress | Set-Content "$data\xray-data.json" -Encoding UTF8
$v=([xml](Get-Content XRay\XRay.csproj)).Project.PropertyGroup.Version | ?{$_} | select -First 1
$sig='[DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);[DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr h,int n);[DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);[DllImport("user32.dll")] public static extern void mouse_event(uint f,uint x,uint y,uint d,int e);'
Add-Type -Namespace W -Name U -MemberDefinition $sig
function Shot($n) { $s=[Windows.Forms.Screen]::PrimaryScreen.Bounds; $b=New-Object Drawing.Bitmap $s.Width,$s.Height; $g=[Drawing.Graphics]::FromImage($b); $g.CopyFromScreen(0,0,0,0,$b.Size); $b.Save("$out\$n.png"); $g.Dispose(); $b.Dispose() }
function Clock($w,$t) { @{Day=(Get-Date).AddHours(-4).ToString('yyyy-MM-dd');Worked=$w;Round=0;Taken=$t;Streak=4;LastDay='';Done=$false} | ConvertTo-Json -Compress | Set-Content "$prog\hataba-clock.json" -Encoding ASCII }
function Click($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 200; [W.U]::mouse_event(2,0,0,0,0); [W.U]::mouse_event(4,0,0,0,0); Start-Sleep -Milliseconds 1800 }
function Keys($k) { [Windows.Forms.SendKeys]::SendWait($k); Start-Sleep -Milliseconds 1500 }
function Go($name,$theme,$worked,$taken,$extra=@{}) {
  Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force; Start-Sleep 2
  Remove-Item "$prog\starting.txt","$prog\crashes.txt" -EA SilentlyContinue
  $set=@{DataDir=$data;ThemeMode=$theme;DarkTheme=($theme -eq 1);LastVersion="$v";AssistantOn=$true;DirectSensor=$true;KpClientDir="C:\fakekp";AutoFile=$true;SettingsUnlocked=$true;BackupDir="C:\xrbackup";BackupEvery=1;BackupLast=(Get-Date).AddDays(-9).ToString("yyyy-MM-dd HH:mm:ss")}
  foreach ($k in $extra.Keys) { $set[$k]=$extra[$k] }
  $set | ConvertTo-Json | Set-Content "$prog\settings.json" -Encoding UTF8
  Clock $worked $taken
  $p=Start-Process xrdist\ElhattabXRay.exe -PassThru; Start-Sleep 14
  $p.Refresh(); [W.U]::ShowWindow($p.MainWindowHandle,3)|Out-Null; [W.U]::SetForegroundWindow($p.MainWindowHandle)|Out-Null; Start-Sleep 1
  Shot "$name-1-home"
}




function Move($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 700 }
function RClick($x,$y) { [W.U]::SetCursorPos($x,$y)|Out-Null; Start-Sleep -Milliseconds 200; [W.U]::mouse_event(8,0,0,0,0); [W.U]::mouse_event(16,0,0,0,0); Start-Sleep -Milliseconds 1200 }
$t=@(1,1,0)
# ---- light, 1920 x 1080
Go 'a' 0 4898 $t
Move 700 410; Shot 'a-2-hover'
RClick 700 410; Shot 'a-3-cardmenu'; Keys '{ESC}'
Click 1870 264; Start-Sleep 1; Shot 'a-4-list'; Click 1812 264
Click 720 395; Start-Sleep 2; Shot 'a-5-patient'
Keys '{RIGHT}'; Keys '{ENTER}'; Start-Sleep 5; Shot 'a-6-viewer'
Keys '+{F10}'; Shot 'a-7-viewermenu'; Keys '{ESC}'
Keys 'm'; Start-Sleep 1; Shot 'a-8-viewertool'; Keys 'm'
Keys 'b'; Start-Sleep 4; Shot 'a-9-compare'; Keys '{ESC}'
Get-Process ElhattabXRay | % { $_.CloseMainWindow() }; Start-Sleep 5
Go 'b' 0 4898 $t
Keys '^2'; Start-Sleep 2; Shot 'b-2-inbox'
Keys '^3'; Start-Sleep 2; Shot 'b-3-stats'
Keys '^4'; Start-Sleep 2; Shot 'b-4-settings'
Click 230 401; Shot 'b-4b-appearance'
Click 230 477; Shot 'b-4c-hataba'
Click 230 200; Keys 'backup'; Start-Sleep 1; Shot 'b-4d-search'
Keys '^n'; Start-Sleep 3; Shot 'b-5-newpatient'; Keys '{ESC}'
Keys '{F1}'; Start-Sleep 2; Shot 'b-6-shortcuts'; Keys '{ESC}'
Keys '^{F1}'; Start-Sleep 2; Shot 'b-7-help'; Keys '{ESC}'
# ---- dark
Go 'c' 1 4898 $t
Click 720 395; Start-Sleep 2; Shot 'c-5-patient'
RClick 640 420; Shot 'c-6-thumbmenu'; Keys '{ESC}'
# ---- a small clinic screen, 1366 x 768
try { Set-DisplayResolution -Width 1366 -Height 768 -Force } catch { "$_" }
Start-Sleep 3
Go 'd' 0 4898 $t
Click 480 400; Start-Sleep 2; Shot 'd-2-patient'
Keys '{RIGHT}'; Keys '{ENTER}'; Start-Sleep 5; Shot 'd-3-viewer'
Get-Process ElhattabXRay | % { $_.CloseMainWindow() }; Start-Sleep 5
Go 'e' 1 4898 $t
Keys '^4'; Start-Sleep 2; Shot 'e-2-settings'
try { Set-DisplayResolution -Width 1920 -Height 1080 -Force } catch { "$_" }
Start-Sleep 3
$quiet=@{DirectSensor=$false;BackupLast=(Get-Date).AddHours(-1).ToString("yyyy-MM-dd HH:mm:ss")}
Go 'f' 0 4898 $t ($quiet+@{Palette=2;UiZoom=120})
Click 720 420; Start-Sleep 2; Shot 'f-2-patient'
Keys '^4'; Start-Sleep 2; Shot 'f-3-settings'
Go 'g' 0 4898 $t ($quiet+@{Palette=1})
Click 720 350; Start-Sleep 2; Shot 'g-2-patient'
Click 720 420; Start-Sleep 5; Shot 'g-3-viewer'
Keys '^4'; Start-Sleep 2
Get-Process ElhattabXRay -EA SilentlyContinue | Stop-Process -Force
Get-Content "$prog\log.txt" -Tail 120 | Set-Content "$out\log.txt"
if (Test-Path "$prog\crashes.txt") { Get-Content "$prog\crashes.txt" -Tail 80 | Add-Content "$out\log.txt" }
